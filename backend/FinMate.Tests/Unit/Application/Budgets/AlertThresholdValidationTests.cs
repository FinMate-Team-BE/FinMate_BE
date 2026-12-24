using FinMate.Application.Budgets;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class AlertThresholdValidationTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function41", typeof(AlertThresholdValidationTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public void IsValid_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        AlertThresholds value = new(data.Input.GetProperty("t1Pct").GetInt32(), data.Input.GetProperty("t2Pct").GetInt32());
        AlertThresholds.IsValid(value).Should().Be(data.Expected.GetProperty("return").GetBoolean());
    }
}
