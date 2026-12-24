using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastBudgetServicesReportTests(ITestOutputHelper output)
{
    private const long MaxLimitCents = 100_000_000_000;
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherUserId = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid CategoryId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid BudgetId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid SecondBudgetId = Guid.Parse("56666666-6666-6666-6666-666666666666");
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 5, 0, 0, TimeSpan.Zero);

    private readonly Mock<IBudgetRepository> _budgets = new();
    private readonly Mock<IRecurringItemRepository> _items = new();
    private readonly Mock<IForecastDataRepository> _data = new();
    private readonly Mock<ISystemConfigProvider> _config = new();
    private readonly Mock<IAnomalyRepository> _anomalies = new();
    private readonly Mock<ICategoryRepository> _categories = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<ICreateBudgetCommandHandler> _createBudget = new();
    private readonly Mock<ICacheService> _cache = new();

    public static IEnumerable<object[]> BudgetForecastCases => UnitReportCaseData.Ids("Function222", typeof(ForecastBudgetServicesReportTests).FullName!);
    public static IEnumerable<object[]> CategoryForecastCases => UnitReportCaseData.Ids("Function223", typeof(ForecastBudgetServicesReportTests).FullName!);
    public static IEnumerable<object[]> ApplyCases => UnitReportCaseData.Ids("Function224", typeof(ForecastBudgetServicesReportTests).FullName!);

    [Theory]
    [MemberData(nameof(BudgetForecastCases))]
    public async Task BudgetForecastGetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        ArrangeShared();
        int budgetCount = (int)d.Input.GetProperty("budgetCount").GetInt64();
        long budgetLimit = d.Input.GetProperty("budgetLimitCents").GetInt64();
        List<Budget> budgets = [.. new[] { BudgetId, SecondBudgetId }.Take(budgetCount)
            .Select(id => new Budget { Id = id, UserId = UserId, CategoryId = CategoryId, LimitCents = budgetLimit })];
        List<BudgetPeriod> periods = [];
        if (d.InputBool("hasPeriod") && budgetCount > 0)
        {
            periods.Add(new BudgetPeriod
            {
                BudgetId = BudgetId,
                LimitCents = d.Input.GetProperty("periodLimitCents").GetInt64(),
                SpentCents = d.Input.GetProperty("periodSpentCents").GetInt64(),
            });
        }

        _budgets.Setup(b => b.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(budgets);
        _budgets.Setup(b => b.GetPeriodsForUserAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(periods);
        BudgetForecastService service = new(_budgets.Object, _items.Object, _data.Object, _config.Object, () => Now);

        IReadOnlyList<BudgetForecastDto> result = await service.GetAsync(UserId);

        result.Should().HaveCount(d.Expected.GetProperty("count").GetInt32());
        if (result.Count == 0)
        {
            _config.Verify(c => c.GetAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        result[0].BudgetId.Should().Be(BudgetId);
        result[0].LimitCents.Should().Be(d.Expected.GetProperty("limit").GetInt64());
        result[0].SpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
        result[0].DaysRemaining.Should().BeGreaterThan(0);
    }

    [Theory]
    [MemberData(nameof(CategoryForecastCases))]
    public async Task CategoryForecastGetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        ArrangeShared();
        _anomalies.Setup(a => a.GetNotNormalTransactionIdsAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _budgets.Setup(b => b.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _categories.Setup(c => c.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        DateOnly thisMonth = new(VietnamTime.Today().Year, VietnamTime.Today().Month, 1);
        long? offset = d.InputNullableLong("monthOffset");
        string? month = d.InputNullableString("rawMonth") ?? (offset is null ? null : thisMonth.AddMonths((int)offset.Value).ToString("yyyy-MM"));
        CategoryForecastService service = CategoryService();

        Func<Task<CategoryForecastDto>> act = () => service.GetAsync(UserId, month);
        if (d.ExpectedString("outcome") == "ValidationException")
        {
            await act.Should().ThrowAsync<ValidationException>();
            _data.Verify(r => r.GetTransactionsAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        CategoryForecastDto result = await act();
        int expectedOffset = (int)d.Expected.GetProperty("targetOffset").GetInt64();
        result.Month.Should().Be(thisMonth.AddMonths(expectedOffset).ToString("yyyy-MM"));
        result.AvailableMonths.Should().Equal(thisMonth.AddMonths(1).ToString("yyyy-MM"), thisMonth.AddMonths(2).ToString("yyyy-MM"));
        result.EnoughHistory.Should().BeFalse();
        result.SeasonalAdjusted.Should().BeFalse();
        result.Items.Should().BeEmpty();
        result.ProjectedTotalCents.Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(ApplyCases))]
    public async Task CategoryForecastApplyAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        ArrangeShared();
        long limit = d.Input.GetProperty("limitCents").GetInt64();
        int itemCount = (int)d.Input.GetProperty("itemCount").GetInt64();
        List<CategoryBudgetItem> items = d.InputBool("duplicateCategory")
            ? [new CategoryBudgetItem(CategoryId, limit), new CategoryBudgetItem(CategoryId, limit)]
            : [.. Enumerable.Range(0, itemCount).Select(i => new CategoryBudgetItem(i == 0 ? CategoryId : Guid.NewGuid(), limit))];
        string owner = d.InputString("categoryOwner");
        Category? category = owner switch
        {
            "system" => new Category { Id = CategoryId, UserId = null, Slug = "food" },
            "self" => new Category { Id = CategoryId, UserId = UserId, Slug = "mine" },
            "other" => new Category { Id = CategoryId, UserId = OtherUserId, Slug = "theirs" },
            _ => null,
        };
        _categories.Setup(c => c.GetByIdAsync(CategoryId, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        Budget existing = new() { Id = BudgetId, UserId = UserId, CategoryId = CategoryId, LimitCents = 1_000_000, PeriodType = BudgetPeriodType.Monthly };
        _budgets.Setup(b => b.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("hasBudget") ? [existing] : []);
        _budgets.Setup(b => b.GetPeriodAsync(BudgetId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasPeriod") ? new BudgetPeriod { BudgetId = BudgetId, LimitCents = 1_000_000 } : null);
        BudgetPeriod? added = null;
        _budgets.Setup(b => b.AddPeriod(It.IsAny<BudgetPeriod>())).Callback<BudgetPeriod>(p => added = p);
        _transactions.Setup(t => t.SumNetSpendAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Transaction, bool>>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(300_000);
        _createBudget.Setup(c => c.HandleAsync(It.IsAny<CreateBudgetCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BudgetDto(SecondBudgetId, CategoryId, null, null, limit, "Monthly"));
        CategoryForecastService service = CategoryService();

        Func<Task<IReadOnlyList<AppliedCategoryBudgetDto>>> act = () => service.ApplyAsync(UserId, items);
        string outcome = d.ExpectedString("outcome");
        if (outcome != "Success")
        {
            if (outcome == "NotFoundException")
            {
                await act.Should().ThrowAsync<NotFoundException>();
            }
            else
            {
                await act.Should().ThrowAsync<ValidationException>();
            }

            _budgets.Verify(b => b.UpdateAsync(It.IsAny<Budget>(), It.IsAny<CancellationToken>()), Times.Never);
            _createBudget.Verify(c => c.HandleAsync(It.IsAny<CreateBudgetCommand>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        IReadOnlyList<AppliedCategoryBudgetDto> result = await act();
        AppliedCategoryBudgetDto applied = result.Should().ContainSingle().Subject;
        applied.LimitCents.Should().Be(limit);
        applied.Effective.Should().Be(d.ExpectedString("effective"));
        if (applied.Effective == CategoryForecastService.EffectiveNow)
        {
            applied.BudgetId.Should().Be(SecondBudgetId);
            _createBudget.Verify(c => c.HandleAsync(new CreateBudgetCommand(UserId, CategoryId, limit), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            applied.BudgetId.Should().Be(BudgetId);
            existing.LimitCents.Should().Be(limit);
            _budgets.Verify(b => b.UpdateAsync(existing, It.IsAny<CancellationToken>()), Times.Once);
            if (d.Expected.GetProperty("snapshotAdded").GetBoolean())
            {
                added.Should().NotBeNull();
                added!.LimitCents.Should().Be(1_000_000);
            }
            else
            {
                added.Should().BeNull();
            }
        }

        _cache.Verify(c => c.RemoveAsync(It.Is<string>(k => k.Contains(UserId.ToString())), It.IsAny<CancellationToken>()), Times.Once);
    }

    private CategoryForecastService CategoryService()
        => new(_data.Object, _anomalies.Object, _budgets.Object, _categories.Object, _transactions.Object, _createBudget.Object, Mock.Of<IUpdateBudgetLimitCommandHandler>(), _config.Object, _cache.Object);

    private void ArrangeShared()
    {
        _config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        _items.Setup(i => i.ListAsync(UserId, It.IsAny<RecurringStatus>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _data.Setup(r => r.GetTransactionsAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }
}
