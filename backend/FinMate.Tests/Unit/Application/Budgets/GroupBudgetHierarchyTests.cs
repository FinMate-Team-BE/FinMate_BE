using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Budgets;

/// <summary>
/// Phase 109 (R8, R9): ngân sách nhóm theo danh mục hệ thống cha cũng đếm khoản chia sẻ, chi quỹ và hóa đơn ở danh mục con.
/// Danh mục nhóm (<c>GroupCategory</c>) vẫn phẳng. Cờ tắt thì như cũ.
/// </summary>
public class GroupBudgetHierarchyTests
{
    private static readonly DateTimeOffset Dec7 = new(2026, 12, 7, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset From = new(2026, 11, 30, 17, 0, 0, TimeSpan.Zero), To = From.AddMonths(1);
    private readonly Guid _group = Guid.NewGuid();
    private readonly Category _food = new() { Id = Guid.NewGuid(), Slug = "food", IsSystem = true };
    private readonly Category _coffee;
    private readonly Mock<IGroupFinanceRepository> _finance = new();
    private readonly Mock<IBudgetRepository> _budgets = new();
    private readonly Mock<IGroupAlertNotifier> _alerts = new();
    private readonly Mock<ISystemConfigProvider> _config = new();
    private readonly Mock<ICategoryScope> _scope = new();
    private readonly Dictionary<Guid, BudgetPeriod> _periods = [];

    public GroupBudgetHierarchyTests()
    {
        _coffee = new() { Id = Guid.NewGuid(), Slug = "coffee", IsSystem = true, ParentCategoryId = _food.Id };
        _config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument { Features = new FeatureSettings { Groups = true } }, null));
        _budgets.Setup(r => r.GetPeriodAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, DateTimeOffset _, CancellationToken _) => _periods.GetValueOrDefault(id));
        _budgets.Setup(r => r.AddPeriod(It.IsAny<BudgetPeriod>())).Callback<BudgetPeriod>(p => _periods[p.BudgetId] = p);
    }

    private GroupLedger Ledger() => new(_finance.Object, Mock.Of<IGroupRepository>(), _budgets.Object, Mock.Of<IGroupAccessService>(), _alerts.Object, _config.Object, _scope.Object);

    private void Hierarchy(bool enabled)
    {
        IReadOnlyDictionary<Guid, Guid> map = enabled ? new Dictionary<Guid, Guid> { [_coffee.Id] = _food.Id } : new Dictionary<Guid, Guid>();
        _scope.Setup(s => s.ParentMapAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(map);
        _scope.Setup(s => s.WithParentAsync(null, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? _, Guid id, CancellationToken _) => CategoryScope.WithParent(id, map));
        _scope.Setup(s => s.ExpandAsync(null, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? _, Guid id, CancellationToken _) => CategoryScope.Expand(id, map));
    }

    private Budget Budget(Guid? category) => new() { Id = Guid.NewGuid(), GroupId = _group, CategoryId = category, LimitCents = 3_000_000 };

    private (Budget Food, Budget Total) ArrangeBudgets()
    {
        var food = Budget(_food.Id);
        var total = Budget(null);
        _finance.Setup(f => f.GetMatchingBudgetsAsync(_group, _food.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync([food, total]);
        _finance.Setup(f => f.GetMatchingBudgetsAsync(_group, _coffee.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync([total]);
        return (food, total);
    }

    private Transaction CoffeeShare() => new()
    {
        Id = Guid.NewGuid(), UserId = Guid.NewGuid(), GroupId = _group, CategoryId = _coffee.Id, Category = _coffee, AmountCents = 500_000,
        TransactionType = TransactionType.Debit, Status = TransactionStatus.Confirmed, TransactedAt = Dec7,
    };

    [Theory]
    [InlineData(true, 500_000L)]
    [InlineData(false, 0L)]
    public async Task Apply_shared_child_spend_reaches_parent_group_budget_only_when_enabled(bool enabled, long expectedFood)
    {
        Hierarchy(enabled);
        var (food, total) = ArrangeBudgets();

        await Ledger().ApplyAsync(CoffeeShare(), _coffee, +1);

        (_periods.GetValueOrDefault(food.Id)?.SpentCents ?? 0).Should().Be(expectedFood);
        _periods[total.Id].SpentCents.Should().Be(500_000, "tổng nhóm đếm một lần");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recompute_parent_group_scope_covers_child_shared_fund_and_bill_only_when_enabled(bool enabled)
    {
        Hierarchy(enabled);
        var (food, _) = ArrangeBudgets();
        var scopes = new List<GroupSpendScope>();
        _finance.Setup(f => f.SumGroupNetSpendAsync(It.IsAny<GroupSpendScope>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<GroupSpendScope, IReadOnlyCollection<Guid>, IReadOnlyCollection<Guid>, CancellationToken>((s, _, _, _) => scopes.Add(s))
            .ReturnsAsync(0);

        await Ledger().RecomputeAsync([], [new GroupScopeTouch(_group, _food.Id, null, Dec7)]);

        var foodScope = scopes[0];
        foodScope.Shared.Compile()(CoffeeShare()).Should().Be(enabled);
        foodScope.Fund.Compile()(new GroupFundEntry { GroupId = _group, Kind = GroupFundEntryKind.Expense, CategoryId = _coffee.Id, TransactedAt = Dec7 }).Should().Be(enabled);
        foodScope.Bill!.Compile()(new GroupBill { GroupId = _group, CategoryId = _coffee.Id, OccurredAt = Dec7 }).Should().Be(enabled);
        _periods.Should().ContainKey(food.Id);
    }

    [Fact]
    public async Task Recompute_touch_in_child_recomputes_parent_group_budget()
    {
        Hierarchy(enabled: true);
        var (food, total) = ArrangeBudgets();
        _finance.Setup(f => f.SumGroupNetSpendAsync(It.IsAny<GroupSpendScope>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(500_000);

        await Ledger().RecomputeAsync([], [GroupScopeTouch.Of(CoffeeShare(), _coffee)!]);

        _periods.Keys.Should().BeEquivalentTo([food.Id, total.Id]);
    }

    [Fact]
    public void Touch_keeps_private_child_category_so_its_system_parent_can_be_found()
    {
        var privateChild = new Category { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), IsSystem = false, ParentCategoryId = _food.Id };
        var share = CoffeeShare();
        share.CategoryId = privateChild.Id;

        GroupScopeTouch.Of(share, privateChild)!.SystemCategoryId.Should().Be(privateChild.Id);
    }

    [Fact]
    public void Touch_private_category_without_parent_stays_null_as_before()
        => GroupScopeTouch.Of(CoffeeShare(), new Category { Id = Guid.NewGuid(), UserId = Guid.NewGuid() })!.SystemCategoryId.Should().BeNull();
}
