using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories;
using FinMate.Application.Common;
using FinMate.Application.Forecasting;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

/// <summary>Phase 109 (R8): dự báo ngân sách, dự báo theo danh mục và phát hiện bất thường tính con vào cha. Bản đồ rỗng (cờ tắt) = như cũ.</summary>
public class ForecastHierarchyTests
{
    private static readonly Guid Food = Guid.NewGuid(), Coffee = Guid.NewGuid(), Fun = Guid.NewGuid();
    private static readonly IReadOnlyDictionary<Guid, Guid> Tree = new Dictionary<Guid, Guid> { [Coffee] = Food };
    private static readonly IReadOnlyDictionary<Guid, Guid> Flat = new Dictionary<Guid, Guid>();

    private static ForecastTransaction Spend(DateOnly date, long amount, Guid? category, string? merchant = null)
        => new(Guid.NewGuid(), Account, category, amount, TransactionType.Debit,
            new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset), date, merchant, CounterpartyKey.From(merchant), false);

    [Fact]
    public void Covers_parent_child_and_self_only()
    {
        CategoryScope.Covers(Food, Coffee, Tree).Should().BeTrue();
        CategoryScope.Covers(Food, Food, Tree).Should().BeTrue();
        CategoryScope.Covers(Coffee, Food, Tree).Should().BeFalse("con không gồm cha");
        CategoryScope.Covers(Food, Coffee, Flat).Should().BeFalse();
        CategoryScope.Covers(Food, null, Tree).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BudgetRisk_parent_budget_projects_child_spend_only_with_tree(bool tree)
    {
        var periodStart = new DateOnly(Today.Year, Today.Month, 1);
        var input = new BudgetRiskInput(Guid.NewGuid(), Food, "Ăn uống", 3_000_000, 0, periodStart, periodStart.AddMonths(1).AddDays(-1));
        var history = Enumerable.Range(1, 30).Select(i => Spend(Today.AddDays(-i), 100_000, Coffee)).ToList();

        var result = BudgetRiskCalculator.Compute(input, history, [], [], new Dictionary<Guid, Guid?>(), Today, Rules, 7, tree ? Tree : Flat);

        (result.ProjectedCents > 0).Should().Be(tree);
    }

    [Fact]
    public void CategoryForecast_rolls_children_into_parent_row_and_keeps_total()
    {
        var history = new[]
        {
            Spend(new(2026, 8, 10), 1_000_000, Food), Spend(new(2026, 8, 12), 500_000, Coffee), Spend(new(2026, 8, 14), 300_000, Fun),
            Spend(new(2026, 9, 10), 1_000_000, Food), Spend(new(2026, 9, 12), 500_000, Coffee), Spend(new(2026, 9, 14), 300_000, Fun),
            Spend(new(2026, 10, 10), 1_000_000, Food), Spend(new(2026, 10, 12), 500_000, Coffee), Spend(new(2026, 10, 14), 300_000, Fun),
        };
        var limits = new Dictionary<Guid, long> { [Coffee] = 400_000 };
        var rules = CategoryForecastRules.From(new ForecastSettings());

        var flat = CategoryForecastCalculator.Compute(history, new HashSet<Guid>(), new Dictionary<Guid, long>(), Today, new(2026, 12, 1), rules);
        var rolled = CategoryForecastCalculator.Compute(history, new HashSet<Guid>(), limits, Today, new(2026, 12, 1), rules, Tree);

        rolled.Items.Select(i => i.CategoryId).Should().BeEquivalentTo(new Guid?[] { Food, Fun }, "con không có dòng riêng, nên tổng không đếm hai lần");
        rolled.Items.Single(i => i.CategoryId == Food).ProjectedCents.Should().Be(1_500_000);
        rolled.Items.Sum(i => i.ProjectedCents).Should().Be(flat.Items.Sum(i => i.ProjectedCents));
    }

    [Fact]
    public void CategoryForecast_without_tree_is_unchanged()
    {
        var history = new[] { Spend(new(2026, 10, 10), 1_000_000, Food), Spend(new(2026, 10, 12), 500_000, Coffee) };
        var rules = CategoryForecastRules.From(new ForecastSettings());

        var result = CategoryForecastCalculator.Compute(history, new HashSet<Guid>(), new Dictionary<Guid, long>(), Today, new(2026, 12, 1), rules, Flat);

        result.Items.Select(i => i.CategoryId).Should().BeEquivalentTo(new Guid?[] { Food, Coffee });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Anomaly_child_candidate_uses_parent_samples_only_with_tree(bool tree)
    {
        // 6 bữa ăn 100k ở Ăn uống; một ly cà phê 400k là bất thường so với cả nhóm Ăn uống. Không có cây thì Cà phê chưa đủ mẫu.
        var meals = Enumerable.Range(1, 6).Select(i => Spend(Today.AddDays(-i), 100_000, Food, $"Quán {i}")).ToList();
        var candidate = Spend(Today, 400_000, Coffee, "Quán cà phê mới");

        var finding = AnomalyDetector.Evaluate(candidate, meals.Append(candidate).ToList(), [], [], Rules, AnomalyRules.From(new ForecastSettings()), tree ? Tree : Flat);

        (finding?.Kind == AnomalyKind.CategorySpike).Should().Be(tree);
    }

    [Fact]
    public void PurchaseCheck_prefers_own_budget_then_parent_then_total()
    {
        var food = new FinMate.Domain.Entities.Budget { Id = Guid.NewGuid(), CategoryId = Food };
        var coffee = new FinMate.Domain.Entities.Budget { Id = Guid.NewGuid(), CategoryId = Coffee };
        var total = new FinMate.Domain.Entities.Budget { Id = Guid.NewGuid() };

        PurchaseCheckService.MatchBudget([total, food, coffee], [Coffee, Food], b => b.CategoryId).Should().Be(coffee);
        PurchaseCheckService.MatchBudget([total, food], [Coffee, Food], b => b.CategoryId).Should().Be(food, "mua ở Cà phê thấy ngân sách Ăn uống");
        PurchaseCheckService.MatchBudget([total, food], [Coffee], b => b.CategoryId).Should().Be(total, "cờ tắt: như cũ");
        PurchaseCheckService.MatchBudget([total, food], [], b => b.CategoryId).Should().Be(total, "không có danh mục: ngân sách tổng như cũ");
        PurchaseCheckService.MatchBudget([food], [], b => b.CategoryId).Should().BeNull();
    }
}
