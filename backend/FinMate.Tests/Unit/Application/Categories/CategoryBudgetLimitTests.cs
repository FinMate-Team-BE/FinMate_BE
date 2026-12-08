using FinMate.Application.Categories;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Categories;

/// <summary>
/// Phase 109, review PR #64 (P2-3, P2-5): hạn mức tổng không cộng con khi cha cũng có ngân sách; mua hàng là "vượt kế hoạch" khi VƯỢT BẤT KỲ
/// ngân sách nào bị ảnh hưởng (con, cha, tổng), không chỉ ngân sách đầu tiên tìm thấy.
/// </summary>
public class CategoryBudgetLimitTests
{
    private static readonly Guid User = Guid.NewGuid(), Food = Guid.NewGuid(), Coffee = Guid.NewGuid();
    private static readonly IReadOnlyDictionary<Guid, Guid> Tree = new Dictionary<Guid, Guid> { [Coffee] = Food };
    private static readonly IReadOnlyDictionary<Guid, Guid> Flat = new Dictionary<Guid, Guid>();

    private static Budget BudgetOf(Guid? category, long limit)
        => new() { Id = Guid.NewGuid(), UserId = User, CategoryId = category, LimitCents = limit, PeriodType = BudgetPeriodType.Monthly };

    [Fact]
    public void A_child_budget_is_not_added_on_top_of_a_budgeted_parent_P2_3()
    {
        var budgets = new[] { BudgetOf(Food, 3_000_000), BudgetOf(Coffee, 1_000_000) };

        CategoryScope.LimitTotal(budgets, Tree).Should().Be(3_000_000, "con đã nằm trong ngân sách cha");
        ForecastService.MonthlyBudgetTotal(budgets, Tree).Should().Be(3_000_000);
    }

    [Fact]
    public void Flag_off_keeps_the_plain_sum_P2_3()
    {
        var budgets = new[] { BudgetOf(Food, 3_000_000), BudgetOf(Coffee, 1_000_000) };

        CategoryScope.LimitTotal(budgets, Flat).Should().Be(4_000_000);
        ForecastService.MonthlyBudgetTotal(budgets, Flat).Should().Be(4_000_000);
    }

    [Fact]
    public void A_child_whose_parent_has_no_budget_still_counts_P2_3()
    {
        var budgets = new[] { BudgetOf(Coffee, 1_000_000) };

        CategoryScope.LimitTotal(budgets, Tree).Should().Be(1_000_000);
    }

    [Fact]
    public void The_overall_budget_still_overrides_the_categories_in_the_forecast()
    {
        var budgets = new[] { BudgetOf(null, 10_000_000), BudgetOf(Food, 3_000_000), BudgetOf(Coffee, 1_000_000) };

        ForecastService.MonthlyBudgetTotal(budgets, Tree).Should().Be(10_000_000);
    }

    [Fact]
    public void A_purchase_is_off_plan_when_a_parent_budget_is_exceeded_even_if_the_child_is_fine_P2_5()
    {
        // Cà phê 1tr dự kiến 200k; Ăn uống 3tr dự kiến 2,9tr; mua 500k ở Cà phê: cà phê còn chỗ, nhưng Ăn uống vượt.
        var coffee = new BudgetForecastDto(Guid.NewGuid(), Coffee, "Cà phê", 1_000_000, 0, 200_000, 20, "ok", 0, 0, "test");
        var food = new BudgetForecastDto(Guid.NewGuid(), Food, "Ăn uống", 3_000_000, 0, 2_900_000, 97, "ok", 0, 0, "test");

        var impact = PurchaseCheckService.AffectedImpact([coffee, food], [Coffee, Food], 500_000);

        impact.Should().NotBeNull();
        impact!.Status.Should().Be(PurchaseImpactStatuses.Over);
        impact.Name.Should().Be("Ăn uống", "báo đúng ngân sách đã vượt");
    }

    [Fact]
    public void A_purchase_inside_every_affected_budget_is_ok_P2_5()
    {
        var coffee = new BudgetForecastDto(Guid.NewGuid(), Coffee, "Cà phê", 1_000_000, 0, 200_000, 20, "ok", 0, 0, "test");
        var food = new BudgetForecastDto(Guid.NewGuid(), Food, "Ăn uống", 3_000_000, 0, 2_900_000, 97, "ok", 0, 0, "test");

        var impact = PurchaseCheckService.AffectedImpact([coffee, food], [Coffee, Food], 100_000);

        impact!.Status.Should().Be(PurchaseImpactStatuses.Ok);
    }
}
