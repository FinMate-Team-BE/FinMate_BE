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

public class GroupMemberServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> RemoveCases => UnitReportCaseData.Ids("Function105", typeof(GroupMemberServiceReportTests).FullName!);
    public static IEnumerable<object[]> LeaveCases => UnitReportCaseData.Ids("Function106", typeof(GroupMemberServiceReportTests).FullName!);
    public static IEnumerable<object[]> TransferCases => UnitReportCaseData.Ids("Function107", typeof(GroupMemberServiceReportTests).FullName!);

    private static (ReportServiceMocks C, GroupMember Actor, GroupMember Target) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var actor = new GroupMember { GroupId = EntityId, UserId = UserId, Role = Enum.Parse<GroupRole>(d.InputString("actorRole")) };
        var target = new GroupMember { GroupId = EntityId, UserId = OtherId, Role = Enum.Parse<GroupRole>(d.InputString("targetRole")) };
        var access = new GroupAccess(new Group { Id = EntityId }, actor, GroupPermissions.All);
        c.M<IGroupAccessService>().Setup(r => r.RequireMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupAccessService>().Setup(r => r.RequireOwnerAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, It.IsAny<GroupPermission>(), It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberFreshAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("actorStillMember") ? actor : null);
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberFreshAsync(EntityId, OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("targetExists") ? target : null);
        c.M<IGroupFinanceRepository>().Setup(r => r.ListRulesAsync(EntityId, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return (c, actor, target);
    }

    [Theory, MemberData(nameof(RemoveCases))]
    public async Task Remove_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, _, target) = Arrange(d);
        var act = () => c.Create<GroupMemberService>().RemoveAsync(EntityId, UserId, d.InputBool("targetIsSelf") ? UserId : OtherId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); target.LeftAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(LeaveCases))]
    public async Task Leave_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, actor, _) = Arrange(d);
        var act = () => c.Create<GroupMemberService>().LeaveAsync(EntityId, UserId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); actor.LeftAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(TransferCases))]
    public async Task Transfer_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, actor, target) = Arrange(d);
        var act = () => c.Create<GroupMemberService>().TransferOwnershipAsync(EntityId, UserId, d.InputBool("targetIsSelf") ? UserId : OtherId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act();
        c.M<IGroupRepository>().Verify(r => r.TransferOwnershipAsync(actor, target, It.IsAny<CancellationToken>()), Times.Once);
    }
}
