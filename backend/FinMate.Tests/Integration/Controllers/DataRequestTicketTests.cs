using System.Net;
using FinMate.API.Controllers;
using FinMate.API.Controllers.Ops;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.DataRequests;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98 (D10, S10): ticket <c>PersonalDataRequest</c> tự vào sổ; chỉ tin nhân viên gửi khách làm đạt mốc tiếp nhận.</summary>
[Collection("Integration")]
public class DataRequestTicketTests : IClassFixture<DataExportApiFactory>, IAsyncLifetime
{
    private const string Tickets = "/api/v1/support/tickets";
    private const string OpsTickets = "/api/v1/ops/tickets";

    private readonly DataRequestTestKit _kit;

    public DataRequestTicketTests(DataExportApiFactory factory)
    {
        _kit = new DataRequestTestKit(factory, factory.CreateClient());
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
}
