using FinMate.Application.Common.Interfaces;
using FinMate.Application.Reports.Queries;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Reports;

/// <summary>Báo cáo theo khoảng ngày (tab Ngày/Tuần/Năm) phải cộng cùng cách với báo cáo tháng.</summary>
public class GetPeriodSummaryQueryHandlerTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<IReportRepository> _reports = new();

    private void Points(DateOnly date, params DailySpendPoint[] points)
        => _reports.Setup(r => r.GetDailySpendAsync(_userId, date, date, It.IsAny<CancellationToken>(), null, It.IsAny<bool>()))
            .ReturnsAsync([.. points]);

    // Một ngày chỉ có hoàn tiền cho món mua hôm khác: chi của ngày âm, chi của KỲ phải là 0 (như báo cáo tháng).
    [Fact]
    public async Task ADayWithOnlyARefund_ShowsZeroSpending_NotNegative()
    {
        Points(Day, new DailySpendPoint(Day, -50_000, 200_000, 1, 50_000));
        Points(Day.AddDays(-1), new DailySpendPoint(Day.AddDays(-1), -10_000, 0, 1, 10_000));

        var result = await new GetPeriodSummaryQueryHandler(_reports.Object).HandleAsync(new GetPeriodSummaryQuery(_userId, Day, Day));

        (result.TotalSpentCents, result.PrevTotalSpentCents, result.NetCents).Should().Be((0L, 0L, 200_000L));
        result.SpentChangePercent.Should().BeNull();
    }

    // Ngày chỉ có cho vay phải được hỏi (includeCashFlowOnlyDays) để dòng tiền đủ; kỳ có cùng cashFlow và tỷ lệ tiết kiệm như báo cáo tháng.
    [Fact]
    public async Task ReturnsCashFlowAndSavingRate_IncludingCashFlowOnlyDays()
    {
        Points(Day,
            new DailySpendPoint(Day, 300_000, 1_000_000, 2) { CashNetCents = 200_000, LoanOutflowCents = 500_000 });
        Points(Day.AddDays(-1));

        var result = await new GetPeriodSummaryQueryHandler(_reports.Object).HandleAsync(new GetPeriodSummaryQuery(_userId, Day, Day));

        result.SavingRatePercent.Should().Be(70.0);
        (result.CashFlow!.NetCents, result.CashFlow.TotalInflowCents, result.CashFlow.TotalOutflowCents)
            .Should().Be((200_000L, 1_000_000L, 800_000L));
        _reports.Verify(r => r.GetDailySpendAsync(_userId, Day, Day, It.IsAny<CancellationToken>(), null, true));
    }

    [Fact]
    public async Task RefundsStillReduceSpendingInsideTheSamePeriod()
    {
        Points(Day, new DailySpendPoint(Day, 300_000, 0, 2, 50_000));
        Points(Day.AddDays(-1));

        var result = await new GetPeriodSummaryQueryHandler(_reports.Object).HandleAsync(new GetPeriodSummaryQuery(_userId, Day, Day));

        result.TotalSpentCents.Should().Be(300_000);
    }
}
