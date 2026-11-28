using System.Net;
using FinMate.API.Controllers.Ops;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.BackgroundJobs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 98 (S1, S3, D4, D7): mọi đường của yêu cầu xoá cập nhật dòng sổ trong cùng lần lưu: tạo, huỷ qua Admin, huỷ qua duyệt hai người, xoá cứng.
/// Dòng sổ sống qua xoá cứng.
/// </summary>
[Collection("Integration")]
public class DataRequestDeletionLedgerTests : IClassFixture<DataExportApiFactory>
{
    private readonly DataExportApiFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public DataRequestDeletionLedgerTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
    }

    private async Task<LoanTestApi> RequestDeletionAsync()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        await api.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.NoContent);
        return api;
    }

    [Fact]
    public async Task DeletingTheAccount_PutsAnErasureRowInTheLedger_AndSchedulesTheHardDeleteThreeDaysBeforeTheDeadline()
    {
        var api = await RequestDeletionAsync();

        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        row.UserId.Should().Be(api.UserId);
        row.Type.Should().Be(DataSubjectRequestType.Erasure);
        row.Source.Should().Be(DataSubjectRequestSource.AppDeletion);
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        row.ReceivedAt.Should().Be(deletion.RequestedAt);
        row.AcknowledgedAt.Should().Be(row.ReceivedAt, "yêu cầu do hệ thống tạo đạt mốc tiếp nhận ngay");
        row.AckDueAt.Should().BeNull();
        row.CompleteDueAt.Should().Be(LegalDeadlineCalculator.EndOfDay(VietnamTime.DateOf(deletion.RequestedAt).AddDays(20)));
        deletion.ScheduledHardDeleteAt.Should().Be(row.CompleteDueAt.AddDays(-3), "S1: lịch = hạn − 3 ngày dự phòng");
        var snapshot = System.Text.Json.JsonDocument.Parse(row.RuleSnapshot).RootElement;
        snapshot.GetProperty("days").GetInt32().Should().Be(20);
        snapshot.GetProperty("unit").GetString().Should().Be("calendarDays");
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == row.Id && e.Kind == DataSubjectRequestEventKind.Received))).Should().Be(1);
    }

    [Fact]
    public async Task AdminCancel_WithdrawsTheRow_InTheSameSave()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var admin = await _kit.AdminAsync();

        await _kit.ExpectAsync(HttpMethod.Post, $"/api/v1/admin/data-deletion-requests/{deletion.Id}/cancel", admin.Token, new { reason = "đổi ý" }, HttpStatusCode.OK);

        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        var processedAt = (await _kit.DeletionOfAsync(api.UserId)).ProcessedAt;
        row.Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
        row.Outcome.Should().Be(DataSubjectRequestOutcome.DeletionCancelled);
        row.CompletedAt.Should().Be(processedAt, "dòng sổ và yêu cầu xoá được lưu cùng lúc");
    }

    [Fact]
    public async Task ApprovedCancelDeletion_WithdrawsTheRow()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);

        var (proposal, _) = await _kit.ExpectAsync(HttpMethod.Post, "/api/v1/ops/approvals", staff.Token,
            new OpsProposeApprovalRequest(OpsApprovalType.CancelDeletion, api.UserId, null, null, "Khách đổi ý"), HttpStatusCode.OK);
        await _kit.ExpectAsync(HttpMethod.Post, $"/api/v1/ops/approvals/{proposal.GetProperty("id").GetGuid()}/approve", manager.Token,
            new OpsApprovalDecisionRequest(null), HttpStatusCode.OK);

        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        row.Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
        row.CompletedAt.Should().Be((await _kit.DeletionOfAsync(api.UserId)).ProcessedAt);
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == row.Id && e.Kind == DataSubjectRequestEventKind.Withdrawn && e.ActorUserId == manager.Id)))
            .Should().Be(1);
    }

    [Fact]
    public async Task TheHardDelete_ClosesTheRowInTheSameTransaction_TheRowSurvivesTheUser_AndIsAudited()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        await DueNowAsync(deletion.Id);

        await RunDeletionJobAsync();

        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == api.UserId))).Should().BeFalse();
        var processed = await _kit.DeletionOfAsync(api.UserId);
        processed.Status.Should().Be(DataDeletionStatus.Processed);
        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        row.Status.Should().Be(DataSubjectRequestStatus.Completed);
        row.Outcome.Should().Be(DataSubjectRequestOutcome.Fulfilled);
        row.CompletedAt.Should().Be(processed.ProcessedAt);
        row.UserId.Should().Be(api.UserId, "sổ giữ id sau khi khách bị xoá cứng (không chụp email)");
        (await _kit.InDbAsync(db => db.AuditLogs.CountAsync(a => a.EventType == AuditEvents.DataDeletionProcessed && a.UserId == api.UserId))).Should().Be(1);
    }

    [Fact]
    public async Task ARequestCancelledAfterTheJobReadIt_IsNotHardDeleted()
    {
        var api = await RequestDeletionAsync();
        var stale = await _kit.DeletionOfAsync(api.UserId);   // job đã đọc dòng này khi còn pending
        var admin = await _kit.AdminAsync();
        await _kit.ExpectAsync(HttpMethod.Post, $"/api/v1/admin/data-deletion-requests/{stale.Id}/cancel", admin.Token, new { reason = "đổi ý" }, HttpStatusCode.OK);

        bool deleted;
        using (var scope = _factory.Services.CreateScope())
        {
            deleted = await scope.ServiceProvider.GetRequiredService<IUserHardDeleter>().ProcessDeletionAsync(stale, DateTimeOffset.UtcNow);
        }

        deleted.Should().BeFalse();
        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == api.UserId))).Should().BeTrue();
        (await _kit.LedgerForDeletionAsync(stale.Id)).Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
    }

    [Fact]
    public async Task TheRolePermissionRows_CarryTheNewBits()
    {
        var staff = await _kit.InDbAsync(db => db.RolePermissions.AsNoTracking().Where(r => r.Role == UserRole.Staff).Select(r => r.Capabilities).SingleAsync());
        var manager = await _kit.InDbAsync(db => db.RolePermissions.AsNoTracking().Where(r => r.Role == UserRole.OpsManager).Select(r => r.Capabilities).SingleAsync());

        (staff & 8_388_608).Should().NotBe(0, "Staff có HandleDataRequests");
        (staff & 16_777_216).Should().Be(0, "Staff không có ViewDataRequestCompliance");
        (manager & 25_165_824).Should().Be(25_165_824);
    }

    [Fact]
    public async Task TheSchema_AllowsOneOpenAccessRowPerCustomer_AndChecksClosedRowsHaveAnOutcome()
    {
        var customer = await _kit.AccountAsync(UserRole.User);
        DataSubjectRequest Row() => new()
        {
            Id = Guid.NewGuid(), UserId = customer.Id, Type = DataSubjectRequestType.Access, Source = DataSubjectRequestSource.Staff,
            ReceivedAt = DateTimeOffset.UtcNow, CompleteDueAt = DateTimeOffset.UtcNow.AddDays(10), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };

        await _kit.InDbAsync(async db => { db.DataSubjectRequests.Add(Row()); return await db.SaveChangesAsync(); });
        var duplicate = () => _kit.InDbAsync(async db => { db.DataSubjectRequests.Add(Row()); return await db.SaveChangesAsync(); });
        await duplicate.Should().ThrowAsync<DbUpdateException>();

        var closedWithoutOutcome = () => _kit.InDbAsync(async db =>
        {
            var row = Row();
            row.UserId = null;
            row.Status = DataSubjectRequestStatus.Completed;
            row.CompletedAt = DateTimeOffset.UtcNow;
            db.DataSubjectRequests.Add(row);
            return await db.SaveChangesAsync();
        });
        await closedWithoutOutcome.Should().ThrowAsync<DbUpdateException>();
    }

    private Task DueNowAsync(Guid deletionId)
        => _kit.InDbAsync(async db =>
        {
            (await db.DataDeletionRequests.SingleAsync(d => d.Id == deletionId)).ScheduledHardDeleteAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            return await db.SaveChangesAsync();
        });

    private async Task RunDeletionJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DataDeletionJob>().RunAsync();
    }
}
