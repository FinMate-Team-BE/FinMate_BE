using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review PR #48 (G10): còn đúng hai Admin hoạt động, mỗi người hạ quyền người kia cùng lúc. Cả hai từng đếm được 2 rồi cùng lưu, hệ thống
/// không còn Admin nào. Đếm và lưu phải nằm sau cùng một khoá.
/// </summary>
[Collection("Integration")]
public class AdminDemotionRaceTests : IClassFixture<AuthApiFactory>
{
    private readonly AuthApiFactory _factory;

    public AdminDemotionRaceTests(AuthApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<(Guid Id, string Token)> NewAdminAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await _factory.CreateClient().PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "Admin")))
            .EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.Role = UserRole.Admin;
        await db.SaveChangesAsync();
        return (user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(user, opsVerified: true));
    }

    private async Task<int> ActiveAdminsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUserRepository>().CountActiveAdminsAsync();
    }

    private async Task LockEveryActiveAdminAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        foreach (var admin in await db.Users.Where(u => u.RoleAssignment!.RoleId == UserRole.Admin && !u.IsLocked).ToListAsync())
        {
            admin.IsLocked = true;
        }

        await db.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> DemoteAsync(string token, Guid target)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.PatchAsJsonAsync($"/api/v1/admin/users/{target}/role", new { role = "User", reason = "thu" });
    }

    [Fact]
    public async Task TwoAdminsDemotingEachOtherAtOnceLeaveOneAdmin()
    {
        for (var round = 0; round < 15; round++)
        {
            await LockEveryActiveAdminAsync();
            var a = await NewAdminAsync();
            var b = await NewAdminAsync();
            (await ActiveAdminsAsync()).Should().Be(2);

            await Task.WhenAll(DemoteAsync(a.Token, b.Id), DemoteAsync(b.Token, a.Id));

            (await ActiveAdminsAsync()).Should().Be(1, $"vòng {round}: phải luôn còn đúng một Admin hoạt động");
        }
    }
}
