using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupInvitationServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> AcceptCases => UnitReportCaseData.Ids("Function103", typeof(GroupInvitationServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeclineCases => UnitReportCaseData.Ids("Function104", typeof(GroupInvitationServiceReportTests).FullName!);

    private static (ReportServiceMocks C, GroupInvitation Invitation) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var invitation = new GroupInvitation { Id = EntityId, GroupId = EntityId, Email = "member@example.com", Role = GroupRole.Member,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(d.InputBool("expired") ? -1 : 1) };
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId,
            Email = d.InputBool("emailMatches") ? "member@example.com" : "other@example.com", EmailVerifiedAt = Now });
        c.M<IGroupRepository>().Setup(r => r.GetInvitationByTokenHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("invitationExists") ? invitation : null);
        c.M<IGroupRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new Group { Id = EntityId });
        return (c, invitation);
    }

    [Theory, MemberData(nameof(AcceptCases))]
    public async Task Accept_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, invitation) = Arrange(d);
        c.M<IGroupRepository>().Setup(r => r.GetMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("alreadyMember") ? new GroupMember { UserId = UserId } : null);
        var service = c.Create<GroupInvitationService>();
        var act = () => service.AcceptAsync(UserId, "unit-token");
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        (await act()).Should().Be(EntityId);
        invitation.AcceptedByUserId.Should().Be(UserId);
        invitation.AcceptedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.AddMember(It.Is<GroupMember>(m => m.UserId == UserId && m.Role == GroupRole.Member)), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeclineCases))]
    public async Task Decline_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, invitation) = Arrange(d);
        var act = () => c.Create<GroupInvitationService>().DeclineAsync(UserId, "unit-token");
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        (await act()).GroupId.Should().Be(EntityId);
        invitation.DeclinedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
