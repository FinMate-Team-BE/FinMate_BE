using FinMate.Application.Common;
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

public class GroupSupportTransferReportTests(ITestOutputHelper output)
{
    private static readonly Guid StaffId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function331", typeof(GroupSupportTransferReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Transfer_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var groups = c.M<IGroupRepository>();
        groups.Setup(x => x.RunWithGroupLockedAsync<It.IsAnyType>(It.IsAny<Guid>(), It.IsAny<Func<Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[1]!).DynamicInvoke()!));
        var owner = new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Owner };
        var heir = new GroupMember { GroupId = EntityId, UserId = OtherId, Role = GroupRole.Viewer, PermissionsGranted = GroupPermission.ManageFunds };
        var views = new List<GroupMemberView> { new(heir, "Lan", true) };
        var ownerState = d.InputString("currentOwner");
        if (ownerState != "none") views.Insert(0, new GroupMemberView(owner, "Chủ", true));
        for (var i = 0; i < d.Input.GetProperty("otherMembers").GetInt32(); i++)
            views.Add(new GroupMemberView(new GroupMember { UserId = Guid.NewGuid(), Role = GroupRole.Member }, "Khác", true));
        groups.Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(views);
        groups.Setup(r => r.GetActiveMemberFreshAsync(EntityId, OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("newOwnerActive") ? heir : null);
        groups.Setup(r => r.GetActiveMemberFreshAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(ownerState == "active" ? owner : null);

        var act = () => c.Create<GroupSupportTransfer>().TransferAsync(StaffId, EntityId, OtherId, "10.0.0.1");
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IPushNotificationService>().VerifyNoOtherCalls();
            return;
        }
        await act();
        var path = d.ExpectedString("path");
        groups.Verify(r => r.TransferOwnershipAsync(owner, heir, It.IsAny<CancellationToken>()), path == "swap" ? Times.Once() : Times.Never());
        if (path == "promote")
        {
            heir.Role.Should().Be(GroupRole.Owner);
            heir.PermissionsGranted.Should().Be(GroupPermission.None);
            groups.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        c.M<IAuditLogService>().Verify(r => r.LogAsync(AuditEvents.OpsGroupOwnerTransferred, StaffId, "10.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        c.M<IPushNotificationService>().Verify(r => r.NotifyAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()),
            Times.Exactly(d.Expected.GetProperty("pushes").GetInt32()));
    }
}
