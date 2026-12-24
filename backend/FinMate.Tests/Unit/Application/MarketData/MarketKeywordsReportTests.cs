using FinMate.Application.MarketData;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class MarketKeywordsReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function286", typeof(MarketKeywordsReportTests).FullName!);

    private static string[] List(string value) => value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [Theory]
    [MemberData(nameof(Cases))]
    public void MatchesTransaction_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        var matched = MarketKeywords.MatchesTransaction(d.InputString("text"), List(d.InputString("keywords")), List(d.InputString("excludes")));

        matched.Should().Be(d.Expected.GetProperty("matches").GetBoolean());
    }
}
