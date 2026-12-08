using FinMate.Application.Common.Interfaces;
using FinMate.Application.Reports.Queries;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Reports;

public class MonthlySummaryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function452", typeof(MonthlySummaryReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();
    private static string Opt(double? v) => v?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null";

    [Theory, MemberData(nameof(Cases))]
    public async Task Summary_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var nov = new DateOnly(2026, 11, 1);
        var oct = new DateOnly(2026, 10, 1);
        var byAccount = d.InputBool("byAccount");
        Guid? account = byAccount ? EntityId : null;
        // Tháng này: ngày 1 có summary, ngày 2 chỉ có live. Ngày 1 live (bị bỏ khi có summary) mang số lạ để bắt việc cộng trùng.
        c.M<IReportRepository>().Setup(r => r.GetDailySummariesAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, DateOnly from, DateOnly _, CancellationToken _) => from == nov
                ? [new DailySummary { SummaryDate = nov, TotalSpentCents = L(d, "summarySpent"), TotalIncomeCents = L(d, "income"), TransactionCount = 2, TotalRefundedCents = L(d, "refunded") }]
                : []);
        c.M<IReportRepository>().Setup(r => r.GetDailySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>(), account, true))
            .ReturnsAsync((Guid _, DateOnly from, DateOnly _, CancellationToken _, Guid? _, bool _) => from == nov
                ? [new DailySpendPoint(nov, 999_999, 0, 9), new DailySpendPoint(nov.AddDays(1), L(d, "liveSpent"), 0, 1)]
                : from == oct ? [new DailySpendPoint(oct, L(d, "prevSpent"), L(d, "prevIncome"), 3)] : []);
        c.M<IReportRepository>().Setup(r => r.GetCrossPeriodRefundsAsync(UserId, nov, nov.AddMonths(1).AddDays(-1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(L(d, "crossPeriod"));

        var r = await c.Create<GetMonthlySummaryQueryHandler>().HandleAsync(new GetMonthlySummaryQuery(UserId, 2026, 11, account));

        r.TotalSpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
        r.TotalIncomeCents.Should().Be(d.Expected.GetProperty("income").GetInt64());
        r.NetCents.Should().Be(r.TotalIncomeCents - r.TotalSpentCents);
        r.PrevMonthSpentCents.Should().Be(L(d, "prevSpent"));
        Opt(r.ChangePercent).Should().Be(d.ExpectedString("changePercent"));
        Opt(r.IncomeChangePercent).Should().Be(d.ExpectedString("incomeChangePercent"));
        Opt(r.SavingRatePercent).Should().Be(d.ExpectedString("savingRate"));
        (r.CrossPeriodRefundCents?.ToString() ?? "null").Should().Be(d.ExpectedString("crossPeriod"));
    }
}
