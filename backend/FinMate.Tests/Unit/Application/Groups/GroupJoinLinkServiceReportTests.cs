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

public class GroupJoinLinkServiceReportTests(ITestOutputHelper output)
{
    private const string OldCode = "old-code";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function322", typeof(GroupJoinLinkServiceReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Reset_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, JoinCode = d.InputString("currentCode") == "null" ? null : OldCode, JoinCodeEnabled = d.InputBool("enabled") };
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.InviteMembers, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) setup.ReturnsAsync(new GroupAccess(group, new GroupMember { UserId = UserId, Role = Enum.Parse<GroupRole>(d.InputString("role")) }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));

        var act = () => c.Create<GroupJoinLinkService>().ResetAsync(EntityId, UserId);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            group.JoinCode.Should().Be(d.InputString("currentCode") == "null" ? null : OldCode);
            return;
        }
        var dto = await act();
        dto.Code.Should().NotBe(OldCode).And.HaveLength(22);
        dto.JoinUrl.Should().Be($"https://finmate.app/join/{dto.Code}");
        dto.Role.Should().Be(GroupRole.Member);
        dto.Enabled.Should().BeTrue();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
