using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Ops;

public class OpsApprovalReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ProposeCases => UnitReportCaseData.Ids("Function409", typeof(OpsApprovalReportTests).FullName!);
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function410", typeof(OpsApprovalReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function411", typeof(OpsApprovalReportTests).FullName!);

    private static readonly Guid NewOwner = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid ProposerId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static ReportServiceMocks Mocks(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Groups = d.InputBool("groups") } } };
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, It.IsAny<OpsCapability>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.OpsManager } : throw new ForbiddenException("no"));
        c.M<IOpsAccessService>().Setup(a => a.HasAsync(It.IsAny<UserRole>(), OpsCapability.ManageTickets, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("manageTickets"));
        var state = d.InputString("targetState");
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state switch
            {
                "locked" => new User { Id = OtherId, IsLocked = true },
                "unlocked" => new User { Id = OtherId },
                "lockedStaff" => new User { Id = OtherId, IsLocked = true, Role = UserRole.Staff },
                _ => null,
            });
        c.M<IDataDeletionRequestRepository>().Setup(r => r.GetPendingForUserAsync(OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state == "pendingDeletion" ? new DataDeletionRequest { Id = Guid.NewGuid(), UserId = OtherId } : null);
        c.M<IGroupRepository>().Setup(r => r.GetByIdAsync(OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state is "member" or "owner" ? new Group { Id = OtherId } : null);
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberAsync(OtherId, NewOwner, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state switch
            {
                "member" => new GroupMember { GroupId = OtherId, UserId = NewOwner, Role = GroupRole.Member },
                "owner" => new GroupMember { GroupId = OtherId, UserId = NewOwner, Role = GroupRole.Owner },
                _ => null,
            });
        return c;
    }

    private static Guid Target(UnitReportCaseData d) => d.InputString("target") == "self" ? UserId : OtherId;

    [Theory, MemberData(nameof(ProposeCases))]
    public async Task Propose_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var ticket = d.InputString("ticket");
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(TicketId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ticket switch
            {
                "assigned" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, AssigneeUserId = UserId },
                "unassigned" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId },
                "otherCustomer" => new SupportTicket { Id = TicketId, RequesterUserId = NewOwner, AssigneeUserId = UserId },
                _ => null,
            });
        var stale = d.InputBool("staleExpired") ? new OpsApprovalRequest { Id = Guid.NewGuid(), ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) } : null;
        c.M<IOpsRepository>().Setup(r => r.GetPendingApprovalAsync(It.IsAny<OpsApprovalType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(stale);
        OpsApprovalRequest? added = null;
        c.M<IOpsRepository>().Setup(r => r.AddApprovalAsync(It.IsAny<OpsApprovalRequest>(), It.IsAny<CancellationToken>()))
            .Callback<OpsApprovalRequest, CancellationToken>((a, _) => added = a);
        var type = Enum.Parse<OpsApprovalType>(d.InputString("type"));
        var command = new ProposeApprovalCommand(type, Target(d), type == OpsApprovalType.TransferGroupOwner ? NewOwner : null,
            ticket == "none" ? null : TicketId, new string('r', (int)d.Input.GetProperty("reasonLength").GetInt64()));

        var act = () => c.Create<OpsApprovalService>().ProposeAsync(UserId, command, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Status.Should().Be("Pending");
            added.Should().NotBeNull();
            added!.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));
            c.M<IOpsRepository>().Verify(r => r.MarkApprovalFailedAsync(It.IsAny<Guid>(), OpsErrorCodes.ApprovalExpired, It.IsAny<CancellationToken>()),
                stale is null ? Times.Never() : Times.Once());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsApprovalProposed, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }

    private static OpsApprovalRequest Approval(UnitReportCaseData d) => new()
    {
        Id = EntityId,
        Type = Enum.Parse<OpsApprovalType>(d.InputString("type")),
        TargetId = Target(d),
        NewOwnerUserId = d.InputString("type") == "TransferGroupOwner" ? NewOwner : null,
        Reason = "Customer asked",
        RequestedByUserId = d.InputBool("ownProposal") ? UserId : ProposerId,
        Status = Enum.Parse<OpsApprovalStatus>(d.InputString("status")),
        ExpiresAt = d.InputBool("expired") ? DateTimeOffset.UtcNow.AddMinutes(-1) : DateTimeOffset.UtcNow.AddDays(3),
    };

    [Theory, MemberData(nameof(ApproveCases))]
    public async Task Approve_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var approval = Approval(d);
        c.M<IOpsRepository>().Setup(r => r.GetApprovalAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("missing") ? null : approval);
        switch (d.InputString("execute"))
        {
            case "business":
                c.M<ISetUserLockCommandHandler>().Setup(h => h.HandleAsync(It.IsAny<SetUserLockCommand>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new BusinessRuleException("ADMIN_LAST_ADMIN", "x"));
                break;
            case "crash":
                c.M<ISetUserLockCommandHandler>().Setup(h => h.HandleAsync(It.IsAny<SetUserLockCommand>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new InvalidOperationException("db down"));
                break;
        }

        var noteLength = (int)d.Input.GetProperty("noteLength").GetInt64();
        var act = () => c.Create<OpsApprovalService>().ApproveAsync(UserId, EntityId, noteLength == 0 ? null : new string('n', noteLength), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Status.Should().Be("Approved");
            dto.DecidedByUserId.Should().Be(UserId);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsApprovalApproved, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            var failure = d.Expected.TryGetProperty("failureCode", out var f) ? f.GetString() : null;
            if (failure is null)
            {
                c.M<IOpsRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            }
            else
            {
                c.M<IOpsRepository>().Verify(r => r.MarkApprovalFailedAsync(EntityId, failure, It.IsAny<CancellationToken>()), Times.Once);
                c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsApprovalFailed, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
            }
        }
    }

    [Theory, MemberData(nameof(RejectCases))]
    public async Task Reject_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Mocks(d);
        var approval = Approval(d);
        c.M<IOpsRepository>().Setup(r => r.GetApprovalAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("missing") ? null : approval);
        var note = d.InputString("note");
        var noteLength = (int)d.Input.GetProperty("noteLength").GetInt64();
        var text = noteLength > 0 ? new string('n', noteLength) : note == "null" ? null : note;

        var act = () => c.Create<OpsApprovalService>().RejectAsync(UserId, EntityId, text, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Status.Should().Be("Rejected");
            var expectedNote = d.ExpectedString("decisionNote");
            if (expectedNote == "null") { dto.DecisionNote.Should().BeNull(); }
            else if (expectedNote.StartsWith("length:")) { dto.DecisionNote!.Length.Should().Be(int.Parse(expectedNote[7..])); }
            else { dto.DecisionNote.Should().Be(expectedNote); }
            c.M<IOpsRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsApprovalRejected, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IOpsRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
