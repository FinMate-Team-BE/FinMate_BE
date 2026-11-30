using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review PR #49: đổi mật khẩu, đặt lại mật khẩu, đăng xuất mọi thiết bị và xoá tài khoản chỉ thu hồi refresh token, nên một access token
/// bị lấy mất vẫn dùng được tới 15 phút. Cả bốn phải chặn access token đang sống ngay.
/// </summary>
[Collection("Integration")]
public class SessionRevocationTests : IClassFixture<AuthApiFactory>
{
    private const string Password = "Password123!";
    private const string NewPassword = "NewPassword456!";
    private const string Protected = "/api/v1/users/me";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();

    public SessionRevocationTests(AuthApiFactory factory) => _factory = factory;

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);

    [Theory]
    [InlineData("change-password")]
    [InlineData("reset-password")]
    [InlineData("logout-all")]
    [InlineData("delete-account")]
    public async Task EndingEverySessionKillsTheLiveAccessToken(string action)
    {
        var client = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(_email);
        })).CreateClient();

        var email = $"{Guid.NewGuid():N}@finmate.local";
        var registered = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Revoke"));
        registered.EnsureSuccessStatusCode();

        async Task<string> LoginAsync(string password)
        {
            var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
            login.EnsureSuccessStatusCode();
            return (await login.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data.AccessToken;
        }

        var token = await LoginAsync(Password);

        async Task<HttpStatusCode> SendAsync(HttpMethod method, string url, object? body = null)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = body is null ? null : JsonContent.Create(body);
            return (await client.SendAsync(request)).StatusCode;
        }

        (await SendAsync(HttpMethod.Get, Protected)).Should().Be(HttpStatusCode.OK);

        switch (action)
        {
            case "change-password":
                (await SendAsync(HttpMethod.Post, "/api/v1/auth/change-password",
                    new { currentPassword = Password, newPassword = NewPassword })).Should().Be(HttpStatusCode.NoContent);
                break;
            case "reset-password":
                await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new EmailOnlyRequest(email));
                (await client.PostAsJsonAsync("/api/v1/auth/reset-password",
                    new ResetPasswordRequest(email, _email.CodeFor(email)!, NewPassword))).StatusCode.Should().Be(HttpStatusCode.NoContent);
                break;
            case "logout-all":
                (await SendAsync(HttpMethod.Post, "/api/v1/auth/logout-all")).Should().Be(HttpStatusCode.NoContent);
                break;
            default:
                (await SendAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = Password })).Should().Be(HttpStatusCode.OK);
                break;
        }

        (await SendAsync(HttpMethod.Get, Protected)).Should().Be(HttpStatusCode.Unauthorized);

        // Mốc thu hồi tính theo mili giây (claim iat_ms): đăng nhập lại NGAY, cùng giây với lệnh thu hồi, thì token mới phải dùng được.
        // Bản trước chờ 1,1 giây vì mốc là "giây hiện tại + 1"; bỏ chờ để test khẳng định đúng hành vi mới.
        if (action != "delete-account")
        {
            token = await LoginAsync(action == "logout-all" ? Password : NewPassword);
            (await SendAsync(HttpMethod.Get, Protected)).Should().Be(HttpStatusCode.OK);
        }
    }
}
