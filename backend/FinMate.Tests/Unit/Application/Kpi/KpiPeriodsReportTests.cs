using FinMate.Application.Common.Exceptions;
using FinMate.Application.Kpi;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Kpi;

public class KpiPeriodsReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function448", typeof(KpiPeriodsReportTests).FullName!);

    private static readonly DateOnly Today = new(2026, 12, 7);

    private static DateOnly? Date(UnitReportCaseData d, string key) => d.InputString(key) is "null" ? null : DateOnly.Parse(d.InputString(key));

    [Theory, MemberData(nameof(Cases))]
    public void Validate_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var g = d.InputString("granularity") is "null" ? null : d.InputString("granularity");
        var act = () => KpiPeriods.Validate(Date(d, "from"), Date(d, "to"), g, Today);

        if (d.ExpectedString("outcome") == "Success")
        {
            var (from, to, grain) = act();
            from.Should().Be(Date(d, "from")!.Value);
            to.Should().Be(Date(d, "to")!.Value);
            grain.ToString().Should().Be(d.ExpectedString("granularity"));
        }
        else
        {
            act.Should().Throw<BusinessRuleException>().Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
        }
    }
}
