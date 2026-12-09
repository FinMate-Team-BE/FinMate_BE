using FinMate.Application.Common.Interfaces;
using FinMate.Application.Reports.Queries;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Reports;

public class PeriodSummaryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function453", typeof(PeriodSummaryReportTests).FullName!);

    private static string Opt(double? v) => v?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null";

    [Theory, MemberData(nameof(Cases))]
    public async Task PeriodSummary_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var from = DateOnly.Parse(d.InputString("from"));
        var to = DateOnly.Parse(d.InputString("to"));
        long L(string k) => d.Input.GetProperty(k).GetInt64();
        c.M<IReportRepository>().Setup(r => r.GetDailySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>(), null, It.IsAny<bool>()))
            .ReturnsAsync((Guid _, DateOnly f, DateOnly _, CancellationToken _, Guid? _, bool _) => f == from
                ? [new DailySpendPoint(from, L("spent"), L("income"), 4)]
                : [new DailySpendPoint(f, L("prevSpent"), L("prevIncome"), 2)]);

        var act = () => c.Create<GetPeriodSummaryQueryHandler>().HandleAsync(new GetPeriodSummaryQuery(UserId, from, to));

        if (d.ExpectedString("outcome") == "Success")
        {
            var r = await act();
            r.PrevFrom.ToString("yyyy-MM-dd").Should().Be(d.ExpectedString("prevFrom"));
            r.PrevTo.ToString("yyyy-MM-dd").Should().Be(d.ExpectedString("prevTo"));
            r.TotalSpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
            r.NetCents.Should().Be(r.TotalIncomeCents - r.TotalSpentCents);
            r.TransactionCount.Should().Be(4);
            Opt(r.SpentChangePercent).Should().Be(d.ExpectedString("spentChange"));
            Opt(r.IncomeChangePercent).Should().Be(d.ExpectedString("incomeChange"));
            Opt(r.SavingRatePercent).Should().Be(d.ExpectedString("savingRate"));
            c.M<IReportRepository>().Verify(x => x.GetDailySpendAsync(UserId, from, to, It.IsAny<CancellationToken>(), null, true), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IReportRepository>().Verify(x => x.GetDailySpendAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>(), It.IsAny<Guid?>(), It.IsAny<bool>()), Times.Never);
        }
    }
}
