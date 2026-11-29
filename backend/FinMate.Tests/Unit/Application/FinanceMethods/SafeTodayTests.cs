using FinMate.Application.FinanceMethods;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

/// <summary>Mức chi an toàn hôm nay: phần còn lại của tháng tính đến đầu ngày chia đều cho số ngày còn lại kể cả hôm nay.</summary>
public class SafeTodayTests
{
    private static readonly DateTimeOffset Nov27NoonVn = new(2026, 11, 27, 12, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void RemainingOfTheMonthIsSplitOverTheDaysLeftIncludingToday()
        => GoalPlanningService.SafeToday(10_000_000, 1_000_000, 5_000_000, Nov27NoonVn).Should().Be(1_000_000); // (10tr − 1tr − 5tr) ÷ 4 ngày (27..30)

    [Fact]
    public void TotalBudgetSmallerThanIncomeCapsTheMonth()
        => GoalPlanningService.SafeToday(17_000_000, 0, 0, Nov27NoonVn, 5_000_000).Should().Be(1_250_000); // min(17tr, 5tr) ÷ 4 ngày

    [Fact]
    public void TotalBudgetLargerThanIncomeDoesNotRaiseTheMonth()
        => GoalPlanningService.SafeToday(4_000_000, 0, 0, Nov27NoonVn, 9_000_000).Should().Be(1_000_000);

    [Fact]
    public void BudgetAloneIsEnoughWhenIncomeIsUnknown()
        => GoalPlanningService.SafeToday(null, 0, 0, Nov27NoonVn, 8_000_000).Should().Be(2_000_000);

    // ---- chưa đủ chi tiêu thật: không dồn cả lương vào những ngày còn lại (lỗi thật 29/11/2026: 17tr ÷ 2 ngày = 8,5tr "an toàn") ----

    private static readonly DateTimeOffset Nov29NoonVn = new(2026, 11, 29, 12, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void NewUser_GetsTheirSurveySpendSpreadOverTheWholeMonth_NotTheWholeSalaryOverTwoDays()
        => GoalPlanningService.LimitSafeToday(8_500_000, 28_300_000, false, 0, 2_500_000, 0, Nov29NoonVn)
            .Should().Be(((long?)83_333, GoalPlanningService.SafeBasisSurvey));

    [Fact]
    public void WithoutEnoughHistory_ABudgetComesBeforeTheSurvey_AndIsSpreadOverTheWholeMonth()
        => GoalPlanningService.LimitSafeToday(3_000_000, 28_300_000, false, 6_000_000, 2_500_000, 0, Nov29NoonVn)
            .Should().Be(((long?)200_000, GoalPlanningService.SafeBasisBudget));

    [Fact]
    public void WithoutHistoryBudgetOrSurvey_NoNumberIsOffered()
        => GoalPlanningService.LimitSafeToday(8_500_000, 28_300_000, false, 0, 0, 0, Nov29NoonVn)
            .Should().Be(((long?)null, GoalPlanningService.SafeBasisNone));

    [Fact]
    public void SpendingBeyondTheEstimateAlreadyThisMonth_StaysNegative()
        => GoalPlanningService.LimitSafeToday(7_000_000, 28_300_000, false, 0, 2_500_000, 3_000_000, Nov29NoonVn)
            .Value.Should().Be(-250_000); // (2,5tr − 3tr) ÷ 2 ngày

    [Fact]
    public void TheWalletBalanceAlwaysCapsTheAnswer_AlsoWithEnoughHistory()
    {
        GoalPlanningService.LimitSafeToday(8_500_000, 1_000_000, true, 0, 0, 0, Nov29NoonVn)
            .Should().Be(((long?)500_000, GoalPlanningService.SafeBasisHistory)); // 1tr ÷ 2 ngày
        GoalPlanningService.LimitSafeToday(300_000, 1_000_000, true, 0, 0, 0, Nov29NoonVn).Value.Should().Be(300_000);
        GoalPlanningService.LimitSafeToday(8_500_000, -200_000, true, 0, 0, 0, Nov29NoonVn).Value.Should().Be(0);
    }

    [Fact]
    public void OverspentMonthIsNegativeAndNoIncomeIsUnknown()
    {
        GoalPlanningService.SafeToday(10_000_000, 0, 20_938_000, Nov27NoonVn).Should().BeNegative();
        GoalPlanningService.SafeToday(null, 0, 0, Nov27NoonVn).Should().BeNull();
    }
}
