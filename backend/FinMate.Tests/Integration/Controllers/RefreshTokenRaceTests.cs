using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Review PR #48 (G2): xoay refresh token phải nguyên tử trên Postgres thật, và tài khoản bị khoá không gia hạn được phiên.</summary>
[Collection("Integration")]
public class RefreshTokenRaceTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;

    public RefreshTokenRaceTests(AuthApiFactory factory)
    {
        _factory = factory;
    }

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);
    private record ErrorBody(bool Success, ErrorData Error);
    private record ErrorData(string Code);

    private const string Password = "Password123!";

    private async Task<(string Email, string RefreshToken)> SignInAsync(HttpClient client)
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Refresh"))).EnsureSuccessStatusCode();
        var login = await (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)))
            .Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);
        return (email, login!.Data.RefreshToken);
    }

    [Fact]
    public async Task TwoParallelRefreshesWithOneTokenYieldOneSession()
    {
        var client = _factory.CreateClient();
        var (email, refresh) = await SignInAsync(client);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _factory.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(refresh))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, "một token chỉ đổi được một lần");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        (await db.RefreshTokens.CountAsync(t => t.UserId == userId && t.RevokedAt == null))
            .Should().BeLessOrEqualTo(1, "bên thua phải bị coi là dùng lại, không để lại phiên song song");
    }

    [Fact]
    public async Task ALockedAccountCannotRenewASessionThatSurvivedTheLock()
    {
        var client = _factory.CreateClient();
        var (email, refresh) = await SignInAsync(client);

        // Trạng thái sau khi một refresh thắng đua với lệnh khoá: tài khoản đã khoá nhưng còn một token chưa thu hồi.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsLocked, true));
        }

        var response = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(refresh));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be("AUTH_ACCOUNT_LOCKED");
    }
}
