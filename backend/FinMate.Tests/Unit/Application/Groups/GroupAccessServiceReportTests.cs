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

public class GroupAccessServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> MemberCases => UnitReportCaseData.Ids("Function310", typeof(GroupAccessServiceReportTests).FullName!);
    public static IEnumerable<object[]> OwnerCases => UnitReportCaseData.Ids("Function311", typeof(GroupAccessServiceReportTests).FullName!);

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var groups = c.M<IGroupRepository>();
        groups.Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("groupExists") ? new Group { Id = EntityId, TransactionVisibility = GroupTransactionVisibility.Full } : null);
        var member = new GroupMember
        {
            GroupId = EntityId, UserId = UserId, Role = Enum.Parse<GroupRole>(d.InputString("role")),
            PermissionsGranted = d.InputBool("grantManageFunds") ? GroupPermission.ManageFunds : GroupPermission.None,
            PermissionsRevoked = d.InputBool("revokeViewOverview") ? GroupPermission.ViewOverview : GroupPermission.None,
        };
        groups.Setup(r => r.GetActiveMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("isMember") ? member : null);
        return c;
    }

    private async Task RunAsync(string caseId, Func<IGroupAccessService, Task<GroupAccess>> call)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        var act = () => call(c.Create<GroupAccessService>());
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var access = await act();
        access.Member.Role.ToString().Should().Be(d.ExpectedString("role"));
        access.Has(GroupPermission.ManageFunds).Should().Be(d.Expected.GetProperty("hasManageFunds").GetBoolean());
        access.Has(GroupPermission.ViewOverview).Should().Be(d.Expected.GetProperty("hasViewOverview").GetBoolean());
    }

    [Theory, MemberData(nameof(MemberCases))]
    public Task RequireMember_ReportCase(string caseId)
        => RunAsync(caseId, s => s.RequireMemberAsync(EntityId, UserId));

    [Theory, MemberData(nameof(OwnerCases))]
    public Task RequireOwner_ReportCase(string caseId)
        => RunAsync(caseId, s => s.RequireOwnerAsync(EntityId, UserId));
}
