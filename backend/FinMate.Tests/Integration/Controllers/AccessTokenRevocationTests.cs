using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Mốc thu hồi access token tính theo mili giây: token cấp trước lệnh thu hồi bị 401 ngay, token cấp sau lệnh (kể cả trong cùng giây, như
/// đổi mật khẩu hay liên kết Google thu hồi rồi cấp phiên mới trong một request) dùng được ngay. Cách "+1 giây" cũ chặn cả token mới.
/// </summary>
[Collection("Integration")]
public class AccessTokenRevocationTests : IClassFixture<AuthApiFactory>
{
    private readonly AuthApiFactory _factory;

    public AccessTokenRevocationTests(AuthApiFactory factory) => _factory = factory;

    private async Task<Guid> RegisterAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await _factory.CreateClient().PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "Revocation")))
            .EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private async Task<HttpStatusCode> MeAsync(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await _factory.CreateClient().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task RevokingThenIssuingInTheSameSecond_TheNewTokenWorksAndTheOldOneIsRefused()
    {
        var userId = await RegisterAsync();

        // Lặp vài lần cho chắc: ba bước dưới đây luôn rơi vào cùng một giây (cách nhau vài mili giây), đúng tình huống bản "+1 giây" làm hỏng.
        for (var i = 0; i < 5; i++)
        {
            string before, after;
            using (var scope = _factory.Services.CreateScope())
            {
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var store = scope.ServiceProvider.GetRequiredService<IAccessTokenRevocationStore>();
                var user = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.SingleAsync(u => u.Id == userId);

                before = tokens.GenerateAccessToken(user);
                await Task.Delay(2);   // token cũ chắc chắn cấp ở mili giây trước mốc
                await store.RevokeAllAsync(userId);
                after = tokens.GenerateAccessToken(user);
            }

            (await MeAsync(before)).Should().Be(HttpStatusCode.Unauthorized, "token cấp trước mốc thu hồi");
            (await MeAsync(after)).Should().Be(HttpStatusCode.OK, "token cấp sau lệnh thu hồi, dù cùng giây");
        }
    }
}
