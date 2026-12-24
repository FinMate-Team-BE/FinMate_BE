using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Budgets.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class BudgetScopeAndDeleteReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherId = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid CategoryId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid GroupId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid GroupCategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset From = new(2026, 10, 31, 17, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 11, 30, 17, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> PersonalCases => UnitReportCaseData.Ids("Function206", typeof(BudgetScopeAndDeleteReportTests).FullName!);
    public static IEnumerable<object[]> GroupCases => UnitReportCaseData.Ids("Function207", typeof(BudgetScopeAndDeleteReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function208", typeof(BudgetScopeAndDeleteReportTests).FullName!);
    public static IEnumerable<object[]> DeadlineCases => UnitReportCaseData.Ids("Function210", typeof(BudgetScopeAndDeleteReportTests).FullName!);
    public static IEnumerable<object[]> EffectiveCases => UnitReportCaseData.Ids("Function215", typeof(BudgetScopeAndDeleteReportTests).FullName!);

    [Theory]
    [MemberData(nameof(PersonalCases))]
    public void Personal_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Func<Transaction, bool> scope = BudgetSpendScope.Personal(UserId, Id(d, "categoryFilter"), From, To).Compile();
        scope(Row(d)).Should().Be(d.Expected.GetProperty("included").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(GroupCases))]
    public void Group_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Func<Transaction, bool> scope = BudgetSpendScope.Group(GroupId, Id(d, "systemCategoryFilter"), Id(d, "groupCategoryFilter"), From, To).Compile();
        scope(Row(d)).Should().Be(d.Expected.GetProperty("included").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(DeleteCases))]
    public async Task DeleteBudget_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid budgetId = Guid.Parse(d.InputString("budgetId"));
        Budget? budget = d.InputBool("budgetOwned") ? new Budget { Id = budgetId, UserId = UserId, LimitCents = 1_000_000 } : null;
        Mock<IBudgetRepository> repository = new();
        repository.Setup(r => r.GetByIdAsync(budgetId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(budget);
        Mock<ICacheService> cache = new();
        DeleteBudgetCommandHandler handler = new(repository.Object, cache.Object);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        Func<Task> act = () => handler.HandleAsync(new DeleteBudgetCommand(UserId, budgetId));
        if (budget is null)
        {
            await act.Should().ThrowAsync<NotFoundException>();
            repository.Verify(r => r.UpdateAsync(It.IsAny<Budget>(), It.IsAny<CancellationToken>()), Times.Never);
            cache.VerifyNoOtherCalls();
            return;
        }
        await act();
        budget.DeletedAt.Should().NotBeNull().And.BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        budget.UpdatedAt.Should().Be(budget.DeletedAt!.Value);
        repository.Verify(r => r.UpdateAsync(budget, It.IsAny<CancellationToken>()), Times.Once);
        (int year, int month) = VietnamTime.YearMonthOf(budget.DeletedAt.Value);
        cache.Verify(c => c.RemoveAsync(CacheKeys.BudgetSummary(UserId, year, month), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [MemberData(nameof(DeadlineCases))]
    public async Task DeadlineError_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        DateTimeOffset? deadline = d.InputNullableString("deadline") switch
        {
            null => null,
            "past" => DateTimeOffset.UtcNow.AddMinutes(-1),
            "nextDay" => DateTimeOffset.UtcNow.AddDays(1),
            "lastAllowedDay" => EndOfVietnamDay(VietnamTime.Today().AddYears(50)),
            _ => EndOfVietnamDay(VietnamTime.Today().AddYears(50).AddDays(1)),
        };
        string? error = await SavingGoalDeadlineRule.ErrorAsync(deadline, config.Object, CancellationToken.None);
        error.Should().Be(d.Expected.GetProperty("error").GetString());
    }

    [Theory]
    [MemberData(nameof(EffectiveCases))]
    public void Effective_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        ParamDef editable = new("t1_pct", "T1", "percent", 70, 1, 98, true);
        ParamDef locked = new("save_pct", "Save", "percent", 20, 0, 100, false);
        Dictionary<string, long> overrides = [];
        if (d.InputNullableString("overrideKey") is { } key) overrides[key] = d.InputNullableLong("overrideValue")!.Value;
        Dictionary<string, long> effective = MethodParams.Effective([editable, locked], overrides);
        effective.Should().BeEquivalentTo(new Dictionary<string, long>
        {
            ["t1_pct"] = d.Expected.GetProperty("t1_pct").GetInt64(),
            ["save_pct"] = d.Expected.GetProperty("save_pct").GetInt64(),
        });
    }

    private static DateTimeOffset EndOfVietnamDay(DateOnly day) => new(day.Year, day.Month, day.Day, 23, 59, 59, VietnamTime.Offset);

    private static Guid? Id(UnitReportCaseData d, string key) => d.InputNullableString(key) is { } value ? Guid.Parse(value) : null;

    private static Transaction Row(UnitReportCaseData d) => new()
    {
        Id = Guid.NewGuid(),
        UserId = d.InputString("rowUser") == "caller" ? UserId : OtherId,
        CategoryId = d.InputNullableString("rowCategory") is { } c ? Guid.Parse(c) : null,
        GroupId = d.InputNullableString("rowGroup") is { } g ? Guid.Parse(g) : null,
        GroupCategoryId = d.InputNullableString("rowGroupCategory") is { } gc ? Guid.Parse(gc) : null,
        TransactedAt = d.InputString("rowAt") switch
        {
            "from" => From,
            "beforeFrom" => From.AddTicks(-1),
            "lastTick" => To.AddTicks(-1),
            "to" => To,
            _ => From.AddDays(10),
        },
    };
}
