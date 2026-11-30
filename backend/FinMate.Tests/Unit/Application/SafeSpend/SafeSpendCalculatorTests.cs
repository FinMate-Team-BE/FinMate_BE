using FinMate.Application.SafeSpend;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.SafeSpend;

/// <summary>Các ví dụ V1–V9 của docs/business-rules/chi-an-toan.md (BR-SAFE), đúng từng đồng.</summary>
public class SafeSpendCalculatorTests
{
    private static readonly SafeSpendPlan Plan = new(17_000_000, 2_000_000, 5_000_000, 500_000, 3_000_000);

    private static SafeSpendResult Calc(
        long spent = 0, int daysLeft = 30, SafeSpendCash? cash = null, long? budget = null, SafeSpendPlan? plan = null)
        => SafeSpendCalculator.Calculate(new SafeSpendInput(
            plan ?? Plan, budget, spent, 30, daysLeft, cash ?? new SafeSpendCash(1_000_000_000, 0, 0, 0, daysLeft)));

    [Fact]
    public void FreeMoneyIsIncomeMinusDebtFixedIrregularAndSaving() => Plan.Free.Should().Be(6_500_000);

    [Theory]
    [InlineData(30)]
    [InlineData(2)]
    public void V1_BeforeAnySpending_TheMonthIsSplitOverAllItsDays_NeverOverOnlyTheDaysLeft(int daysLeft)
        => Calc(daysLeft: daysLeft).Today.Should().Be(216_666);

    [Fact]
    public void V2_AfterSpending_WhatIsLeftIsSplitOverTheDaysLeft()
        => Calc(spent: 2_600_000, daysLeft: 20).Today.Should().Be(195_000);

    [Fact]
    public void V3_RecordedSpendingLowersTheDay()
        => Calc(spent: 5_000_000, daysLeft: 10).Today.Should().Be(150_000);

    [Fact]
    public void V4_AnOverspentMonthStaysNegative_AndTheCashCapDoesNotHideIt()
        => Calc(spent: 7_000_000, daysLeft: 2).Today.Should().Be(-250_000);

    // BR-SAFE-12 (30/11): đủ dữ liệu cũng không dồn phần chưa chi của cả tháng vào mấy ngày cuối
    [Fact]
    public void V10_UnspentMoneyDoesNotPileUpOnTheLastDays()
        => Calc(spent: 2_000_000, daysLeft: 2).Today.Should().Be(216_666);

    [Fact]
    public void V5_TheRealMoneyCapsTheDay()
    {
        var result = Calc(cash: new SafeSpendCash(4_000_000, 1_500_000, 1_000_000, 850_000, 10));

        (result.Today, result.CashCap, result.Binding).Should().Be(((long?)65_000, 65_000L, SafeSpendBinding.Cash));
    }

    [Fact]
    public void WhenTheRealMoneyIsAlreadyShort_TheDayIsZero_NotNegative()
    {
        var result = Calc(cash: new SafeSpendCash(100_000, 1_500_000, 0, 0, 10));

        (result.Today, result.Binding).Should().Be(((long?)0, SafeSpendBinding.Cash));
    }

    [Theory]
    [InlineData(5_000_000, 4_500_000)]   // V6
    [InlineData(7_500_000, 2_000_000)]   // V7
    [InlineData(10_000_000, -500_000)]   // V8
    public void ExpectedSavingIsThePlannedSavingPlusWhatTheFreeMoneyLeaves(long living, long saved)
        => SafeSpendCalculator.ExpectedSaving(3_000_000, 6_500_000, living).Should().Be(saved);

    [Fact]
    public void V9_ATotalBudgetCapsTheWholeMonth_AfterTakingOutTheObligationsItAlsoCounts()
    {
        var result = Calc(budget: 12_000_000);

        (result.Free, result.Pool, result.Today, result.LimitedByBudget).Should().Be((6_500_000L, 4_500_000L, (long?)150_000, true));
    }

    [Fact]
    public void ABudgetLargerThanNeededChangesNothing()
    {
        var result = Calc(budget: 50_000_000);

        (result.Pool, result.LimitedByBudget).Should().Be((6_500_000L, false));
    }

    [Fact]
    public void NotEnoughForTheObligations_GivesNoNumber()
    {
        var overCommitted = Calc(plan: Plan with { Saving = 10_000_000 });
        var tinyBudget = Calc(budget: 7_000_000);

        (overCommitted.Today, overCommitted.Binding).Should().Be(((long?)null, SafeSpendBinding.Shortfall));
        (tinyBudget.Today, tinyBudget.Binding, tinyBudget.LimitedByBudget).Should().Be(((long?)null, SafeSpendBinding.Shortfall, true));
    }

    [Theory]
    [InlineData(null, 5_000_000, 0, null)]
    [InlineData(2_500_000L, 5_000_000, 0, null)]
    [InlineData(7_500_000L, 5_000_000, 500_000, 2_000_000L)]
    public void ExpectedLivingFromTheSurveyRemovesTheCostsCountedSeparately(long? survey, long fixedCost, long irregular, long? expected)
        => SafeSpendCalculator.ExpectedLivingFromSurvey(survey, fixedCost, irregular).Should().Be(expected);
}
