using System.Net;
using FinMate.API.Controllers;
using FinMate.API.Controllers.Ops;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.DataRequests;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98 (D10, S10): ticket <c>PersonalDataRequest</c> tự vào sổ; chỉ tin nhân viên gửi khách làm đạt mốc tiếp nhận.</summary>
[Collection("Integration")]
public class DataRequestTicketTests : IClassFixture<DataExportApiFactory>, IAsyncLifetime
{
    private const string Tickets = "/api/v1/support/tickets";
    private const string OpsTickets = "/api/v1/ops/tickets";

    private readonly DataExportApiFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public DataRequestTicketTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
    }

    public Task InitializeAsync() => _kit.SaveConfigAsync(new { features = new { support = true } });

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<(DataRequestTestKit.Account Customer, Guid TicketId)> TicketAsync(SupportTicketCategory category)
    {
        var customer = await _kit.AccountAsync(UserRole.User);
        var (ticket, _) = await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(category, "Dữ liệu của tôi", "Tôi muốn biết công ty giữ gì về tôi"), HttpStatusCode.Created);
        return (customer, ticket.GetProperty("ticket").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task APersonalDataTicket_OpensAnOtherRow_WithTheAcknowledgementTracked()
    {
        var (customer, ticketId) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.TicketId == ticketId));
        var createdAt = await _kit.InDbAsync(db => db.SupportTickets.Where(t => t.Id == ticketId).Select(t => t.CreatedAt).SingleAsync());
        row.Type.Should().Be(DataSubjectRequestType.Other);
        row.Source.Should().Be(DataSubjectRequestSource.Ticket);
        row.UserId.Should().Be(customer.Id);
        row.ReceivedAt.Should().Be(createdAt);
        row.AckDueAt.Should().Be(LegalDeadlineCalculator.Due(createdAt, new DataRequestDeadlines().Acknowledge, [], []));
        row.AcknowledgedAt.Should().BeNull("ngoại lệ có chủ ý: ticket cần người trả lời");
        row.CompleteDueAt.Should().Be(LegalDeadlineCalculator.EndOfDay(FinMate.Application.Common.VietnamTime.DateOf(createdAt).AddDays(10)));
    }

    [Fact]
    public async Task OtherTicketCategories_StayOutOfTheLedger()
    {
        var (_, ticketId) = await TicketAsync(SupportTicketCategory.Question);

        (await _kit.InDbAsync(db => db.DataSubjectRequests.AnyAsync(r => r.TicketId == ticketId))).Should().BeFalse();
    }

    [Fact]
    public async Task AnInternalNoteDoesNotAcknowledge_AReplyToTheCustomerDoes_AndAPriorityChangeKeepsTheDeadline()
    {
        var (_, ticketId) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        await _kit.ExpectAsync(HttpMethod.Post, $"{OpsTickets}/{ticketId}/claim", staff.Token, null, HttpStatusCode.OK);
        var before = await RowAsync(ticketId);

        await _kit.ExpectAsync(HttpMethod.Post, $"{OpsTickets}/{ticketId}/messages", staff.Token, new OpsTicketMessageRequest("Ghi chú nội bộ", true), HttpStatusCode.OK);
        (await RowAsync(ticketId)).AcknowledgedAt.Should().BeNull("S10: ghi chú nội bộ không tính");

        await _kit.ExpectAsync(HttpMethod.Patch, $"{OpsTickets}/{ticketId}/priority", manager.Token, new OpsTicketPriorityRequest(SupportTicketPriority.P3), HttpStatusCode.OK);
        (await RowAsync(ticketId)).CompleteDueAt.Should().Be(before.CompleteDueAt, "đổi ưu tiên ticket không đổi hạn luật định");

        await _kit.ExpectAsync(HttpMethod.Post, $"{OpsTickets}/{ticketId}/messages", staff.Token, new OpsTicketMessageRequest("Chúng tôi đã nhận yêu cầu", false), HttpStatusCode.OK);
        var acknowledged = await RowAsync(ticketId);
        acknowledged.AcknowledgedAt.Should().NotBeNull();
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == acknowledged.Id && e.Kind == DataSubjectRequestEventKind.Acknowledged && e.ActorUserId == staff.Id)))
            .Should().Be(1);

        await _kit.ExpectAsync(HttpMethod.Post, $"{OpsTickets}/{ticketId}/messages", staff.Token, new OpsTicketMessageRequest("Thêm thông tin", false), HttpStatusCode.OK);
        (await RowAsync(ticketId)).AcknowledgedAt.Should().Be(acknowledged.AcknowledgedAt, "chỉ lần trả lời đầu");
    }

    private Task<FinMate.Domain.Entities.DataSubjectRequest> RowAsync(Guid ticketId)
        => _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.TicketId == ticketId));

    [Fact]
    public async Task TwentyCreateAndCloseCycles_LeaveExactlyOneOpenTicketRow_AndOneSetOfReminders()
    {
        // Issue 8 (greptile-security): chặn ngập sổ bằng gom ticket vào một dòng mở; đóng ticket không đóng dòng (mục 3, D10).
        var customer = await _kit.AccountAsync(UserRole.User);
        for (var i = 0; i < 20; i++)
        {
            var (ticket, _) = await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
                new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, $"Lần {i}", "Xin dữ liệu"), HttpStatusCode.Created);
            await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticket.GetProperty("ticket").GetProperty("id").GetGuid()}/close", customer.Token, null, HttpStatusCode.OK);
        }

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.UserId == customer.Id));
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        row.Source.Should().Be(DataSubjectRequestSource.Ticket);
        (await EventCountAsync(row.Id, DataSubjectRequestEventKind.Linked)).Should().Be(19, "ticket đầu tạo dòng, 19 ticket sau được gom vào");
        (await EventCountAsync(row.Id, DataSubjectRequestEventKind.TicketClosed)).Should().Be(20);

        var email = new RecordingEmailSender();
        await NotifyAsync(email, row.AckDueAt!.Value.AddHours(-2));
        var shortId = row.Id.ToString("N")[..8];
        var mentioning = email.Sent.Where(m => m.Body.Contains(shortId)).ToList();
        mentioning.Should().NotBeEmpty();
        mentioning.Should().OnlyContain(m => System.Text.RegularExpressions.Regex.Matches(m.Body, shortId).Count == 1, "một dòng, một lần nhắc mỗi người nhận");
        mentioning.Select(m => m.To).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task TwoTicketsCreatedAtTheSameTime_StillLeaveOneOpenTicketRow()
    {
        var customer = await _kit.AccountAsync(UserRole.User);

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(i => _kit.SendAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, $"Song song {i}", "Xin dữ liệu"))));

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created, "trùng dòng không làm hỏng việc tạo ticket");
        (await _kit.InDbAsync(db => db.SupportTickets.CountAsync(t => t.RequesterUserId == customer.Id))).Should().Be(2);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.UserId == customer.Id && r.Status == DataSubjectRequestStatus.Open))).Should().Be(1);
    }

    [Fact]
    public async Task TheDatabase_RefusesASecondOpenTicketRowForTheSameCustomer()
    {
        var customer = await _kit.AccountAsync(UserRole.User);
        FinMate.Domain.Entities.DataSubjectRequest Row() => new()
        {
            Id = Guid.NewGuid(), UserId = customer.Id, Type = DataSubjectRequestType.Other, Source = DataSubjectRequestSource.Ticket,
            ReceivedAt = DateTimeOffset.UtcNow, CompleteDueAt = DateTimeOffset.UtcNow.AddDays(10), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        await _kit.InDbAsync(async db => { db.DataSubjectRequests.Add(Row()); return await db.SaveChangesAsync(); });

        var second = () => _kit.InDbAsync(async db => { db.DataSubjectRequests.Add(Row()); return await db.SaveChangesAsync(); });

        await second.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task ClosingAnOldTicket_DoesNotWriteIntoANewerUnrelatedRequest()
    {
        // PR #43 [P2] (3): ticket A có dòng RA, Staff đóng RA trong khi ticket A còn mở; ticket B mở dòng RB. Đóng A không được ghi vào lịch sử RB.
        var (customer, ticketA) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        var rowA = await RowAsync(ticketA);
        var staff = await _kit.AccountAsync(UserRole.Staff);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{rowA.Id}/claim", staff.Token, null, HttpStatusCode.OK);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{rowA.Id}/complete", staff.Token, null, HttpStatusCode.OK);
        var (ticketB, _) = await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, "Yêu cầu mới", "Việc khác"), HttpStatusCode.Created);
        var rowB = await RowAsync(ticketB.GetProperty("ticket").GetProperty("id").GetGuid());
        rowB.Id.Should().NotBe(rowA.Id);

        await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticketA}/close", customer.Token, null, HttpStatusCode.OK);

        (await EventCountAsync(rowB.Id, DataSubjectRequestEventKind.TicketClosed)).Should().Be(0, "ticket A không thuộc yêu cầu B");
        (await EventCountAsync(rowA.Id, DataSubjectRequestEventKind.TicketClosed)).Should().Be(0, "dòng A đã đóng nên không còn nhận event");
    }

    [Fact]
    public async Task ClosingALinkedTicket_StillRecordsTicketClosedOnTheRowItWasLinkedTo()
    {
        var (customer, ticketA) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        var row = await RowAsync(ticketA);
        var (ticketB, _) = await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, "Bổ sung", "Thêm"), HttpStatusCode.Created);

        await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticketB.GetProperty("ticket").GetProperty("id").GetGuid()}/close", customer.Token, null, HttpStatusCode.OK);

        (await EventCountAsync(row.Id, DataSubjectRequestEventKind.TicketClosed)).Should().Be(1, "ticket B đã được ghi linked vào dòng này");
    }

    [Fact]
    public async Task StaffCreatingFromATicket_WhenTheCustomerAlreadyHasAnOpenTicketRow_GetsAConflictNotA500()
    {
        // PR #43 [P2] (2): chỉ mục một dòng mở nguồn ticket cũng áp lên dòng Staff tạo kèm ticketId.
        var (customer, ticketId) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        var existing = await RowAsync(ticketId);
        var staff = await _kit.AccountAsync(UserRole.Staff);

        var (error, _) = await _kit.ExpectAsync(HttpMethod.Post, DataRequestTestKit.Queue, staff.Token,
            new { type = "erasure", channel = "ticket", ticketId }, HttpStatusCode.Conflict);

        error.GetProperty("error").GetProperty("code").GetString().Should().Be(DataRequestErrorCodes.AlreadyOpen);
        error.GetProperty("error").GetProperty("message").GetString().Should().Contain(existing.Id.ToString());
        (await _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.UserId == customer.Id))).Should().Be(1);
    }

    private Task<int> EventCountAsync(Guid requestId, DataSubjectRequestEventKind kind)
        => _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == requestId && e.Kind == kind));

    private async Task NotifyAsync(RecordingEmailSender email, DateTimeOffset now)
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        await new DataRequestDeadlineNotifier(services.GetRequiredService<FinMate.Application.Common.Interfaces.IDataSubjectRequestRepository>(),
            services.GetRequiredService<FinMate.Application.Ops.IOpsAccessService>(), services.GetRequiredService<FinMate.Application.Common.Interfaces.ISystemConfigProvider>(),
            email, services.GetRequiredService<FinMate.Application.Monitoring.IIncidentService>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DataRequestDeadlineNotifier>.Instance).RunAsync(now);
    }

    [Fact]
    public async Task ClosingTheTicket_OfARowRetypedToAccessWithARunningExport_KeepsItOpen_AndTheReadyPackageClosesIt()
    {
        var customer = await new LoanTestApi(_factory, _client).SignUpAsync();
        var ticket = await customer.ExpectAsync(HttpMethod.Post, Tickets,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, "Bản sao", "Cho tôi bản sao dữ liệu"), HttpStatusCode.Created);
        var ticketId = ticket.GetProperty("ticket").GetProperty("id").GetGuid();
        var rowId = await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.TicketId == ticketId).Select(r => r.Id).SingleAsync());
        var staff = await _kit.AccountAsync(UserRole.Staff);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{rowId}/claim", staff.Token, null, HttpStatusCode.OK);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{rowId}/type", staff.Token, new { type = "access" }, HttpStatusCode.OK);
        var exportId = await customer.RequestExportAsync(_factory);
        await _kit.InDbAsync(db => db.PersonalDataExports.Where(e => e.Id == exportId).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.Status, PersonalDataExportStatus.Running).SetProperty(e => e.LeaseUntil, DateTimeOffset.UtcNow.AddMinutes(-1))));

        await customer.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticketId}/close", null, HttpStatusCode.OK);

        (await RowByIdAsync(rowId)).Status.Should().Be(DataSubjectRequestStatus.Open, "đóng ticket không đóng yêu cầu pháp lý");
        var (page, _) = await _kit.ExpectAsync(HttpMethod.Get, $"{DataRequestTestKit.Queue}?assignee=me&limit=200", staff.Token, null, HttpStatusCode.OK);
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Should().Contain(rowId);

        await _factory.RunJobAsync(exportId);
        var closed = await RowByIdAsync(rowId);
        closed.Status.Should().Be(DataSubjectRequestStatus.Completed);
        closed.Outcome.Should().Be(DataSubjectRequestOutcome.Fulfilled);
    }

    [Fact]
    public async Task ClosingTicketA_KeepsTheRowOpen_RecordsTicketClosedForA_AndRemindersContinue()
    {
        var (customer, ticketA) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, "Ticket B", "Bổ sung"), HttpStatusCode.Created);

        await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticketA}/close", customer.Token, null, HttpStatusCode.OK);

        var row = await RowAsync(ticketA);
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        var closedEvents = await _kit.InDbAsync(db => db.DataSubjectRequestEvents.AsNoTracking()
            .Where(e => e.RequestId == row.Id && e.Kind == DataSubjectRequestEventKind.TicketClosed).Select(e => e.Detail).ToListAsync());
        var detail = System.Text.Json.JsonDocument.Parse(closedEvents.Should().ContainSingle().Subject!).RootElement;
        detail.EnumerateObject().Select(p => p.Name).Should().Equal("ticketId");
        detail.GetProperty("ticketId").GetGuid().Should().Be(ticketA);
        DataRequestDeadlineNotifier.AlertsFor(row, row.CompleteDueAt.AddHours(-2), 24).Should().NotBeEmpty("dòng vẫn mở nên vẫn được nhắc hạn");
    }

    [Fact]
    public async Task TheSystemAutoClosingAResolvedTicket_DoesNotChangeTheRow()
    {
        var (_, ticketId) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        await _kit.InDbAsync(db => db.SupportTickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Status, SupportTicketStatus.Resolved).SetProperty(t => t.ResolvedAt, DateTimeOffset.UtcNow.AddDays(-8))));

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinMate.Application.Support.ISupportRetentionService>().RunAsync(DateTimeOffset.UtcNow);
        }

        (await _kit.InDbAsync(db => db.SupportTickets.Where(t => t.Id == ticketId).Select(t => t.Status).SingleAsync())).Should().Be(SupportTicketStatus.Closed);
        var row = await RowAsync(ticketId);
        row.Status.Should().Be(DataSubjectRequestStatus.Open);
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == row.Id && e.Kind == DataSubjectRequestEventKind.TicketClosed))).Should().Be(1);
    }

    [Fact]
    public async Task AnUnlinkedOtherRow_StaysOpenWhenTheTicketCloses_AndTheAssigneeCanRejectItAsWithdrawn()
    {
        var (customer, ticketId) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{ticketId}/close", customer.Token, null, HttpStatusCode.OK);
        var row = await RowAsync(ticketId);
        row.Status.Should().Be(DataSubjectRequestStatus.Open);

        var staff = await _kit.AccountAsync(UserRole.Staff);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{row.Id}/claim", staff.Token, null, HttpStatusCode.OK);
        await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/{row.Id}/reject", staff.Token, new { outcome = "customer_withdrew" }, HttpStatusCode.OK);

        (await RowByIdAsync(row.Id)).Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
    }

    private Task<FinMate.Domain.Entities.DataSubjectRequest> RowByIdAsync(Guid id)
        => _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));

    [Fact]
    public async Task ACustomerHasAtMostOneOpenTicketSourcedRow_FurtherTicketsAreLinkedToIt()
    {
        var (customer, first) = await TicketAsync(SupportTicketCategory.PersonalDataRequest);
        var (second, _) = await _kit.ExpectAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.PersonalDataRequest, "Lần hai", "Xin dữ liệu"), HttpStatusCode.Created);
        var secondId = second.GetProperty("ticket").GetProperty("id").GetGuid();

        var rows = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().Where(r => r.UserId == customer.Id).ToListAsync());
        rows.Should().ContainSingle().Which.TicketId.Should().Be(first);
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == rows[0].Id && e.Kind == DataSubjectRequestEventKind.Linked)))
            .Should().Be(1, "ticket thứ hai được ghi vào lịch sử của dòng đang mở");

        // Đóng ticket thứ hai (không phải ticket của dòng) không rút dòng.
        await _kit.ExpectAsync(HttpMethod.Post, $"{Tickets}/{secondId}/close", customer.Token, null, HttpStatusCode.OK);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == rows[0].Id).Select(r => r.Status).SingleAsync())).Should().Be(DataSubjectRequestStatus.Open);
    }
}
