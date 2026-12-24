using FinMate.Application.Common.Exceptions;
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

public class GroupMemberUpdateReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function324", typeof(GroupMemberUpdateReportTests).FullName!);

    private static GroupRole? Role(string s) => s == "keep" ? null : Enum.Parse<GroupRole>(s);

    private static IReadOnlyList<GroupPermission>? Perms(string s)
        => s == "keep" ? null : s == "none" ? [] : s.Split('+').Select(Enum.Parse<GroupPermission>).ToList();

    [Theory, MemberData(nameof(Cases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, TransactionVisibility = GroupTransactionVisibility.Full };
        var owner = new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Owner };
        var ownerSetup = c.M<IGroupAccessService>().Setup(r => r.RequireOwnerAsync(EntityId, UserId, It.IsAny<CancellationToken>()));
        if (d.InputBool("callerIsOwner")) ownerSetup.ReturnsAsync(new GroupAccess(group, owner, GroupPermissions.All));
        else ownerSetup.ThrowsAsync(new ForbiddenException("no"));

        var target = new GroupMember
        {
            GroupId = EntityId, UserId = OtherId, Role = Enum.Parse<GroupRole>(d.InputString("targetRole")),
            PermissionsGranted = d.InputBool("targetHadOverrides") ? GroupPermission.ManageFunds : GroupPermission.None,
        };
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberFreshAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("stillOwner") ? owner : new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Manager });
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberFreshAsync(EntityId, OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("targetActive") ? target : null);
        c.M<IGroupRepository>().Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GroupMemberView(owner, "Chủ", true), new GroupMemberView(target, "Lan", true)]);

        var targetId = d.InputString("target") == "self" ? UserId : OtherId;
        var cmd = new UpdateGroupMemberCommand(UserId, EntityId, targetId, Role(d.InputString("newRole")), Perms(d.InputString("grant")), Perms(d.InputString("revoke")));
        var act = () => c.Create<GroupMemberService>().UpdateAsync(cmd);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        var dto = await act();
        dto.Role.ToString().Should().Be(d.ExpectedString("role"));
        string.Join('+', dto.GrantedPermissions!).Should().Be(d.ExpectedString("granted"));
        string.Join('+', dto.RevokedPermissions!).Should().Be(d.ExpectedString("revoked"));
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
