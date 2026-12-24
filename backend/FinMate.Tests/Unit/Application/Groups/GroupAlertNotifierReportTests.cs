using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupAlertNotifierReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function312", typeof(GroupAlertNotifierReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    [Theory, MemberData(nameof(Cases))]
    public async Task EvaluateAndMark_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.Document = new SystemConfigDocument { Limits = new LimitSettings { AlertT1Percent = (int)L(d, "t1"), AlertT2Percent = (int)L(d, "t2") } };
        c.M<IGroupRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("groupExists") ? new Group { Id = EntityId, Name = "Nhà" } : null);
        var budget = new Budget { Id = Guid.NewGuid(), GroupId = EntityId };
        var period = new BudgetPeriod { LimitCents = L(d, "limitCents"), SpentCents = L(d, "spentCents"), PeriodStart = Now };
        var sent = d.InputString("alreadySent");
        if (sent == "T1") period.AlertT1SentAt = Now.AddDays(-1);
        if (sent == "T2") period.AlertT2SentAt = Now.AddDays(-1);

        var result = await c.Create<GroupAlertNotifier>().EvaluateAndMarkAsync(budget, period, Now);

        var level = d.ExpectedString("level");
        if (level == "null") { result.Should().BeNull(); return; }
        result!.Alert.Level.ToString().Should().Be(level);
        result.Alert.Percent.Should().Be((int)d.Expected.GetProperty("percent").GetInt64());
        result.Alert.Body.Should().Contain("của nhóm Nhà");
        var flag = level switch { "T1" => period.AlertT1SentAt, "T2" => period.AlertT2SentAt, _ => period.AlertOverSentAt };
        flag.Should().Be(Now);
    }
}
