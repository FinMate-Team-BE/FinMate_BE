using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Ops;

public class OpsEmergencyLockReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function417", typeof(OpsEmergencyLockReportTests).FullName!);

    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    [Theory, MemberData(nameof(Cases))]
    public async Task EmergencyLock_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.EmergencyLock, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        c.M<IOpsAccessService>().Setup(a => a.HasAsync(It.IsAny<UserRole>(), OpsCapability.ManageTickets, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("manageTickets"));
        var ticketState = d.InputString("ticket");
        var ticket = ticketState switch
        {
            "missing" => null,
            "ownTicket" => new SupportTicket { Id = TicketId, RequesterUserId = UserId, AssigneeUserId = UserId },
            "unassigned" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, Status = SupportTicketStatus.InProgress },
            "closed" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, AssigneeUserId = UserId, Status = SupportTicketStatus.Closed },
            "otherRequester" => new SupportTicket { Id = TicketId, RequesterUserId = EntityId, AssigneeUserId = UserId, Status = SupportTicketStatus.InProgress },
            _ => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, AssigneeUserId = UserId, Status = SupportTicketStatus.InProgress, ResolvedAt = Now },
        };
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(ticket);
        var target = d.InputString("target");
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(target switch
        {
            "customer" => new User { Id = OtherId, Email = "an.nguyen@gmail.com", DisplayName = "An" },
            "staff" => new User { Id = OtherId, Email = "s@finmate.vn", Role = UserRole.Staff },
            _ => null,
        });
        SupportTicketMessage? note = null;
        c.M<ISupportRepository>().Setup(r => r.AddMessage(It.IsAny<SupportTicketMessage>())).Callback<SupportTicketMessage>(m => note = m);
        var len = (int)d.Input.GetProperty("reasonLength").GetInt64();

        var act = () => c.Create<OpsUserService>().EmergencyLockAsync(UserId, OtherId, TicketId, len < 0 ? null : new string('r', len), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.IsLocked.Should().BeTrue();
            dto.MaskedEmail.Should().Be("an***@gmail.com");
            ticket!.Status.Should().Be(SupportTicketStatus.Escalated);
            ticket.ResolvedAt.Should().BeNull();
            note!.Kind.Should().Be(SupportMessageKind.InternalNote);
            c.M<ISetUserLockCommandHandler>().Verify(h => h.HandleAsync(It.Is<SetUserLockCommand>(x => x.TargetUserId == OtherId && x.IsLocked), It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsUserEmergencyLocked, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISetUserLockCommandHandler>().Verify(h => h.HandleAsync(It.IsAny<SetUserLockCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            note.Should().BeNull();
        }
    }
}
