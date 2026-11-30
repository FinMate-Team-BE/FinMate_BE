using System.Net;
using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.DataRequests;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98 (D12, D13, S7): hàng chờ của đội vận hành. Quyền đọc từ DB, không lộ email thật, nhân viên không đóng tay được cung cấp/xoá.</summary>
[Collection("Integration")]
public class OpsDataRequestsControllerTests : IClassFixture<DataExportApiFactory>
{
    private const string Queue = DataRequestTestKit.Queue;

    private readonly DataExportApiFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public OpsDataRequestsControllerTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
    }

    private static object EmailRequest(string type, Guid? customer, DateTimeOffset receivedAt)
        => new { type, channel = "email", receivedAt, customerUserId = customer };

    [Fact]
    public async Task OrdinaryUsers_AreForbidden_AndStaffWithoutTheBitToo()
    {
        var user = await _kit.AccountAsync(UserRole.User);
        (await _kit.SendAsync(HttpMethod.Get, Queue, user.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var staff = await _kit.AccountAsync(UserRole.Staff);
        await SetStaffBitAsync(false);
        try
        {
            (await _kit.SendAsync(HttpMethod.Get, Queue, staff.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "quyền đọc từ DB mỗi lần");
        }
        finally
        {
            await SetStaffBitAsync(true);
        }

        (await _kit.SendAsync(HttpMethod.Get, Queue, staff.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task StaffCreateAnOtherRequestFromEmail_TheAckDeadlineIsTracked_AndTheyCompleteIt()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var friday = new DateTimeOffset(2026, 11, 27, 17, 0, 0, TimeSpan.FromHours(7));
        var receivedAt = friday <= DateTimeOffset.UtcNow ? friday : DateTimeOffset.UtcNow.AddHours(-1);

        var (created, raw) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", customer.Id, receivedAt), HttpStatusCode.Created);

        var request = created.GetProperty("request");
        request.GetProperty("type").GetString().Should().Be("other");
        request.GetProperty("source").GetString().Should().Be("staff");
        request.GetProperty("assignee").GetProperty("userId").GetGuid().Should().Be(staff.Id, "người tạo là người phụ trách");
        request.GetProperty("ackDueAt").GetDateTimeOffset().Should().Be(
            LegalDeadlineCalculator.Due(receivedAt, new() { Days = 2, Unit = "workingDays" }, [], []));
        request.GetProperty("acknowledgedAt").ValueKind.Should().Be(JsonValueKind.Null);
        request.GetProperty("customer").GetProperty("maskedEmail").GetString().Should().NotBe(customer.Email);
        raw.Should().NotContain(customer.Email);
        var id = request.GetProperty("id").GetGuid();

        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/acknowledge", staff.Token, null, HttpStatusCode.OK);
        var (done, _) = await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/complete", staff.Token, null, HttpStatusCode.OK);

        done.GetProperty("request").GetProperty("status").GetString().Should().Be("completed");
        done.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("kind").GetString()).Should().Equal("received", "acknowledged", "completed");
        (await _kit.InDbAsync(db => db.AuditLogs.CountAsync(a => a.UserId == staff.Id && a.EventType.StartsWith("Ops.DataRequest.")))).Should().Be(3);
    }

    [Fact]
    public async Task TheDefaultListShowsOpenRequestsOnly()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var (open, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", null, DateTimeOffset.UtcNow.AddMinutes(-5)), HttpStatusCode.Created);
        var (closed, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", null, DateTimeOffset.UtcNow.AddMinutes(-5)), HttpStatusCode.Created);
        var closedId = closed.GetProperty("request").GetProperty("id").GetGuid();
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{closedId}/reject", staff.Token, new { outcome = "not_a_request" }, HttpStatusCode.OK);

        var ids = await ListIdsAsync(staff.Token, $"{Queue}?assignee=me&limit=200");
        ids.Should().Contain(open.GetProperty("request").GetProperty("id").GetGuid()).And.NotContain(closedId);
        (await ListIdsAsync(staff.Token, $"{Queue}?assignee=me&status=closed&limit=200")).Should().Contain(closedId);
    }

    [Fact]
    public async Task ClaimingTwice_Conflicts_AndOnlyManagersReassign()
    {
        var customer = await _kit.AccountAsync(UserRole.User);
        var first = await _kit.AccountAsync(UserRole.Staff);
        var second = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var id = await UnassignedRequestAsync();

        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/claim", first.Token, null, HttpStatusCode.OK);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/claim", second.Token, null, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.AlreadyAssigned);
        (await _kit.SendAsync(HttpMethod.Post, $"{Queue}/{id}/assign", first.Token, new { assigneeUserId = second.Id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/assign", manager.Token, new { assigneeUserId = customer.Id }, HttpStatusCode.UnprocessableEntity))
            .Should().Be(DataRequestErrorCodes.InvalidAssignee);

        var (assigned, _) = await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/assign", manager.Token, new { assigneeUserId = second.Id }, HttpStatusCode.OK);
        assigned.GetProperty("request").GetProperty("assignee").GetProperty("userId").GetGuid().Should().Be(second.Id);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/acknowledge", first.Token, null, HttpStatusCode.UnprocessableEntity)).Should().Be(DataRequestErrorCodes.NotAssignee);
    }

    [Fact]
    public async Task AccessAndErasure_AreNotClosedByHand_AndAPendingDeletionCannotBeRejected()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        var exportId = await api.RequestExportAsync(_factory);
        var accessId = await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.ExportId == exportId).Select(r => r.Id).SingleAsync());
        var staff = await _kit.AccountAsync(UserRole.Staff);
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{accessId}/claim", staff.Token, null, HttpStatusCode.OK);

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{accessId}/complete", staff.Token, null, HttpStatusCode.Conflict))
            .Should().Be(DataRequestErrorCodes.Linked, "review PR #43 (6): gắn với gói chưa Ready");
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{accessId}/acknowledge", staff.Token, null, HttpStatusCode.UnprocessableEntity))
            .Should().Be(DataRequestErrorCodes.NotTracked, "hệ thống tạo thì đã đạt mốc tiếp nhận");

        var deleting = await new LoanTestApi(_factory, _client).SignUpAsync();
        await deleting.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.OK);
        var erasureId = (await _kit.LedgerForDeletionAsync((await _kit.DeletionOfAsync(deleting.UserId)).Id)).Id;
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{erasureId}/claim", staff.Token, null, HttpStatusCode.OK);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{erasureId}/reject", staff.Token, new { outcome = "customer_withdrew" }, HttpStatusCode.Conflict))
            .Should().Be(DataRequestErrorCodes.Linked, "dừng yêu cầu xoá chỉ qua duyệt hai người");
        (await _kit.ErrorCodeAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("erasure", deleting.UserId, DateTimeOffset.UtcNow.AddHours(-1)), HttpStatusCode.Conflict))
            .Should().Be(DataRequestErrorCodes.AlreadyOpen);
    }

    [Fact]
    public async Task AStaffErasureRowLinkedToTheCustomersDeletion_CannotBeRetypedOrClosedByHand()
    {
        // Review PR #43 (6): đổi loại sang "other" rồi "complete" từng đóng tay được một yêu cầu xoá chưa xong.
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await new LoanTestApi(_factory, _client).SignUpAsync();
        var (created, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("erasure", customer.UserId, DateTimeOffset.UtcNow.AddHours(-1)), HttpStatusCode.Created);
        var id = created.GetProperty("request").GetProperty("id").GetGuid();
        await customer.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.OK);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.DeletionRequestId).SingleAsync())).Should().NotBeNull("yêu cầu xoá gắn vào dòng Staff tạo");

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/type", staff.Token, new { type = "other" }, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/complete", staff.Token, null, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "duplicate" }, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        row.Type.Should().Be(DataSubjectRequestType.Erasure);
        DataRequestDeadlineNotifier.AlertsFor(row, row.CompleteDueAt.AddHours(-2), 24).Should().NotBeEmpty("dòng vẫn mở nên vẫn được nhắc hạn");
    }

    [Fact]
    public async Task AStaffAccessRowLinkedToAnUnfinishedExport_CannotBeRetypedOrClosedByHand()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await new LoanTestApi(_factory, _client).SignUpAsync();
        var (created, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("access", customer.UserId, DateTimeOffset.UtcNow.AddHours(-1)), HttpStatusCode.Created);
        var id = created.GetProperty("request").GetProperty("id").GetGuid();
        var exportId = await customer.RequestExportAsync(_factory);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.ExportId).SingleAsync())).Should().Be(exportId);

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/type", staff.Token, new { type = "other" }, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/complete", staff.Token, null, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "duplicate" }, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        DataRequestDeadlineNotifier.AlertsFor(row, row.CompleteDueAt.AddHours(-2), 24).Should().NotBeEmpty();
    }

    /// <summary>Dòng "access" Staff tạo cho một khách, đã gắn với một gói xuất của khách đó; trả (id dòng, khách, id gói).</summary>
    private async Task<(Guid RowId, LoanTestApi Customer, Guid ExportId, DataRequestTestKit.Account Staff)> LinkedAccessRowAsync()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await new LoanTestApi(_factory, _client).SignUpAsync();
        var (created, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("access", customer.UserId, DateTimeOffset.UtcNow.AddHours(-1)), HttpStatusCode.Created);
        var exportId = await customer.RequestExportAsync(_factory);
        return (created.GetProperty("request").GetProperty("id").GetGuid(), customer, exportId, staff);
    }

    [Fact]
    public async Task AnAccessRowWhoseExportFailed_CanBeRejectedAsWithdrawnOrDuplicate_ButNotCompleted()
    {
        // Review PR #43, sửa tiếp #6: gói Failed là trạng thái cuối; không để dòng mở mãi và nhắc quá hạn mãi.
        var (id, customer, exportId, staff) = await LinkedAccessRowAsync();
        await customer.SetStatusAsync(exportId, PersonalDataExportStatus.Failed, FinMate.Application.Common.Exceptions.DataExportFailureCodes.InternalError, counts: false);

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/complete", staff.Token, null, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked, "access chỉ đóng tự động");
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "unverifiable" }, HttpStatusCode.Conflict))
            .Should().Be(DataRequestErrorCodes.Linked, "chỉ khách rút hoặc trùng");
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/type", staff.Token, new { type = "other" }, HttpStatusCode.Conflict)).Should().Be(DataRequestErrorCodes.Linked);

        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "customer_withdrew" }, HttpStatusCode.OK);

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));
        row.Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
        row.Outcome.Should().Be(DataSubjectRequestOutcome.CustomerWithdrew);
        DataRequestDeadlineNotifier.AlertsFor(row, row.CompleteDueAt.AddDays(1), 24).Should().BeEmpty("dòng đã đóng thì hết nhắc hạn");
    }

    [Fact]
    public async Task AnAccessRowWhoseExportFailed_CanBeRejectedAsDuplicate()
    {
        var (id, customer, exportId, staff) = await LinkedAccessRowAsync();
        await customer.SetStatusAsync(exportId, PersonalDataExportStatus.Failed, FinMate.Application.Common.Exceptions.DataExportFailureCodes.InternalError, counts: false);

        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "duplicate" }, HttpStatusCode.OK);

        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.Status).SingleAsync())).Should().Be(DataSubjectRequestStatus.Rejected);
    }

    [Fact]
    public async Task AnAccessRowWhoseExportIsRunning_CannotBeRejected()
    {
        var (id, customer, exportId, staff) = await LinkedAccessRowAsync();
        await customer.SetStatusAsync(exportId, PersonalDataExportStatus.Running);

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/reject", staff.Token, new { outcome = "customer_withdrew" }, HttpStatusCode.Conflict))
            .Should().Be(DataRequestErrorCodes.Linked);
    }

    [Fact]
    public async Task ATypeChange_RecomputesTheDeadline_BeforeAcknowledgement()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var receivedAt = DateTimeOffset.UtcNow.AddHours(-2);
        var (created, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", customer.Id, receivedAt), HttpStatusCode.Created);
        var id = created.GetProperty("request").GetProperty("id").GetGuid();

        var (changed, _) = await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/type", staff.Token, new { type = "erasure" }, HttpStatusCode.OK);

        changed.GetProperty("request").GetProperty("completeDueAt").GetDateTimeOffset()
            .Should().Be(LegalDeadlineCalculator.EndOfDay(VietnamTime.DateOf(receivedAt).AddDays(20)));
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/{id}/acknowledge", staff.Token, null, HttpStatusCode.OK);
        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/{id}/type", staff.Token, new { type = "other" }, HttpStatusCode.UnprocessableEntity))
            .Should().Be(DataRequestErrorCodes.TypeLocked);
    }

    [Fact]
    public async Task CustomerLookup_AuditsOnlyTheFoundId_AndIsRateLimited()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var pending = await _kit.AccountAsync(UserRole.User, u => u.DeletedAt = DateTimeOffset.UtcNow);
        var colleague = await _kit.AccountAsync(UserRole.Staff);

        var (found, raw) = await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = pending.Email.ToUpperInvariant() }, HttpStatusCode.OK);
        found.GetProperty("userId").GetGuid().Should().Be(pending.Id);
        found.GetProperty("deletionPending").GetBoolean().Should().BeTrue("tài khoản đang chờ xoá cũng tra được");
        raw.Should().NotContain(pending.Email);
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = "khong-co@finmate.local" }, HttpStatusCode.NotFound);
        await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = colleague.Email }, HttpStatusCode.NotFound);

        var audits = await _kit.InDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.UserId == staff.Id && a.EventType == AuditEvents.OpsDataRequestCustomerLookup).OrderBy(a => a.CreatedAt).Select(a => a.Metadata).ToListAsync());
        audits.Should().HaveCount(3);
        audits[0].Should().Contain(pending.Id.ToString()).And.NotContain("@");
        audits.Skip(1).Should().OnlyContain(m => m == null, "không ghi gì về email khi không thấy");

        for (var i = 3; i < 20; i++)
        {
            await _kit.ExpectAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = "khong-co@finmate.local" }, HttpStatusCode.NotFound);
        }

        (await _kit.ErrorCodeAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = pending.Email }, HttpStatusCode.TooManyRequests))
            .Should().Be(DataRequestErrorCodes.LookupRateLimited);
    }

    /// <summary>Dòng do hệ thống tạo (xuất gói) chưa có người phụ trách.</summary>
    private async Task<Guid> UnassignedRequestAsync()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        var exportId = await api.RequestExportAsync(_factory);
        return await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.ExportId == exportId).Select(r => r.Id).SingleAsync());
    }

    [Fact]
    public async Task ParallelCustomerLookups_CannotExceedTheHourlyCap()
    {
        // Security review PR #43 (Issue 1, 2): đọc-sửa-ghi trên cache để lượt song song vượt giới hạn; giờ đếm nguyên tử trong DB.
        var staff = await _kit.AccountAsync(UserRole.Staff);

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(i =>
            _kit.SendAsync(HttpMethod.Post, $"{Queue}/lookup-customer", staff.Token, new { email = $"khong-co-{i}@finmate.local" })));

        responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(30, "tối đa 20 lượt mỗi giờ, kể cả khi 50 request gửi cùng lúc");
        responses.Count(r => r.StatusCode == HttpStatusCode.NotFound).Should().Be(20);
        (await _kit.InDbAsync(db => db.AuditLogs.CountAsync(a => a.UserId == staff.Id && a.EventType == AuditEvents.OpsDataRequestCustomerLookup))).Should().Be(20);
    }

    [Fact]
    public async Task ASecondOpenOtherRowForTheSameCustomer_IsAConflict()
    {
        // Security review PR #43 (Issue 4): dòng "other" từng không có giới hạn mỗi khách.
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var (first, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", customer.Id, DateTimeOffset.UtcNow.AddHours(-1)), HttpStatusCode.Created);

        var (error, _) = await _kit.ExpectAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", customer.Id, DateTimeOffset.UtcNow.AddMinutes(-30)), HttpStatusCode.Conflict);

        error.GetProperty("error").GetProperty("code").GetString().Should().Be(DataRequestErrorCodes.AlreadyOpen);
        error.GetProperty("error").GetProperty("message").GetString().Should().Contain(first.GetProperty("request").GetProperty("id").GetGuid().ToString());
    }

    [Fact]
    public async Task OneStaffMember_CannotCreateMoreThanTheHourlyCap_EvenInParallel()
    {
        // Issue 4: dòng không xác định được khách thì không có giới hạn mỗi khách; giới hạn mỗi nhân viên (staffCreatesPerHour, 30) chặn việc làm ngập hàng chờ.
        var staff = await _kit.AccountAsync(UserRole.Staff);

        var responses = await Task.WhenAll(Enumerable.Range(0, 35).Select(_ =>
            _kit.SendAsync(HttpMethod.Post, Queue, staff.Token, EmailRequest("other", null, DateTimeOffset.UtcNow.AddMinutes(-5)))));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(30);
        responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(5);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.CreatedByUserId == staff.Id))).Should().Be(30);
    }

    private async Task<List<Guid>> ListIdsAsync(string token, string url)
    {
        var (page, _) = await _kit.ExpectAsync(HttpMethod.Get, url, token, null, HttpStatusCode.OK);
        return page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
    }

    private Task SetStaffBitAsync(bool on)
        => _kit.InDbAsync(async db =>
        {
            var row = await db.RolePermissions.SingleAsync(r => r.Role == UserRole.Staff);
            row.Capabilities = on ? row.Capabilities | 8_388_608 : row.Capabilities & ~8_388_608L;
            return await db.SaveChangesAsync();
        });
}
