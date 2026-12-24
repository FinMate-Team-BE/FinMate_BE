using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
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

public class OpsTicketActionsReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ClaimCases => UnitReportCaseData.Ids("Function419", typeof(OpsTicketActionsReportTests).FullName!);
    public static IEnumerable<object[]> ReplyCases => UnitReportCaseData.Ids("Function420", typeof(OpsTicketActionsReportTests).FullName!);
    public static IEnumerable<object[]> StatusCases => UnitReportCaseData.Ids("Function421", typeof(OpsTicketActionsReportTests).FullName!);
    public static IEnumerable<object[]> AssignCases => UnitReportCaseData.Ids("Function422", typeof(OpsTicketActionsReportTests).FullName!);

    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid Colleague = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static Guid? Who(string v) => v switch { "actor" => UserId, "other" => Colleague, "customer" => OtherId, _ => null };

    private static (ReportServiceMocks C, SupportTicket? Ticket) Mocks(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, It.IsAny<OpsCapability>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        c.M<IOpsAccessService>().Setup(a => a.HasAsync(UserRole.Staff, OpsCapability.ManageTickets, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("manageTickets"));
        var ticket = d.InputString("status") == "missing" ? null : new SupportTicket
        {
            Id = TicketId,
            RequesterUserId = Who(d.InputString("requester"))!.Value,
            AssigneeUserId = Who(d.InputString("assignee")),
            Status = Enum.Parse<SupportTicketStatus>(d.InputString("status")),
            ResolvedAt = d.InputString("status") == "Resolved" ? Now : null,
        };
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(ticket);
        c.M<ISupportRepository>().Setup(r => r.GetRowAsync(TicketId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ticket is null ? null : new OpsTicketRow(ticket, "Customer", null));
        c.M<ISupportRepository>().Setup(r => r.ListMessagesAsync(TicketId, true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ISupportRepository>().Setup(r => r.ListAttachmentsAsync(TicketId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return (c, ticket);
    }

    private static void AssertNothingSaved(ReportServiceMocks c) =>
        c.M<ISupportRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

    [Theory, MemberData(nameof(ClaimCases))]
    public async Task Claim_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);
        var act = () => c.Create<OpsTicketService>().ClaimAsync(UserId, TicketId, null);
        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            ticket!.AssigneeUserId.Should().Be(UserId);
            ticket.Status.ToString().Should().Be(d.ExpectedString("status"));
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsTicketClaimed, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            AssertNothingSaved(c);
        }
    }

    [Theory, MemberData(nameof(ReplyCases))]
    public async Task Reply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);
        SupportTicketMessage? message = null;
        c.M<ISupportRepository>().Setup(r => r.AddMessage(It.IsAny<SupportTicketMessage>())).Callback<SupportTicketMessage>(m => message = m);
        var len = (int)d.Input.GetProperty("bodyLength").GetInt64();
        var internalNote = d.InputBool("internalNote");
        var act = () => c.Create<OpsTicketService>().ReplyAsync(UserId, TicketId, len < 0 ? null : " " + new string('b', len) + " ", internalNote);
        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            message!.Kind.ToString().Should().Be(internalNote ? "InternalNote" : "Staff");
            message.Body.Length.Should().Be(len);
            ticket!.Status.ToString().Should().Be(d.ExpectedString("status"));
            if (internalNote) { ticket.FirstRespondedAt.Should().BeNull(); } else { ticket.FirstRespondedAt.Should().NotBeNull(); }
            c.M<IPushNotificationService>().Verify(p => p.NotifyAsync(OtherId, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()),
                internalNote ? Times.Never() : Times.Once());
        }
        else
        {
            await AssertErrorAsync(act, d);
            message.Should().BeNull();
            AssertNothingSaved(c);
        }
    }

    [Theory, MemberData(nameof(StatusCases))]
    public async Task SetStatus_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);
        var target = Enum.Parse<SupportTicketStatus>(d.InputString("target"));
        var act = () => c.Create<OpsTicketService>().SetStatusAsync(UserId, TicketId, target, null);
        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            if (target == SupportTicketStatus.Closed)
            {
                c.M<ISupportRepository>().Verify(r => r.CloseTicketAsync(ticket!, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
            }
            else
            {
                ticket!.Status.Should().Be(target);
                if (target == SupportTicketStatus.Resolved) { ticket.ResolvedAt.Should().NotBeNull(); } else { ticket.ResolvedAt.Should().BeNull(); }
            }

            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsTicketStatusChanged, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()),
                changed ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            AssertNothingSaved(c);
        }
    }

    [Theory, MemberData(nameof(AssignCases))]
    public async Task Assign_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, ticket) = Mocks(d);
        var state = d.InputString("newAssignee");
        var assigneeId = state switch { "customer" => OtherId, "self" => UserId, _ => Colleague };
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(assigneeId, It.IsAny<CancellationToken>())).ReturnsAsync(state switch
        {
            "missing" => null,
            "locked" => new User { Id = assigneeId, Role = UserRole.Staff, IsLocked = true },
            "customer" => new User { Id = assigneeId, Role = UserRole.User },
            _ => new User { Id = assigneeId, Role = UserRole.Staff },
        });
        c.M<IOpsAccessService>().Setup(a => a.HasAsync(UserRole.Staff, OpsCapability.HandleTickets, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        c.M<IOpsAccessService>().Setup(a => a.HasAsync(UserRole.User, OpsCapability.HandleTickets, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var act = () => c.Create<OpsTicketService>().AssignAsync(UserId, TicketId, assigneeId, null);
        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            ticket!.AssigneeUserId.Should().Be(assigneeId);
            ticket.Status.ToString().Should().Be(d.ExpectedString("status"));
            c.M<ISupportRepository>().Verify(r => r.EndGrantsAsync(TicketId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("grantsEnded").GetBoolean() ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsTicketAssigned, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            AssertNothingSaved(c);
        }
    }
}
