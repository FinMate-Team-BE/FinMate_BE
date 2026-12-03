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
/// Greptile PR #56 (P1): xoá bộ đệm hồ sơ là việc phụ. Redis hỏng đúng lúc đó không được làm bỏ dở việc thu hồi phiên cũ khi đặt lại mật khẩu
/// hay khi liên kết Google gỡ mật khẩu chưa xác minh, và request vẫn thành công.
/// </summary>
[Collection("Integration")]
public class ProfileCacheFailureTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string Password = "Password123!";

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();

    public ProfileCacheFailureTests(AuthApiFactory factory) => _factory = factory;

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);

    /// <summary>Cache thật, nhưng xoá khoá hồ sơ thì ném lỗi như Redis hết thời gian chờ.</summary>
    private sealed class ProfileRemovalFails(ICacheService inner) : ICacheService
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => inner.GetAsync<T>(key, ct);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => inner.SetAsync(key, value, ttl, ct);
        public Task RemoveAsync(string key, CancellationToken ct = default)
            => key.Contains(":profile") ? Task.FromException(new TimeoutException("Redis timeout (giả lập)")) : inner.RemoveAsync(key, ct);
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => inner.SetIfNotExistsAsync(key, value, ttl, ct);
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => inner.GetDeleteAsync(key, ct);
        public Task<long> IncrementAsync(string key, long delta, TimeSpan ttl, CancellationToken ct = default) => inner.IncrementAsync(key, delta, ttl, ct);
    }

    private HttpClient Client() => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
    {
        services.RemoveAll<IEmailSender>();
        services.AddSingleton<IEmailSender>(_email);
        // Bọc đúng ICacheService bộ test đang dùng (không dựng cache riêng).
        var original = services.Last(d => d.ServiceType == typeof(ICacheService));
        services.Remove(original);
        services.Add(new ServiceDescriptor(typeof(ICacheService), sp => new ProfileRemovalFails(Build(sp, original)), original.Lifetime));
    })).CreateClient();

    private static ICacheService Build(IServiceProvider sp, ServiceDescriptor original)
        => original.ImplementationInstance as ICacheService
           ?? (original.ImplementationFactory is { } factory
               ? (ICacheService)factory(sp)
               : (ICacheService)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!));

    private static string NewEmail() => $"{Guid.NewGuid():N}@gmail.com";

    private static async Task<AuthResultData> SessionAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data;
    }

    private static async Task<HttpStatusCode> ProfileStatusAsync(HttpClient client, string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return (await client.SendAsync(request)).StatusCode;
    }

    private static async Task<HttpStatusCode> RefreshStatusAsync(HttpClient client, string refreshToken)
        => (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(refreshToken))).StatusCode;

    private static async Task<AuthResultData> RegisterAndLoginAsync(HttpClient client, string email)
    {
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Người dùng thử"))).EnsureSuccessStatusCode();
        return await SessionAsync(await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)));
    }

    [Fact]
    public async Task ResettingThePassword_WhenTheProfileCacheFails_StillRevokesEveryOldSession_AndSucceeds()
    {
        var client = Client();
        var email = NewEmail();
        var old = await RegisterAndLoginAsync(client, email);
        (await ProfileStatusAsync(client, old.AccessToken)).Should().Be(HttpStatusCode.OK);

        var forgot = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new EmailOnlyRequest(email));
        forgot.IsSuccessStatusCode.Should().BeTrue(await forgot.Content.ReadAsStringAsync());
        var code = _email.CodeFor(email);
        code.Should().NotBeNull("forgot-password phải gửi mã");
        var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(email, code!, "NewPassword456!"));

        reset.StatusCode.Should().Be(HttpStatusCode.NoContent, await reset.Content.ReadAsStringAsync());
        (await RefreshStatusAsync(client, old.RefreshToken)).Should().Be(HttpStatusCode.Unauthorized, "refresh token cũ phải bị thu hồi");
        (await ProfileStatusAsync(client, old.AccessToken)).Should().Be(HttpStatusCode.Unauthorized, "access token cũ phải bị thu hồi");
    }

    [Fact]
    public async Task LinkingGoogleToAnUnverifiedAccount_WhenTheProfileCacheFails_StillRevokesEveryOldSession_AndSucceeds()
    {
        var client = Client();
        var email = NewEmail();
        var old = await RegisterAndLoginAsync(client, email);
        (await ProfileStatusAsync(client, old.AccessToken)).Should().Be(HttpStatusCode.OK);

        var linked = await SessionAsync(await client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginRequest(FakeGoogleTokenVerifier.TokenFor(new GoogleUserInfo($"sub-{Guid.NewGuid():N}", email, true, "Người dùng thử")))));

        (await RefreshStatusAsync(client, old.RefreshToken)).Should().Be(HttpStatusCode.Unauthorized, "refresh token cũ phải bị thu hồi");
        (await ProfileStatusAsync(client, old.AccessToken)).Should().Be(HttpStatusCode.Unauthorized, "access token cũ phải bị thu hồi");
        (await ProfileStatusAsync(client, linked.AccessToken)).Should().Be(HttpStatusCode.OK, "phiên mới của chủ email vẫn dùng được");
    }
}
