using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Domain.Entities;

public class UserAssignRoleReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function461", typeof(UserAssignRoleReportTests).FullName!);

    private static readonly Guid Granter = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory, MemberData(nameof(Cases))]
    public void AssignRole_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var user = new User();
        UserRoleAssignment? old = null;
        if (d.InputString("existing") != "none")
        {
            old = new UserRoleAssignment { RoleId = Enum.Parse<UserRole>(d.InputString("existing")), AssignedAt = DateTimeOffset.UnixEpoch, AssignedByUserId = Guid.NewGuid() };
            user.RoleAssignment = old;
        }
        var by = d.InputString("assignedBy") == "admin" ? Granter : (Guid?)null;
        var before = DateTimeOffset.UtcNow;

        user.AssignRole(Enum.Parse<UserRole>(d.InputString("role")), by);

        user.Role.ToString().Should().Be(d.ExpectedString("role"));
        user.RoleAssignment!.AssignedByUserId.Should().Be(by);
        user.RoleAssignment.AssignedAt.Should().BeOnOrAfter(before);
        if (old is not null) user.RoleAssignment.Should().BeSameAs(old);
    }
}
