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

public class OpsAccessReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> InternalCases => UnitReportCaseData.Ids("Function407", typeof(OpsAccessReportTests).FullName!);
    public static IEnumerable<object[]> RequireCases => UnitReportCaseData.Ids("Function408", typeof(OpsAccessReportTests).FullName!);

    internal static User? Actor(string state, string role) => state switch
    {
        "missing" => null,
        "locked" => new User { Id = UserId, Role = Enum.Parse<UserRole>(role), IsLocked = true },
        "deleted" => new User { Id = UserId, Role = Enum.Parse<UserRole>(role), DeletedAt = Now },
        _ => new User { Id = UserId, Role = Enum.Parse<UserRole>(role) },
    };

    private static OpsAccessService Build(UnitReportCaseData d, OpsCapability granted)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(Actor(d.InputString("state"), d.InputString("role")));
        var perms = new Mock<IRolePermissionService>();
        perms.Setup(p => p.ForAsync(It.IsAny<UserRole>(), It.IsAny<CancellationToken>())).ReturnsAsync(granted);
        return new OpsAccessService(users.Object, perms.Object);
    }

    [Theory, MemberData(nameof(InternalCases))]
    public async Task RequireInternal_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var act = () => Build(d, OpsCapability.None).RequireInternalAsync(UserId);
        if (d.ExpectedString("outcome") == "Success")
        {
            (await act()).Role.ToString().Should().Be(d.ExpectedString("role"));
        }
        else
        {
            await AssertErrorAsync(act, d);
        }
    }

    [Theory, MemberData(nameof(RequireCases))]
    public async Task Require_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var granted = d.InputString("granted").Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Aggregate(OpsCapability.None, (a, x) => a | Enum.Parse<OpsCapability>(x));
        var act = () => Build(d, granted).RequireAsync(UserId, Enum.Parse<OpsCapability>(d.InputString("capability")));
        if (d.ExpectedString("outcome") == "Success")
        {
            (await act()).Role.ToString().Should().Be(d.ExpectedString("role"));
        }
        else
        {
            await AssertErrorAsync(act, d);
        }
    }
}
