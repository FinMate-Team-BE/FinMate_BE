using FinMate.Application.Budgets;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Budgets;

public class BudgetTotalRuleTests
{
    private static Budget Total(long limit) => new() { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), LimitCents = limit };
    private static Budget Cat(long limit) => new() { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), CategoryId = Guid.NewGuid(), LimitCents = limit };

    [Fact]
    public void CategoryAboveTotal_IsRejected_WithRemainingRoomInMessage()
    {
        var all = new[] { Total(7_000_000), Cat(2_000_000) };

        var act = () => BudgetTotalRule.EnsureCategoryFits(all, excludeBudgetId: null, 8_000_000);

        act.Should().Throw<BusinessRuleException>().Where(e => e.ErrorCode == BudgetErrorCodes.CategoryExceedsTotal)
            .WithMessage("*5.000.000 ₫*");
    }

    [Fact]
    public void CategoriesSummingExactlyToTotal_AreAllowed()
        => BudgetTotalRule.EnsureCategoryFits(new[] { Total(7_000_000), Cat(2_000_000) }, null, 5_000_000);

    [Fact]
    public void NoTotalBudget_CategoryIsUnbounded()
        => BudgetTotalRule.EnsureCategoryFits(new[] { Cat(1_000_000) }, null, 99_000_000);

    [Fact]
    public void EditingCategory_ExcludesItselfFromTheSum()
    {
        var food = Cat(3_000_000);
        var all = new[] { Total(7_000_000), food, Cat(2_000_000) };

        BudgetTotalRule.EnsureCategoryFits(all, food.Id, 5_000_000);
        var act = () => BudgetTotalRule.EnsureCategoryFits(all, food.Id, 5_000_001);

        act.Should().Throw<BusinessRuleException>();
    }

    [Fact]
    public void LoweringAnAlreadyOverCategory_IsAllowed()
    {
        var edu = Cat(8_000_000);
        BudgetTotalRule.EnsureCategoryFits(new[] { Total(7_000_000), edu }, edu.Id, 7_500_000, oldLimit: 8_000_000);
    }

    [Fact]
    public void GroupAndDeletedBudgets_AreIgnored()
    {
        var group = new Budget { Id = Guid.NewGuid(), GroupId = Guid.NewGuid(), CategoryId = Guid.NewGuid(), LimitCents = 50_000_000 };
        var deleted = Cat(50_000_000);
        deleted.DeletedAt = DateTimeOffset.UtcNow;

        BudgetTotalRule.EnsureCategoryFits(new[] { Total(7_000_000), group, deleted }, null, 7_000_000);
    }

    [Fact]
    public void TotalBelowCategories_IsRejected_ButRaisingIsAlwaysAllowed()
    {
        var all = new[] { Cat(3_000_000), Cat(2_000_000) };

        BudgetTotalRule.EnsureTotalCovers(all, 5_000_000);
        var act = () => BudgetTotalRule.EnsureTotalCovers(all, 4_999_999);
        act.Should().Throw<BusinessRuleException>().Where(e => e.ErrorCode == BudgetErrorCodes.TotalBelowCategories);

        BudgetTotalRule.EnsureTotalCovers(all, 6_000_000, oldLimit: 1_000_000);
    }
}
