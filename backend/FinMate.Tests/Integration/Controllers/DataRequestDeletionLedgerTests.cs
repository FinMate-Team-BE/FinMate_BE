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
        await api.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.OK);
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

    [Theory]
    [InlineData("ck_data_subject_requests_type", typeof(DataSubjectRequestType))]
    [InlineData("ck_data_subject_requests_source", typeof(DataSubjectRequestSource))]
    [InlineData("ck_data_subject_requests_status", typeof(DataSubjectRequestStatus))]
    [InlineData("ck_data_subject_requests_outcome", typeof(DataSubjectRequestOutcome))]
    [InlineData("ck_data_subject_request_events_kind", typeof(DataSubjectRequestEventKind))]
    public async Task EveryCheckConstraint_ListsExactlyTheEnumValues(string constraint, Type enumType)
    {
        // Review PR #43 (4): tên trong CHECK của migration phải khớp giá trị enum (cùng hàm đổi tên với value converter).
        var definition = await _kit.InDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT pg_get_constraintdef(oid) AS \"Value\" FROM pg_constraint WHERE conname = {constraint}").SingleAsync());
        var listed = System.Text.RegularExpressions.Regex.Matches(definition, "'([a-z_]+)'").Select(m => m.Groups[1].Value).ToHashSet();
        var expected = Enum.GetNames(enumType).Select(n => System.Text.RegularExpressions.Regex.Replace(n, "(?<!^)([A-Z])", "_$1").ToLowerInvariant()).ToHashSet();

        listed.Should().BeEquivalentTo(expected);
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

    // Lưu lỗi giả lập (S3): một trigger tạm làm hỏng việc ghi dòng sổ của đúng khách này; mọi thứ khác trong cùng lần lưu phải đứng yên.

    [Fact]
    public async Task SaveFailure_OnCreate_LeavesNoDeletionRequest_AndTheAccountActive()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();

        await using (await FailLedgerWritesAsync(api.UserId, "INSERT"))
        {
            (await api.SendAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" })).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        (await _kit.InDbAsync(db => db.DataDeletionRequests.AnyAsync(d => d.UserId == api.UserId))).Should().BeFalse();
        (await _kit.InDbAsync(db => db.DataSubjectRequests.AnyAsync(r => r.UserId == api.UserId))).Should().BeFalse();
        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().Where(u => u.Id == api.UserId).Select(u => u.DeletedAt).SingleAsync())).Should().BeNull();
    }

    [Fact]
    public async Task SaveFailure_OnAdminCancel_LeavesTheRequestPending_AndTheAccountDeleted()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var admin = await _kit.AdminAsync();

        await using (await FailLedgerWritesAsync(api.UserId, "UPDATE"))
        {
            (await _kit.SendAsync(HttpMethod.Post, $"/api/v1/admin/data-deletion-requests/{deletion.Id}/cancel", admin.Token, new { reason = "đổi ý" }))
                .StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        await NothingChangedAsync(api.UserId, deletion.Id);
    }

    [Fact]
    public async Task SaveFailure_OnApprovedCancelDeletion_LeavesTheRequestPending_AndTheAccountDeleted()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var (proposal, _) = await _kit.ExpectAsync(HttpMethod.Post, "/api/v1/ops/approvals", staff.Token,
            new OpsProposeApprovalRequest(OpsApprovalType.CancelDeletion, api.UserId, null, null, "Khách đổi ý"), HttpStatusCode.OK);

        await using (await FailLedgerWritesAsync(api.UserId, "UPDATE"))
        {
            (await _kit.SendAsync(HttpMethod.Post, $"/api/v1/ops/approvals/{proposal.GetProperty("id").GetGuid()}/approve", manager.Token, new OpsApprovalDecisionRequest(null)))
                .IsSuccessStatusCode.Should().BeFalse();
        }

        await NothingChangedAsync(api.UserId, deletion.Id);
        (await _kit.InDbAsync(db => db.OpsApprovalRequests.Where(a => a.Id == proposal.GetProperty("id").GetGuid()).Select(a => a.Status).SingleAsync()))
            .Should().Be(OpsApprovalStatus.Failed, "hồ sơ không ghi 'đã duyệt' cho việc chưa xảy ra");
    }

    [Fact]
    public async Task SaveFailure_OnHardDelete_KeepsTheUser_TheRequestPending_AndTheRowOpen()
    {
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        await DueNowAsync(deletion.Id);

        await using (await FailLedgerWritesAsync(api.UserId, "UPDATE"))
        {
            await RunDeletionJobAsync();   // job nuốt lỗi của từng người và thử lại đêm sau
        }

        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == api.UserId))).Should().BeTrue();
        await NothingChangedAsync(api.UserId, deletion.Id);
    }

    [Fact]
    public async Task AFailedHardDelete_LeavesNoTrace_AndDoesNotSpillIntoTheNextPersonsSave()
    {
        // Review PR #43 (1): lượt xoá của người thứ nhất lỗi ở bước lưu event "completed"; người thứ hai trong cùng lượt job phải đóng bình thường.
        var first = await RequestDeletionAsync();
        var second = await RequestDeletionAsync();
        var firstDeletion = await _kit.DeletionOfAsync(first.UserId);
        var secondDeletion = await _kit.DeletionOfAsync(second.UserId);
        var firstRow = await _kit.LedgerForDeletionAsync(firstDeletion.Id);
        await _kit.InDbAsync(db => db.DataDeletionRequests.Where(d => d.Id == firstDeletion.Id || d.Id == secondDeletion.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ScheduledHardDeleteAt, d => d.Id == firstDeletion.Id
                ? DateTimeOffset.UtcNow.AddMinutes(-2) : DateTimeOffset.UtcNow.AddMinutes(-1))));

        await using (await FailEventInsertsAsync(firstRow.Id))
        {
            await RunDeletionJobAsync();
        }

        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == first.UserId))).Should().BeTrue();
        (await _kit.DeletionOfAsync(first.UserId)).Status.Should().Be(DataDeletionStatus.Pending);
        (await _kit.LedgerForDeletionAsync(firstDeletion.Id)).Status.Should().Be(DataSubjectRequestStatus.Open);
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.AnyAsync(e => e.RequestId == firstRow.Id && e.Kind == DataSubjectRequestEventKind.Completed))).Should().BeFalse();
        (await _kit.InDbAsync(db => db.AuditLogs.AnyAsync(a => a.EventType == AuditEvents.DataDeletionProcessed && a.UserId == first.UserId))).Should().BeFalse();

        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == second.UserId))).Should().BeFalse("người thứ hai không bị kéo theo lỗi của người thứ nhất");
        (await _kit.LedgerForDeletionAsync(secondDeletion.Id)).Status.Should().Be(DataSubjectRequestStatus.Completed);
        (await _kit.InDbAsync(db => db.AuditLogs.CountAsync(a => a.EventType == AuditEvents.DataDeletionProcessed && a.UserId == second.UserId))).Should().Be(1);
    }

    /// <summary>Trigger tạm làm hỏng việc ghi event của một dòng sổ.</summary>
    private async Task<IAsyncDisposable> FailEventInsertsAsync(Guid requestId)
    {
        var name = $"dsar_fail_evt_{Guid.NewGuid():N}";
        var create = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "CREATE FUNCTION {0}() RETURNS trigger AS $$ BEGIN IF NEW.request_id = '{1}' THEN RAISE EXCEPTION 'simulated event failure'; END IF; RETURN NEW; END $$ LANGUAGE plpgsql; "
            + "CREATE TRIGGER {0} BEFORE INSERT ON data_subject_request_events FOR EACH ROW EXECUTE FUNCTION {0}();", name, requestId);
        await _kit.InDbAsync(db => db.Database.ExecuteSqlRawAsync(create));
        return new DropTrigger(_kit, name, "data_subject_request_events");
    }

    private async Task NothingChangedAsync(Guid userId, Guid deletionId)
    {
        (await _kit.DeletionOfAsync(userId)).Status.Should().Be(DataDeletionStatus.Pending);
        (await _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().Where(u => u.Id == userId).Select(u => u.DeletedAt).SingleAsync())).Should().NotBeNull();
        var row = await _kit.LedgerForDeletionAsync(deletionId);
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        row.CompletedAt.Should().BeNull();
    }

    /// <summary>Trigger tạm (BEFORE INSERT/UPDATE) ném lỗi cho dòng sổ của <paramref name="userId"/>; bị gỡ khi dispose. Bộ test tích hợp chạy tuần tự.</summary>
    private async Task<IAsyncDisposable> FailLedgerWritesAsync(Guid userId, string operation)
    {
        var name = $"dsar_fail_{Guid.NewGuid():N}";
        var create = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "CREATE FUNCTION {0}() RETURNS trigger AS $$ BEGIN IF NEW.user_id = '{1}' THEN RAISE EXCEPTION 'simulated ledger failure'; END IF; RETURN NEW; END $$ LANGUAGE plpgsql; "
            + "CREATE TRIGGER {0} BEFORE {2} ON data_subject_requests FOR EACH ROW EXECUTE FUNCTION {0}();", name, userId, operation);
        await _kit.InDbAsync(db => db.Database.ExecuteSqlRawAsync(create));
        return new DropTrigger(_kit, name, "data_subject_requests");
    }

    private sealed class DropTrigger(DataRequestTestKit kit, string name, string table) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            var drop = string.Format(System.Globalization.CultureInfo.InvariantCulture, "DROP TRIGGER {0} ON {1}; DROP FUNCTION {0}();", name, table);
            await kit.InDbAsync(db => db.Database.ExecuteSqlRawAsync(drop));
        }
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
