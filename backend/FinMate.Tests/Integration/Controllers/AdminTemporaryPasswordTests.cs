using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinMate.Application.Auth;
using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Admin thêm người dùng: mật khẩu tạm đi qua email, lần đăng nhập đầu bị buộc đổi.</summary>
public class AdminTemporaryPasswordTests : IClassFixture<AuthApiFactory>
{
    private const string NewPassword = "MatKhauMoi123!";

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();

    public AdminTemporaryPasswordTests(AuthApiFactory factory) => _factory = factory;

    /// <summary>Bật cổng xác minh email: người được mời vẫn phải đăng nhập được.</summary>
    private WebApplicationFactory<FinMate.API.Program> Host()
        => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(_email);
            services.RemoveAll<AuthOptions>();
            services.AddSingleton(new AuthOptions(true));
        }));

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("data").Clone();

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password)
        => client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

    private static void Use(HttpClient client, JsonElement auth)
        => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());

    /// <summary>Admin seed chưa xác minh email nên lấy token thẳng từ dịch vụ, như AuthApiFactory.SetFeaturesAsync.</summary>
    private static async Task<HttpClient> AdminClientAsync(WebApplicationFactory<FinMate.API.Program> host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var admin = await db.Users.AsNoTracking().SingleAsync(u => u.Email == AuthApiFactory.AdminEmail);
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(admin));
        return client;
    }

    private async Task<(string Email, string Password, HttpResponseMessage Response)> InviteAsync(
        WebApplicationFactory<FinMate.API.Program> host, string role = "User")
    {
        var admin = await AdminClientAsync(host);
        var email = $"moi-{Guid.NewGuid():N}@finmate.local";
        var response = await admin.PostAsJsonAsync("/api/v1/admin/users", new { email, displayName = "Người được mời", role, reason = "kiểm thử" });
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        var password = Regex.Match(_email.BodyFor(email)!, @"Mật khẩu tạm: (\S+)").Groups[1].Value;
        return (email, password, response);
    }

    [Fact]
    public async Task Create_SendsAPasswordThatMatchesTheStoredHash()
    {
        using var host = Host();
        var (email, password, response) = await InviteAsync(host);

        password.Should().HaveLength(14).And.MatchRegex("[A-Z]").And.MatchRegex("[a-z]").And.MatchRegex("[0-9]").And.NotContainAny("0", "O", "1", "l", "I");
        (await response.Content.ReadAsStringAsync()).Should().NotContain(password);

        using var scope = host.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.AsNoTracking().SingleAsync(u => u.Email == email);
        scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Verify(password, user.PasswordHash!).Should().BeTrue();
        user.TemporaryPasswordExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(72), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TemporaryLogin_ForcesTheChange_EvenAfterRefresh_ThenIsFree()
    {
        using var host = Host();
        var (email, password, _) = await InviteAsync(host);
        var client = host.CreateClient();

        var login = await LoginAsync(client, email, password);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await DataAsync(login);
        auth.GetProperty("mustChangePassword").GetBoolean().Should().BeTrue();

        Use(client, auth);
        var blocked = await client.GetAsync("/api/v1/users/me");
        blocked.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(blocked)).Should().Be("AUTH_PASSWORD_CHANGE_REQUIRED");

        var refreshed = await DataAsync(await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = auth.GetProperty("refreshToken").GetString() }));
        refreshed.GetProperty("mustChangePassword").GetBoolean().Should().BeTrue();
        Use(client, refreshed);
        (await client.GetAsync("/api/v1/users/me")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var same = await client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = password, newPassword = password });
        same.IsSuccessStatusCode.Should().BeFalse();

        var changed = await client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = password, newPassword = NewPassword });
        changed.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var again = await DataAsync(await LoginAsync(client, email, NewPassword));
        again.GetProperty("mustChangePassword").GetBoolean().Should().BeFalse();
        Use(client, again);
        (await client.GetAsync("/api/v1/users/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ExpiredTemporaryPassword_Is401_AndResetPasswordClearsIt()
    {
        using var host = Host();
        var (email, password, _) = await InviteAsync(host);
        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.Where(u => u.Email == email)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.TemporaryPasswordExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        var client = host.CreateClient();
        var expired = await LoginAsync(client, email, password);
        expired.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(expired)).Should().Be("AUTH_TEMPORARY_PASSWORD_EXPIRED");

        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email });
        var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { email, code = _email.CodeFor(email), newPassword = NewPassword });
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DataAsync(await LoginAsync(client, email, NewPassword))).GetProperty("mustChangePassword").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task InvitedStaff_CanReachTheOtpStepBeforeChanging()
    {
        using var host = Host();
        var (email, password, _) = await InviteAsync(host, role: "Staff");
        var client = host.CreateClient();
        Use(client, await DataAsync(await LoginAsync(client, email, password)));

        (await client.GetAsync("/api/v1/ops/auth/status")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
