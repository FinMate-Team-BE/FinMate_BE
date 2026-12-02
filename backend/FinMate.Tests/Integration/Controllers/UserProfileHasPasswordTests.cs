using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Auth;
using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Mobile handoff 2026-12-02: <c>GET /users/me</c> trả <c>hasPassword</c> để app biết xoá tài khoản bằng mật khẩu hay bằng OTP. Không trả thêm
/// gì khác về cách đăng nhập. Hồ sơ nằm trong bộ đệm 15 phút, nên hai đường đổi trạng thái (liên kết Google gỡ mật khẩu chưa xác minh, tài khoản
/// chỉ có Google đặt mật khẩu qua "Quên mật khẩu") phải xoá bộ đệm.
/// </summary>
[Collection("Integration")]
public class UserProfileHasPasswordTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string Password = "Password123!";

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();

    public UserProfileHasPasswordTests(AuthApiFactory factory) => _factory = factory;

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken);

    private HttpClient Client() => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
    {
        services.RemoveAll<IEmailSender>();
        services.AddSingleton<IEmailSender>(_email);
    })).CreateClient();

    private static string NewEmail() => $"{Guid.NewGuid():N}@gmail.com";

    private static async Task<string> TokenAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data.AccessToken;
    }

    private static async Task<string> RegisterAndLoginAsync(HttpClient client, string email, string password = Password)
    {
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, password, "Người dùng thử"))).EnsureSuccessStatusCode();
        return await TokenAsync(await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password)));
    }

    private static async Task<string> GoogleAsync(HttpClient client, string email, string sub)
        => await TokenAsync(await client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginRequest(FakeGoogleTokenVerifier.TokenFor(new GoogleUserInfo(sub, email, true, "Người dùng thử")))));

    private static async Task<JsonElement> ProfileAsync(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("data").Clone();
    }

    private async Task MarkVerifiedAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailVerifiedAt, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task APasswordAccount_HasPassword()
    {
        var client = Client();
        var profile = await ProfileAsync(client, await RegisterAndLoginAsync(client, NewEmail()));

        profile.GetProperty("hasPassword").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task AGoogleOnlyAccount_HasNoPassword()
    {
        var client = Client();
        var profile = await ProfileAsync(client, await GoogleAsync(client, NewEmail(), $"sub-{Guid.NewGuid():N}"));

        profile.GetProperty("hasPassword").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task GoogleLinkedLaterToAVerifiedPasswordAccount_KeepsThePassword()
    {
        var client = Client();
        var email = NewEmail();
        await RegisterAndLoginAsync(client, email);
        await MarkVerifiedAsync(email);

        var profile = await ProfileAsync(client, await GoogleAsync(client, email, $"sub-{Guid.NewGuid():N}"));

        profile.GetProperty("hasPassword").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task GoogleLinkedToAnUnverifiedPasswordAccount_DropsThePassword_EvenWithAWarmProfileCache()
    {
        var client = Client();
        var email = NewEmail();
        var before = await ProfileAsync(client, await RegisterAndLoginAsync(client, email));
        before.GetProperty("hasPassword").GetBoolean().Should().BeTrue();

        var after = await ProfileAsync(client, await GoogleAsync(client, email, $"sub-{Guid.NewGuid():N}"));

        after.GetProperty("hasPassword").GetBoolean().Should().BeFalse("liên kết Google gỡ mật khẩu chưa xác minh (PR #50)");
    }

    [Fact]
    public async Task AGoogleOnlyAccountThatSetsAPasswordByReset_HasPassword_EvenWithAWarmProfileCache()
    {
        var client = Client();
        var email = NewEmail();
        (await ProfileAsync(client, await GoogleAsync(client, email, $"sub-{Guid.NewGuid():N}"))).GetProperty("hasPassword").GetBoolean().Should().BeFalse();

        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new EmailOnlyRequest(email));
        var code = _email.CodeFor(email);
        code.Should().NotBeNull();
        (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(email, code!, "NewPassword456!")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var token = await TokenAsync(await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "NewPassword456!")));

        (await ProfileAsync(client, token)).GetProperty("hasPassword").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task TheProfile_SaysNothingElseAboutHowTheUserSignsIn()
    {
        var client = Client();
        var profile = await ProfileAsync(client, await GoogleAsync(client, NewEmail(), $"sub-{Guid.NewGuid():N}"));

        profile.EnumerateObject().Select(p => p.Name.ToLowerInvariant())
            .Where(n => n.Contains("google") || n.Contains("provider") || n.Contains("login") || n.Contains("signin") || n.Contains("password"))
            .Should().BeEquivalentTo(["haspassword"]);
    }
}
