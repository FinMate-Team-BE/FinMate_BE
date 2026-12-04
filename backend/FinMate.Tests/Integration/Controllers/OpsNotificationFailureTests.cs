using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review độc lập PR #61 (P2-1): dịch vụ chuông nuốt lỗi nhưng các dòng chuông vẫn nằm trong ChangeTracker ở trạng thái Added, nên lần lưu kế tiếp trên cùng DbContext
/// (audit) chèn lại chúng và hỏng theo: thao tác chính đã lưu mà API trả 500 và mất dòng audit. Nay audit ghi trước chuông, và dịch vụ chuông gỡ các dòng chưa lưu khi nuốt lỗi.
/// </summary>
[Collection("Integration")]
public class OpsNotificationFailureTests : IClassFixture<AuthApiFactory>
{
    private readonly WebApplicationFactory<FinMate.API.Program> _factory;
    private readonly FailingBell _bell = new();

    public OpsNotificationFailureTests(AuthApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.ConfigureDbContext<FinMateDbContext>(o => o.AddInterceptors(_bell))));
    }

    private async Task<(Guid Id, string Token)> AccountAsync(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@finmate.local", DisplayName = "Người", Role = role, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(user));
    }

    private async Task<HttpResponseMessage> PatchAsync(string url, string token, object payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(payload) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _factory.CreateClient().SendAsync(request);
    }

    private async Task<T> InDbAsync<T>(Func<FinMateDbContext, Task<T>> read)
    {
        using var scope = _factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<FinMateDbContext>());
    }

    [Fact]
    public async Task LockingAStaffAccount_WhenTheBellCannotBeSaved_StillLocks_Audits_AndAnswers200()
    {
        await AccountAsync(UserRole.Admin); // một Admin khác để chuông có người nhận
        var actor = await AccountAsync(UserRole.Admin);
        var staff = await AccountAsync(UserRole.Staff);

        _bell.Broken = true;
        HttpResponseMessage response;
        try
        {
            response = await PatchAsync($"/api/v1/admin/users/{staff.Id}/lock", actor.Token, new { isLocked = true, reason = "nghỉ việc" });
        }
        finally
        {
            _bell.Broken = false;
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        _bell.Refused.Should().BeGreaterThan(0, "chuông thật sự đã bị ép lỗi");
        (await InDbAsync(db => db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == staff.Id))).IsLocked.Should().BeTrue();
        (await InDbAsync(db => db.AuditLogs.CountAsync(a => a.EventType == AuditEvents.AdminUserLocked && a.UserId == actor.Id))).Should().Be(1);
        (await InDbAsync(db => db.OpsNotifications.CountAsync(n => n.RelatedEntityId == staff.Id))).Should().Be(0);
    }

    [Fact]
    public async Task ChangingAStaffRole_WhenTheBellCannotBeSaved_StillChangesTheRole_Audits_AndAnswers200()
    {
        await AccountAsync(UserRole.Admin);
        var actor = await AccountAsync(UserRole.Admin);
        var staff = await AccountAsync(UserRole.Staff);

        _bell.Broken = true;
        HttpResponseMessage response;
        try
        {
            response = await PatchAsync($"/api/v1/admin/users/{staff.Id}/role", actor.Token, new { role = "OpsManager", reason = "thăng chức" });
        }
        finally
        {
            _bell.Broken = false;
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        _bell.Refused.Should().BeGreaterThan(0);
        (await InDbAsync(db => db.Users.SingleAsync(u => u.Id == staff.Id))).Role.Should().Be(UserRole.OpsManager);
        (await InDbAsync(db => db.AuditLogs.CountAsync(a => a.EventType == AuditEvents.AdminUserRoleChanged && a.UserId == actor.Id))).Should().Be(1);
    }

    /// <summary>Thứ tự gọi ở nơi khác (chuông trước, lưu sau) cũng phải an toàn: dịch vụ chuông không để lại dòng chưa lưu nào cho lần lưu kế tiếp.</summary>
    [Fact]
    public async Task ABellThatCouldNotBeSaved_LeavesNothingForTheNextSaveOnTheSameContext()
    {
        await AccountAsync(UserRole.Admin);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var bell = scope.ServiceProvider.GetRequiredService<IOpsNotificationService>();

        _bell.Broken = true;
        try
        {
            await bell.NotifyCapabilityAsync(OpsNotificationType.StaffAccessChanged, OpsCapability.ManageSystem, "Tiêu đề", "Nội dung", "User", Guid.NewGuid());
        }
        finally
        {
            _bell.Broken = false;
        }

        _bell.Refused.Should().BeGreaterThan(0);
        db.ChangeTracker.Entries<OpsNotification>().Should().BeEmpty();
        db.AuditLogs.Add(new AuditLog { Id = Guid.NewGuid(), EventType = "Test.AfterBell", CreatedAt = DateTimeOffset.UtcNow });
        await db.Invoking(d => d.SaveChangesAsync()).Should().NotThrowAsync();
    }

    /// <summary>Ép lỗi khi lưu: lần lưu nào có dòng chuông mới thì ném như khi Postgres từ chối dòng đó.</summary>
    private sealed class FailingBell : SaveChangesInterceptor
    {
        private int _refused;

        public volatile bool Broken;

        public int Refused => _refused;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Broken && eventData.Context!.ChangeTracker.Entries<OpsNotification>().Any(e => e.State == EntityState.Added))
            {
                Interlocked.Increment(ref _refused);
                throw new DbUpdateException("bell insert refused (test)");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
