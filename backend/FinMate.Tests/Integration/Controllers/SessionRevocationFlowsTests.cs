using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Auth;
using FinMate.Application.Common.Interfaces;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Mọi luồng thu hồi refresh token cũng thu hồi access token đang sống: kẻ cầm access token bị lộ mất quyền ngay khi nạn nhân đổi mật khẩu,
/// đặt lại mật khẩu, đăng xuất mọi thiết bị hay xoá tài khoản, thay vì dùng tiếp tới hết TTL (15 phút). Phiên đăng nhập lại ngay sau đó
/// (cùng giây) vẫn dùng được.
/// </summary>
[Collection("Integration")]
public class SessionRevocationFlowsTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string Password = "Password123!";
    private const string NewPassword = "NewPassword456!";

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();
    private readonly HttpClient _client;

    public SessionRevocationFlowsTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(_email);
            services.RemoveAll<AuthOptions>();
            services.AddSingleton(new AuthOptions(RequireEmailVerification: false));
        })).CreateClient();
    }

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);

    private async Task<(string Email, AuthResultData Session)> RegisterAndLoginAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Revoked"))).EnsureSuccessStatusCode();
        return (email, await LoginAsync(email, Password));
    }

    private async Task<AuthResultData> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        return await _client.SendAsync(request);
    }

    private async Task<HttpStatusCode> MeAsync(string token) => (await SendAsync(HttpMethod.Get, "/api/v1/users/me", token)).StatusCode;

    [Fact]
    public async Task ChangingThePasswordKillsTheLiveAccessTokenAndTheNextLoginWorksAtOnce()
    {
        var (email, session) = await RegisterAndLoginAsync();

        (await SendAsync(HttpMethod.Post, "/api/v1/auth/change-password", session.AccessToken, new ChangePasswordRequest(Password, NewPassword)))
            .IsSuccessStatusCode.Should().BeTrue();

        (await MeAsync(session.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
        (await MeAsync((await LoginAsync(email, NewPassword)).AccessToken)).Should().Be(HttpStatusCode.OK, "đăng nhập lại ngay, cùng giây với lệnh thu hồi");
    }

    [Fact]
    public async Task ResettingThePasswordKillsTheLiveAccessTokenAndTheNextLoginWorksAtOnce()
    {
        var (email, session) = await RegisterAndLoginAsync();

        await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new EmailOnlyRequest(email));
        (await _client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(email, _email.CodeFor(email)!, NewPassword)))
            .IsSuccessStatusCode.Should().BeTrue();

        (await MeAsync(session.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
        (await MeAsync((await LoginAsync(email, NewPassword)).AccessToken)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LoggingOutEverywhereKillsTheLiveAccessTokenAndTheNextLoginWorksAtOnce()
    {
        var (email, session) = await RegisterAndLoginAsync();

        (await SendAsync(HttpMethod.Post, "/api/v1/auth/logout-all", session.AccessToken)).IsSuccessStatusCode.Should().BeTrue();

        (await MeAsync(session.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
        (await MeAsync((await LoginAsync(email, Password)).AccessToken)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeletingTheAccountKillsTheLiveAccessToken()
    {
        var (_, session) = await RegisterAndLoginAsync();
        var other = await LoginAsync((await RegisterAndLoginAsync()).Email, Password);

        (await SendAsync(HttpMethod.Delete, "/api/v1/auth/account", session.AccessToken, new DeleteAccountRequest(Password)))
            .IsSuccessStatusCode.Should().BeTrue();

        (await MeAsync(session.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
        (await MeAsync(other.AccessToken)).Should().Be(HttpStatusCode.OK, "thu hồi chỉ chạm người xoá tài khoản");
    }

    [Fact]
    public async Task WhenRedisIsDownChangingThePasswordStillSucceedsAndTheRefreshTokenIsStillRevoked()
    {
        // Fail-open như khoá/hạ quyền: lỗi kho thu hồi không được làm hỏng lệnh đã ghi DB. Access token cũ sống tiếp tới hết TTL,
        // nhưng refresh token (DB) đã bị thu hồi nên phiên không gia hạn được.
        var client = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<AuthOptions>();
            services.AddSingleton(new AuthOptions(RequireEmailVerification: false));
            services.RemoveAll<IAccessTokenRevocationStore>();
            services.AddScoped<IAccessTokenRevocationStore>(sp => new FinMate.Infrastructure.Caching.AccessTokenRevocationStore(
                new BrokenCache(),
                sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<FinMate.Infrastructure.Caching.AccessTokenRevocationStore>.Instance));
        })).CreateClient();
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Redis down"))).EnsureSuccessStatusCode();
        var session = (await (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)))
            .Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data;

        var change = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/change-password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest(Password, NewPassword), options: JsonOptions),
        };
        change.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        (await client.SendAsync(change)).IsSuccessStatusCode.Should().BeTrue();

        (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private sealed class BrokenCache : ICacheService
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => throw new InvalidOperationException("redis down");
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => throw new InvalidOperationException("redis down");
        public Task RemoveAsync(string key, CancellationToken ct = default) => throw new InvalidOperationException("redis down");
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => throw new InvalidOperationException("redis down");
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => throw new InvalidOperationException("redis down");
    }

    [Fact]
    public async Task ReusingARotatedRefreshTokenKillsEveryLiveAccessToken()
    {
        var (_, session) = await RegisterAndLoginAsync();
        var rotated = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken));
        var fresh = (await rotated.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data;

        // Token cũ bị trình lại: có người đang cầm bản sao. Mọi phiên, kể cả phiên vừa xoay, đều không còn đáng tin.
        (await _client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await MeAsync(session.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
        (await MeAsync(fresh.AccessToken)).Should().Be(HttpStatusCode.Unauthorized);
    }
}
