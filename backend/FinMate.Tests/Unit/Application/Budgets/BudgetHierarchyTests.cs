using System.Linq.Expressions;
using FinMate.Application.Budgets;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Budgets;

/// <summary>
/// Phase 109 (R3, R8): chi ở danh mục con tính vào ngân sách con lẫn ngân sách cha; ngân sách tổng chỉ cộng một lần.
/// Ví dụ: ngân sách Ăn uống (A) 3tr, chi 500k ở Cà phê (C). Cờ tắt thì như cũ: chỉ ngân sách của chính C.
/// </summary>
public class BudgetHierarchyTests
{
    private static readonly DateTimeOffset Dec7 = new(2026, 12, 7, 5, 0, 0, TimeSpan.Zero);
    private readonly Guid _user = Guid.NewGuid(), _food = Guid.NewGuid(), _coffee = Guid.NewGuid();
    private readonly Mock<IBudgetRepository> _budgets = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<IBudgetAlertNotifier> _notifier = new();
    private readonly Mock<IAlertThresholdProvider> _thresholds = new();
    private readonly Mock<ICategoryScope> _scope = new();
    private readonly Dictionary<Guid, BudgetPeriod> _periods = [];

    public BudgetHierarchyTests()
    {
        _notifier.Setup(n => n.IsEnabledAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _thresholds.Setup(t => t.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(AlertThresholds.Default);
        _budgets.Setup(r => r.GetPeriodAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) => _periods.GetValueOrDefault(id));
        _budgets.Setup(r => r.AddPeriod(It.IsAny<BudgetPeriod>())).Callback<BudgetPeriod>(p => _periods[p.BudgetId] = p);
    }

    private BudgetPeriodService Service() => new(_budgets.Object, _notifier.Object, _thresholds.Object, _transactions.Object, _scope.Object);

    private void Hierarchy(bool enabled)
    {
        IReadOnlyDictionary<Guid, Guid> map = enabled ? new Dictionary<Guid, Guid> { [_coffee] = _food } : new Dictionary<Guid, Guid>();
        _scope.Setup(s => s.ParentMapAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(map);
        _scope.Setup(s => s.WithParentAsync(_user, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? _, Guid id, CancellationToken _) => CategoryScope.WithParent(id, map));
        _scope.Setup(s => s.ExpandAsync(_user, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? _, Guid id, CancellationToken _) => CategoryScope.Expand(id, map));
    }

    private Budget Budget(Guid? category, long limit)
        => new() { Id = Guid.NewGuid(), UserId = _user, CategoryId = category, LimitCents = limit, PeriodType = BudgetPeriodType.Monthly };

    /// <summary>Như repo thật: ngân sách của đúng danh mục được hỏi + ngân sách tổng.</summary>
    private (Budget Food, Budget Coffee, Budget Total) ArrangeBudgets()
    {
        var food = Budget(_food, 3_000_000);
        var coffee = Budget(_coffee, 600_000);
        var total = Budget(null, 10_000_000);
        _budgets.Setup(r => r.GetMatchingBudgetsAsync(_user, _food, It.IsAny<CancellationToken>())).ReturnsAsync([food, total]);
        _budgets.Setup(r => r.GetMatchingBudgetsAsync(_user, _coffee, It.IsAny<CancellationToken>())).ReturnsAsync([coffee, total]);
        return (food, coffee, total);
    }

    [Fact]
    public async Task ApplyDelta_child_spend_counts_in_child_parent_and_total_once()
    {
        Hierarchy(enabled: true);
        var (food, coffee, total) = ArrangeBudgets();

        await Service().ApplyDeltaAsync(_user, _coffee, 500_000, Dec7);

        _periods[food.Id].SpentCents.Should().Be(500_000);
        _periods[coffee.Id].SpentCents.Should().Be(500_000);
        _periods[total.Id].SpentCents.Should().Be(500_000, "tổng chung không cộng hai lần");
    }

    [Fact]
    public async Task ApplyDelta_flag_off_parent_budget_untouched()
    {
        Hierarchy(enabled: false);
        var (food, coffee, total) = ArrangeBudgets();

        await Service().ApplyDeltaAsync(_user, _coffee, 500_000, Dec7);

        _periods.Should().NotContainKey(food.Id);
        _periods[coffee.Id].SpentCents.Should().Be(500_000);
        _periods[total.Id].SpentCents.Should().Be(500_000);
    }

    [Fact]
    public async Task ApplyDelta_child_spend_crossing_parent_T2_alerts_parent()
    {
        Hierarchy(enabled: true);
        var (food, _, _) = ArrangeBudgets();
        _periods[food.Id] = new BudgetPeriod { Id = Guid.NewGuid(), BudgetId = food.Id, LimitCents = 3_000_000, SpentCents = 2_500_000 };

        var alerts = await Service().ApplyDeltaAsync(_user, _coffee, 500_000, Dec7);

        alerts.Should().Contain(a => a.Percent >= 100, "ngân sách A chạm 100% nhờ chi ở C");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recompute_parent_budget_scope_includes_child_only_when_enabled(bool enabled)
    {
        Hierarchy(enabled);
        var (food, _, _) = ArrangeBudgets();
        var scopes = new List<Expression<Func<Transaction, bool>>>();
        _transactions.Setup(r => r.SumNetSpendAsync(It.IsAny<Expression<Func<Transaction, bool>>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<Expression<Func<Transaction, bool>>, IReadOnlyCollection<Guid>, CancellationToken>((s, _, _) => scopes.Add(s))
            .ReturnsAsync(0);

        await Service().RecomputeAsync(_user, [], [(_food, Dec7)]);

        var coffeeSpend = new Transaction { UserId = _user, CategoryId = _coffee, TransactedAt = Dec7 };
        scopes.Should().HaveCount(2, "ngân sách A và ngân sách tổng");
        scopes[0].Compile()(coffeeSpend).Should().Be(enabled);
        _periods.Should().ContainKey(food.Id);
    }

    [Fact]
    public async Task Recompute_touch_in_child_recomputes_parent_budget()
    {
        Hierarchy(enabled: true);
        var (food, coffee, total) = ArrangeBudgets();
        _transactions.Setup(r => r.SumNetSpendAsync(It.IsAny<Expression<Func<Transaction, bool>>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(500_000);

        await Service().RecomputeAsync(_user, [], [(_coffee, Dec7)]);

        _periods.Keys.Should().BeEquivalentTo([food.Id, coffee.Id, total.Id]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForBudget_helpers_expand_parent_budget_only_when_enabled(bool enabled)
    {
        Hierarchy(enabled);
        _scope.Setup(s => s.ExpandAsync(null, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? _, Guid id, CancellationToken _) => CategoryScope.Expand(id, enabled ? new Dictionary<Guid, Guid> { [_coffee] = _food } : []));
        var group = Guid.NewGuid();
        var coffee = new Transaction { UserId = _user, GroupId = group, CategoryId = _coffee, TransactedAt = Dec7 };

        var personal = await BudgetSpendScope.PersonalForBudgetAsync(_scope.Object, _user, _food, Dec7.AddDays(-6), Dec7.AddDays(20));
        var grouped = await BudgetSpendScope.GroupForBudgetAsync(_scope.Object, group, _food, null, Dec7.AddDays(-6), Dec7.AddDays(20));
        var noScope = await BudgetSpendScope.PersonalForBudgetAsync(null, _user, _food, Dec7.AddDays(-6), Dec7.AddDays(20));

        personal.Compile()(coffee).Should().Be(enabled);
        grouped.Shared.Compile()(coffee).Should().Be(enabled);
        noScope.Compile()(coffee).Should().BeFalse();
    }
}
