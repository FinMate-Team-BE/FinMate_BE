using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.MarketData;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class FuelParserReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ReleaseCases => UnitReportCaseData.Ids("Function269", typeof(FuelParserReportTests).FullName!);

    public static IEnumerable<object[]> TableCases => UnitReportCaseData.Ids("Function270", typeof(FuelParserReportTests).FullName!);

    [Theory]
    [MemberData(nameof(ReleaseCases))]
    public void ReleaseParse_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        var readings = FuelReleaseParser.Parse(d.InputString("text"), new MarketDataSettings());

        Check(readings, d);
        readings.Where(r => r.Region2PriceCents != null).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(TableCases))]
    public void TableParse_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        var readings = FuelTableParser.Parse(d.InputString("text"));

        Check(readings, d);
        if (readings.Count > 0)
        {
            readings[0].Region2PriceCents.Should().Be(d.Expected.GetProperty("region2PriceCents").GetInt64());
        }
    }

    private static void Check(IReadOnlyList<FuelReading> readings, UnitReportCaseData d)
    {
        readings.Count.Should().Be((int)d.Expected.GetProperty("count").GetInt64());
        if (readings.Count > 0)
        {
            readings[0].FuelKey.Should().Be(d.ExpectedString("fuelKey"));
            readings[0].Region1PriceCents.Should().Be(d.Expected.GetProperty("region1PriceCents").GetInt64());
        }
    }
}
