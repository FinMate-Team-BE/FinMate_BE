using FinMate.Application.Forecasting;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class NetFlowBandReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function237", typeof(NetFlowBandReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void From_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        int days = (int)d.Input.GetProperty("historyDays").GetInt64();
        bool alternating = d.InputBool("alternatingAmounts");
        List<ForecastTransaction> history = [.. Enumerable.Range(1, days).Select(i => Debit(Today.AddDays(-i), alternating && i % 2 == 0 ? 300_000 : 100_000, "Quán ăn"))];

        NetFlowBand? band = NetFlowBand.From(history, [], Today, Rules);

        string outcome = d.ExpectedString("outcome");
        if (outcome == "Null")
        {
            band.Should().BeNull();
            return;
        }

        band.Should().NotBeNull();
        band!.HistoryDays.Should().Be(days);
        (band.DailyVariance > 0).Should().Be(d.Expected.GetProperty("positiveVariance").GetBoolean());
        (band.HalfWidth(7) > 0).Should().Be(d.Expected.GetProperty("positiveVariance").GetBoolean());
    }
}
