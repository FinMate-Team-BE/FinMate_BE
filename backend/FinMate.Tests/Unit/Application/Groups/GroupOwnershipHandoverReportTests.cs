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

public class GroupOwnershipHandoverReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function325", typeof(GroupOwnershipHandoverReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandOver_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var groups = c.M<IGroupRepository>();
        var groupCount = d.Input.GetProperty("ownedGroups").GetInt32();
        var groupIds = Enumerable.Range(0, groupCount).Select(i => Guid.Parse($"3333333{i}-3333-3333-3333-333333333333")).ToList();
        groups.Setup(r => r.ListOwnedGroupIdsAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(groupIds);

        var owner = new GroupMember { UserId = UserId, Role = d.InputBool("stillOwner") ? GroupRole.Owner : GroupRole.Member, JoinedAt = Now.AddYears(-1) };
        var candidates = new Dictionary<string, (GroupMember Member, bool Active)>();
        var manager = d.InputString("manager");
        if (manager != "absent") candidates["Manager"] = (new GroupMember { UserId = Guid.NewGuid(), Role = GroupRole.Manager, JoinedAt = Now.AddDays(-1) }, manager == "active");
        if (d.InputBool("memberEarly")) candidates["MemberEarly"] = (new GroupMember { UserId = Guid.NewGuid(), Role = GroupRole.Member, JoinedAt = Now.AddDays(-10) }, true);
        if (d.InputBool("memberLate")) candidates["MemberLate"] = (new GroupMember { UserId = Guid.NewGuid(), Role = GroupRole.Member, JoinedAt = Now.AddDays(-5) }, true);
        var views = candidates.Values.Select(x => new GroupMemberView(x.Member, "Tên", x.Active)).Prepend(new GroupMemberView(owner, "Chủ", true)).ToList();

        foreach (var id in groupIds)
        {
            groups.Setup(r => r.ListActiveMembersAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(views);
            groups.Setup(r => r.GetActiveMemberFreshAsync(id, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(owner);
            foreach (var (m, _) in candidates.Values)
                groups.Setup(r => r.GetActiveMemberFreshAsync(id, m.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("heirStillActive") ? m : null);
        }

        await c.Create<GroupOwnershipHandover>().HandOverAsync(UserId);

        var expected = d.ExpectedString("successor");
        var transfers = d.Expected.GetProperty("transfers").GetInt32();
        if (expected == "none")
            groups.Verify(r => r.TransferOwnershipAsync(It.IsAny<GroupMember>(), It.IsAny<GroupMember>(), It.IsAny<CancellationToken>()), Times.Never);
        else
            groups.Verify(r => r.TransferOwnershipAsync(owner, candidates[expected].Member, It.IsAny<CancellationToken>()), Times.Exactly(transfers));
        c.M<IAuditLogService>().Verify(r => r.LogAsync(AuditEvents.GroupOwnershipTransferred, UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Exactly(transfers));
    }
}
