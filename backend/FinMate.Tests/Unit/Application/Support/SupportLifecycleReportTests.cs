using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Ops;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Support;

public class SupportLifecycleReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CloseCases => UnitReportCaseData.Ids("Function160", typeof(SupportLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> EscalateCases => UnitReportCaseData.Ids("Function161", typeof(SupportLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function162", typeof(SupportLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> DenyCases => UnitReportCaseData.Ids("Function163", typeof(SupportLifecycleReportTests).FullName!);
    public static IEnumerable<object[]> RevokeCases => UnitReportCaseData.Ids("Function164", typeof(SupportLifecycleReportTests).FullName!);

    [Theory, MemberData(nameof(CloseCases))]
    public async Task Close_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var ticket = new SupportTicket { Id = EntityId };
        var settings = new SupportSettings { AttachmentRetentionDays = (int)d.Input.GetProperty("retentionDays").GetInt64() };
        var ledger = d.InputBool("ledgerConfigured") ? c.M<IDataSubjectRequestLedger>().Object : null;
        await SupportTicketClosing.CloseAsync(c.M<ISupportRepository>().Object, ticket, settings, Now, default, ledger);
        c.M<ISupportRepository>().Verify(r => r.CloseTicketAsync(ticket, Now, Now.AddDays(settings.AttachmentRetentionDays), It.IsAny<CancellationToken>()), Times.Once);
        c.M<IDataSubjectRequestLedger>().Verify(r => r.RecordTicketClosedAsync(ticket, Now, It.IsAny<CancellationToken>()), Times.Exactly(ledger is null ? 0 : 1));
    }

    [Theory, MemberData(nameof(EscalateCases))]
    public async Task Escalate_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var ticket = new SupportTicket { Id = EntityId, RequesterUserId = OtherId, AssigneeUserId = d.InputBool("assignedToActor") ? UserId : OtherId,
            Status = Enum.Parse<SupportTicketStatus>(d.InputString("status")) };
        c.M<IOpsAccessService>().Setup(r => r.RequireAsync(UserId, OpsCapability.HandleTickets, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId, Role = UserRole.Staff });
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("ticketExists") ? ticket : null);
        c.M<ISupportRepository>().Setup(r => r.GetRowAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new OpsTicketRow(ticket, "Customer", "Staff"));
        c.M<ISupportRepository>().Setup(r => r.ListMessagesAsync(EntityId, true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ISupportRepository>().Setup(r => r.ListAttachmentsAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var act = () => c.Create<OpsTicketService>().EscalateAsync(UserId, EntityId, d.InputNullableString("note"), null);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); ticket.Status.Should().Be(SupportTicketStatus.Escalated); ticket.ResolvedAt.Should().BeNull();
        c.M<ISupportRepository>().Verify(r => r.AddMessage(It.Is<SupportTicketMessage>(m => m.Kind == SupportMessageKind.InternalNote && m.Body == "Tried restart")), Times.Once);
        c.M<ISupportRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private async Task Access(string id, string action)
    {
        var d = UnitReportCaseData.Load(id); d.Record(output); var c = new ReportServiceMocks();
        c.Document = c.Document with { Features = c.Document.Features with { Support = d.InputBool("supportEnabled") } };
        var ticket = new SupportTicket { Id = EntityId, RequesterUserId = UserId, Status = SupportTicketStatus.New };
        var grant = new SupportAccessGrant { Id = OtherId, TicketId = EntityId, Status = Enum.Parse<SupportAccessStatus>(d.InputString("status")),
            Scopes = d.InputBool("draftScope") ? SupportAccessScope.Draft : (SupportAccessScope)1,
            RequestExpiresAt = DateTimeOffset.UtcNow.AddDays(d.InputBool("expired") ? -1 : 1) };
        c.M<ISupportRepository>().Setup(r => r.GetForRequesterAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("ticketExists") ? ticket : null);
        c.M<ISupportRepository>().Setup(r => r.GetGrantAsync(EntityId, OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(grant);
        var service = c.Create<SupportAccessService>();
        Func<Task> act = () => action switch { "approve" => service.ApproveAsync(UserId, EntityId, OtherId, null),
            "deny" => service.DenyAsync(UserId, EntityId, OtherId), _ => service.RevokeAsync(UserId, EntityId, OtherId) };
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); grant.Status.Should().Be(Enum.Parse<SupportAccessStatus>(d.ExpectedString("status")));
        c.M<ISupportRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(d.Expected.GetProperty("saveCount").GetInt32()));
        if (action == "approve") { grant.DecidedAt.Should().NotBeNull(); grant.ExpiresAt.Should().NotBeNull(); }
    }

    [Theory, MemberData(nameof(ApproveCases))]
    public Task Approve_ReportCase(string caseId) => Access(caseId, "approve");
    [Theory, MemberData(nameof(DenyCases))]
    public Task Deny_ReportCase(string caseId) => Access(caseId, "deny");
    [Theory, MemberData(nameof(RevokeCases))]
    public Task Revoke_ReportCase(string caseId) => Access(caseId, "revoke");
}
