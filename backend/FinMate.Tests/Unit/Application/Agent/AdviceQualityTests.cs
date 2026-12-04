using System.Text.Json;
using FinMate.Application.Agent;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>Đợt 3 sau test máy 01/12 (chủ dự án chốt): kỳ xét khoản mua, "mức mua tối đa", tiền tự do của tháng, gợi ý hạn mức, bản ghép câu dự phòng.</summary>
public class AdviceQualityTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly DateOnly Payday = new(2026, 12, 4);
    private static readonly DateOnly Last = new(2027, 3, 1);

    // ---- Kỳ xét: ít nhất 30 ngày từ ngày mua ----

    [Fact]
    public void ThePurchaseWindow_LooksAtLeastThirtyDays_EvenWhenPaydayIsInThreeDays()
        => PurchaseVerdict.ResolvePeriod(Today, Today, [Payday], null, 14, Last, minDays: 30)
            .Should().Be(new PurchasePeriodDto(Today, Today.AddDays(30), PurchasePeriodBases.DefaultHorizon));

    [Fact]
    public void ALaterPayday_StillEndsTheWindowTheDayBeforeIt()
        => PurchaseVerdict.ResolvePeriod(Today, Today, [Today.AddDays(45)], null, 14, Last, minDays: 30)
            .Should().Be(new PurchasePeriodDto(Today, Today.AddDays(44), PurchasePeriodBases.NextIncome));

    // ---- Mức tối đa và tiền tự do của tháng ----

    private static PurchaseVerdictInput Input(long amount, long buffer = 0, long? monthFree = null)
    {
        var days = Enumerable.Range(0, 31)
            .Select(i => new PurchaseDay(Today.AddDays(i), 30_000_000, 30_000_000 - amount, 30_000_000 - amount)).ToList();
        return new PurchaseVerdictInput(
            Today, Today, amount, buffer, new PurchasePeriodDto(Today, Today.AddDays(30), PurchasePeriodBases.DefaultHorizon), days, [Payday], 14,
            new PurchaseQuality(HasAccount: true, LowConfidence: false, IncomeScheduleKnown: true, HorizonChosenByUser: false, BalanceAgeDays: 0, StaleBalanceDays: 7),
            new PurchaseBudgetImpactDto(PurchaseImpactStatuses.Ok, null, null, null, null),
            new PurchasePlanImpactDto(PurchaseImpactStatuses.Ok, null, null),
            MonthFreeRemainingCents: monthFree);
    }

    [Fact]
    public void TheMaximumPrice_IsTheLowestBalanceInThePeriodMinusTheBuffer_EvenWithoutABuffer()
    {
        // Chủ dự án chốt 2026-12-04: không đặt vùng đệm thì vẫn trả mức tối đa như trước (điểm thấp nhất trong kỳ − 0).
        PurchaseVerdict.Evaluate(Input(1_000_000)).MaxAffordableCents.Should().Be(30_000_000);
        PurchaseVerdict.Evaluate(Input(1_000_000, buffer: 2_000_000)).MaxAffordableCents.Should().Be(28_000_000);
    }

    [Fact]
    public void APriceAboveTheMoneyFreeThisMonth_IsAtBestConsider_AndSaysWhy()
    {
        var input = Input(15_000_000, monthFree: 10_000_000);

        var result = PurchaseVerdict.Evaluate(input);

        result.Verdict.Should().Be(PurchaseVerdicts.Consider);
        result.EarliestSafeDate.Should().BeNull("số dư vẫn đủ: hoãn sang ngày mai không làm giá món nằm trong tiền tự do của tháng");
        result.Warnings.Should().Contain(w => w.Code == PurchaseWarningCodes.OverMonthFree);
        PurchaseVerdict.Summary(input, result, "điện thoại").Should().Contain("tiền tự do").And.NotContain("Phù hợp").And.NotContain("vùng đệm");
    }

    [Fact]
    public void APriceWithinTheMoneyFreeThisMonth_StillFits()
        => PurchaseVerdict.Evaluate(Input(3_000_000, monthFree: 10_000_000)).Verdict.Should().Be(PurchaseVerdicts.FitsPlan);

    // ---- Gợi ý hạn mức: trung bình chỉ trên các tháng đã trọn ----

    [Fact]
    public async Task TheSuggestedLimit_AveragesFullMonthsOnly()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));
        var source = new Mock<IFinancialDataSource>();
        source.Setup(s => s.GetCategorySpendAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, DateOnly _, DateOnly to, CancellationToken _) =>
                [new CategorySpendVnd("housing", "Nhà ở", to.Month == 12 ? 10_200_000 : 10_000_000)]);

        var result = await new SpendingSummaryTool(source.Object).RunAsync(new ToolContext(Guid.NewGuid(), now), JsonSerializer.SerializeToElement(new { months = 3 }));

        result.Evidence.Single(e => e.Id == "spend_total").ValueVnd.Should().Be(10_200_000, "tổng chi vẫn gồm tháng này");
        result.Actions!.Single().AmountVnd.Should().Be(5_000_000, "10 triệu của 2 tháng trọn, không chia cho cả tháng đang dở");
        source.Verify(s => s.GetCategorySpendAsync(It.IsAny<Guid>(), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30), It.IsAny<CancellationToken>()));
    }

    // ---- Bản ghép dự phòng: câu kiến thức chỉ lấy một đoạn tài liệu ----

    [Fact]
    public void TheFallbackAnswer_QuotesOnlyTheMostRelevantDocumentPassage()
    {
        var at = new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero);
        Evidence Doc(string id, string text) => new(id, "knowledge", null, text, "label", EvidenceSource.Document, at, 1.0);
        var balance = new Evidence("balance", "total_balance", 1_000_000, "Tổng số dư", "VND", EvidenceSource.Confirmed, at, 1.0);

        var claims = LocalTemplateComposer.Compose([Doc("kb_1", "Đoạn một"), Doc("kb_2", "Đoạn hai"), balance, Doc("kb_3", "Đoạn ba")]);

        claims.SelectMany(c => c.EvidenceIds).Should().Equal("kb_1", "balance");
    }
}
