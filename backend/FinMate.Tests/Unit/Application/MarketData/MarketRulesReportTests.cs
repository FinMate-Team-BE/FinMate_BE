using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.MarketData;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class MarketRulesReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ChangeCases => UnitReportCaseData.Ids("Function271", typeof(MarketRulesReportTests).FullName!);

    public static IEnumerable<object[]> TargetCases => UnitReportCaseData.Ids("Function272", typeof(MarketRulesReportTests).FullName!);

    public static IEnumerable<object[]> GoldValidCases => UnitReportCaseData.Ids("Function277", typeof(MarketRulesReportTests).FullName!);

    private long L(UnitReportCaseData d, string key) => d.Input.GetProperty(key).GetInt64();

    [Theory]
    [MemberData(nameof(ChangeCases))]
    public void ChangeBps_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        GoalMarketRules.ChangeBps(L(d, "baseline"), L(d, "latest")).Should().Be((int)d.Expected.GetProperty("bps").GetInt64());
    }

    [Theory]
    [MemberData(nameof(TargetCases))]
    public void AdjustedTarget_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        GoalMarketRules.AdjustedTarget(L(d, "targetCents"), L(d, "baseline"), L(d, "latest")).Should().Be(d.Expected.GetProperty("adjustedCents").GetInt64());
    }

    [Theory]
    [MemberData(nameof(GoldValidCases))]
    public void GoldIsValid_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        GoldTableParser.IsValid(new GoldReading("sjc_bar", L(d, "buyCents"), L(d, "sellCents")), new GoldSettings()).Should().Be(d.Expected.GetProperty("valid").GetBoolean());
    }
}
