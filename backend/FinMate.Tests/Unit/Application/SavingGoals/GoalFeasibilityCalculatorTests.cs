using FinMate.Application.SavingGoals;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class GoalFeasibilityCalculatorTests
{
    // Tham số thứ 6 của Compute là phần có thể góp mỗi tháng (Capacity: chi an toàn trừ mục tiêu khác), không phải ngân sách.
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    public void MissingIncome_DoesNotJudgeFeasibility(long? income)
    {
        var result = GoalFeasibilityCalculator.Compute(3_000_000, 200_000, Now.AddDays(45), Now, income, 100_000);
        result.RequiredPerMonthCents.Should().Be(1_500_000);
        result.IsFeasible.Should().BeNull();
        result.AvailablePerMonthCents.Should().BeNull();
    }

    [Fact]
    public void IncomeExactlyCoversRequiredSaving_IsFeasible()
    {
        var result = GoalFeasibilityCalculator.Compute(3_000_000, 200_000, Now.AddDays(60), Now, 2_000_000, 1_500_000);
        result.RequiredPerMonthCents.Should().Be(1_500_000);
        result.AvailablePerMonthCents.Should().Be(1_500_000);
        result.IsFeasible.Should().BeTrue();
        result.FeasibilityPercent.Should().Be(100);
    }

    [Fact]
    public void PositiveShortfall_SuggestsALaterDeadlineAndLowerTarget()
    {
        var result = GoalFeasibilityCalculator.Compute(3_000_000, 200_000, Now.AddDays(60), Now, 1_000_000, 500_000);
        result.IsFeasible.Should().BeFalse();
        result.SuggestedDeadline.Should().Be(Now.AddMonths(6));
        result.SuggestedTargetCents.Should().Be(1_200_000);
        result.FeasibilityPercent.Should().Be(33);
    }

    [Fact]
    public void NoDisposableIncome_OffersNoAdjustmentOrAutoSave()
    {
        var result = GoalFeasibilityCalculator.Compute(3_000_000, 0, Now.AddDays(30), Now, 500_000, 0);
        result.IsFeasible.Should().BeFalse();
        result.FeasibilityPercent.Should().Be(0);
        result.SuggestedDeadline.Should().BeNull();
        result.SuggestedTargetCents.Should().BeNull();
        result.AutoSaveSuggestion.Should().BeNull();
    }

    [Fact]
    public void WeeklyFrequency_UsesCeilingForTheRequiredWeeklyAmount()
    {
        var result = GoalFeasibilityCalculator.Compute(3_000_000, 0, Now.AddDays(60), Now, 2_000_000, 1_500_000, GoalContributionFrequency.Weekly);
        result.RequiredPerWeekCents.Should().Be(333_334);
        result.AutoSaveSuggestion!.Frequency.Should().Be("weekly");
        result.AutoSaveSuggestion.AmountCents.Should().Be(333_334);
        result.AutoSaveSuggestion.CoversTarget.Should().BeTrue();
    }
}
