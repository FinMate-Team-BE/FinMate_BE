using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Domain.Entities;

public class BudgetPeriodAddSpendReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function460", typeof(BudgetPeriodAddSpendReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public void AddSpend_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var net = d.Input.GetProperty("net");
        var period = new BudgetPeriod
        {
            SpentCents = d.Input.GetProperty("spent").GetInt64(),
            NetSpentCents = net.ValueKind == System.Text.Json.JsonValueKind.Number ? net.GetInt64() : null,
        };

        period.AddSpend(d.Input.GetProperty("delta").GetInt64());

        period.SpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
        (period.NetSpentCents?.ToString() ?? "null").Should().Be(d.ExpectedString("net"));
    }
}
