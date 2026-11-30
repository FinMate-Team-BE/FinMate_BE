using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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
/// Review PR #48 (TP4): vai trò trong access token còn hiệu lực tới 15 phút sau khi bị hạ quyền hoặc khoá. Trong 15 phút đó, token cũ của một
/// Admin không được cấp vai trò, khoá/mở khoá tài khoản hay sửa quyền theo vai trò: ba việc này đọc lại người làm từ DB.
/// </summary>
[Collection("Integration")]
public class AdminStaleTokenTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;

    public AdminStaleTokenTests(AuthApiFactory factory)
    {
        _factory = factory;
    }

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);

    private async Task<Guid> RegisterAsync(HttpClient client)
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "Stale"))).EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    /// <summary>Một Admin có access token hợp lệ, rồi bị đổi trạng thái thẳng trong DB (token vẫn ghi role=Admin).</summary>
    private async Task<(HttpClient Client, Guid AdminId)> StaleAdminAsync(Func<FinMate.Domain.Entities.User, string> change)
    {
        var client = _factory.CreateClient();
        var adminId = await RegisterAsync(client);
        string token;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var admin = await db.Users.SingleAsync(u => u.Id == adminId);
            admin.Role = UserRole.Admin;
            await db.SaveChangesAsync();
            token = scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(admin, opsVerified: true);

            change(admin);
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, adminId);
    }

    public static TheoryData<string> Changes => new() { "demoted", "locked" };

    private static Func<FinMate.Domain.Entities.User, string> Change(string kind) => user =>
    {
        if (kind == "demoted")
        {
            user.Role = UserRole.User;
        }
        else
        {
            user.IsLocked = true;
        }

        return kind;
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AStaleAdminTokenCannotGrantARole(string kind)
    {
        var (client, _) = await StaleAdminAsync(Change(kind));
        var target = await RegisterAsync(client);

        var response = await client.PatchAsJsonAsync($"/api/v1/admin/users/{target}/role",
            new { role = "Admin", reason = "thu" }, JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var scope = _factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.SingleAsync(u => u.Id == target)).Role.Should().Be(UserRole.User);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AStaleAdminTokenCannotLockOrUnlockAnAccount(string kind)
    {
        var (client, _) = await StaleAdminAsync(Change(kind));
        var target = await RegisterAsync(client);

        var response = await client.PatchAsJsonAsync($"/api/v1/admin/users/{target}/lock",
            new { isLocked = true, reason = "thu" }, JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AStaleAdminTokenCannotChangeRolePermissions(string kind)
    {
        var (client, _) = await StaleAdminAsync(Change(kind));

        var response = await client.PutAsJsonAsync("/api/v1/admin/role-permissions/Staff",
            new { capabilities = new[] { "HandleTickets", "AccessCustomerData", "CreateDraftTransactions", "ViewDashboard" }, reason = "thu" }, JsonOptions);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
