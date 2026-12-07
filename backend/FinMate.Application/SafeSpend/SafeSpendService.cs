using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.Forecasting;
using FinMate.Application.ListenerHealth;
using FinMate.Application.SavingGoals;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.SafeSpend;

public static class SafeSpendStatuses
{
    public const string Ok = "plan";
    public const string Incomplete = "incomplete";
    public const string Shortfall = "shortfall";
    public const string NoIncome = "no_income";
}

public static class SafeSpendWarnings
{
    public const string PossibleDuplicateDebt = "possible_duplicate_debt";
    public const string UndatedLoans = "undated_loans";
}

/// <summary>Chi an toàn hôm nay và toàn bộ cách tính (BR-SAFE-20).</summary>
/// <param name="TodayCents">Chỉ có khi <paramref name="Status"/> = <c>plan</c>; âm là đã chi quá.</param>
/// <param name="ExpectedSavingCents">Dự kiến để dành tháng này (BR-SAFE-17); null khi không ước được chi sinh hoạt.</param>
/// <param name="ExpectedSavingIsReference">Dựa trên khảo sát, chỉ để tham khảo (BR-SAFE-18).</param>
public sealed record SafeSpendDto(
    string Status,
    long? TodayCents,
    IReadOnlyDictionary<string, string> Groups,
    IReadOnlyList<string> MissingGroups,
    long IncomeCents,
    long DebtCents,
    long FixedCents,
    long IrregularCents,
    long SavingCents,
    long FreeCents,
    long PoolCents,
    long LivingSpentCents,
    int DaysInMonth,
    int DaysLeft,
    long CashCapCents,
    int DaysToIncome,
    string Binding,
    bool EnoughHistory,
    bool LimitedByBudget,
    long? ExpectedSavingCents,
    bool ExpectedSavingIsReference,
    IReadOnlyList<string> Warnings,
    long LivingSpentTodayCents = 0,
    string? IncomeSource = null)
{
    /// <summary>BR-SAFE-27: phần còn lại của tháng tính từ đầu ngày. Hiện riêng, không phải mức "an toàn" của một ngày.</summary>
    public long MonthRemainingCents => PoolCents - LivingSpentCents;
}

public interface ISafeSpendService
{
    Task<SafeSpendDto> GetAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Thu nhập hằng tháng dùng để tính (BR-SAFE-03), cùng số mà <see cref="GetAsync"/> dùng; kế hoạch tháng lấy từ đây để hai màn không lệch nhau. 0 = chưa có nguồn thu nào.</summary>
    Task<long> GetIncomeAsync(Guid userId, CancellationToken ct = default);
}

/// <summary>
/// Phép tính chi an toàn DUY NHẤT của hệ thống (BR-SAFE-02): gom dữ liệu đang có rồi gọi <see cref="SafeSpendCalculator"/>.
/// Không phụ thuộc <see cref="IGoalPlanningService"/> vì dịch vụ đó gọi vào đây.
/// </summary>
public class SafeSpendService : ISafeSpendService
{
    private readonly IUserRepository _users;
    private readonly IRecurringItemRepository _items;
    private readonly ILoanRepository _loans;
    private readonly ISavingGoalRepository _goals;
    private readonly IFinancialAccountRepository _accounts;
    private readonly IForecastDataRepository _data;
    private readonly IUserMethodService _methods;
    private readonly ISurveyRepository _surveys;
    private readonly IDataCoverageService _coverage;
    private readonly IBudgetRepository _budgets;
    private readonly ICostDeclarationRepository _declarations;
    private readonly IFinanceSnapshotRepository _snapshots;
    private readonly ISystemConfigProvider _config;
    private readonly Func<DateTimeOffset> _now;

    public SafeSpendService(
        IUserRepository users, IRecurringItemRepository items, ILoanRepository loans, ISavingGoalRepository goals, IFinancialAccountRepository accounts,
        IForecastDataRepository data, IUserMethodService methods, ISurveyRepository surveys, IDataCoverageService coverage, IBudgetRepository budgets,
        ICostDeclarationRepository declarations, IFinanceSnapshotRepository snapshots, ISystemConfigProvider config)
        : this(users, items, loans, goals, accounts, data, methods, surveys, coverage, budgets, declarations, snapshots, config, () => DateTimeOffset.UtcNow)
    {
    }

    internal SafeSpendService(
        IUserRepository users, IRecurringItemRepository items, ILoanRepository loans, ISavingGoalRepository goals, IFinancialAccountRepository accounts,
        IForecastDataRepository data, IUserMethodService methods, ISurveyRepository surveys, IDataCoverageService coverage, IBudgetRepository budgets,
        ICostDeclarationRepository declarations, IFinanceSnapshotRepository snapshots, ISystemConfigProvider config, Func<DateTimeOffset> now)
    {
        _users = users;
        _items = items;
        _loans = loans;
        _goals = goals;
        _accounts = accounts;
        _data = data;
        _methods = methods;
        _surveys = surveys;
        _coverage = coverage;
        _budgets = budgets;
        _declarations = declarations;
        _snapshots = snapshots;
        _config = config;
        _now = now;
    }

    public async Task<SafeSpendDto> GetAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User", userId);
        var document = (await _config.GetAsync(ct)).Document;
        var settings = document.Forecast;
        var rules = ForecastRules.From(settings);
        var now = _now();
        var today = VietnamTime.DateOf(now);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        var daysLeft = daysInMonth - today.Day + 1;

        var wallets = (await _accounts.GetListByUserAsync(userId, ct)).Where(a => a.IncludeInForecast).ToList();
        var walletIds = wallets.Select(a => a.Id).ToHashSet();
        var active = await _items.ListAsync(userId, RecurringStatus.Active, ct);
        var completed = await _items.ListAsync(userId, RecurringStatus.Completed, ct);
        var loans = await _loans.ListOpenAsync(userId, ct);
        // Nghĩa vụ là của người dùng, không phụ thuộc ví nào được tính; loại lần trả cũng vậy.
        var excluded = RecurringExclusions.With(active.Select(i => i.ToView()).ToList(), completed, today, settings.HistoryWindowDays);
        var rows = await _data.GetTransactionsAsync(userId, today.AddDays(-settings.HistoryWindowDays), today, ct);
        var past = rows.Where(t => t.Date < today).ToList();

        var costs = SafeSpendComponents.MonthlyCosts([.. active, .. completed], loans, today, rules.OverdueGraceDays);
        var (income, incomeSource) = await IncomeAsync(userId, user, active, excluded, today, settings, rules, ct);
        var (monthFrom, monthTo) = VietnamTime.MonthRange(now);
        var deposits = await _snapshots.GetGoalDepositsAsync(userId, monthFrom, monthTo, ct);
        var deposited = deposits.Values.Sum();
        var declaration = await _declarations.GetAsync(userId, ct);
        var saving = SafeSpendComponents.Saving(
            await GoalsPerMonthAsync(userId, now, ct), income, await MethodSavingPercentAsync(userId, document.Agent, ct), deposited,
            declaration?.SavingAmountCents ?? 0);

        var groups = new Dictionary<string, string>
        {
            [CostGroups.Debt] = CostGroupStates.Of(declaration?.DebtConfirmed ?? false, costs.Debt > 0),
            [CostGroups.Fixed] = CostGroupStates.Of(declaration?.FixedConfirmed ?? false, costs.Fixed > 0),
            [CostGroups.Irregular] = CostGroupStates.Of(declaration?.IrregularConfirmed ?? false, costs.Irregular > 0),
            [CostGroups.Saving] = CostGroupStates.Of(declaration?.SavingConfirmed ?? false, saving > 0),
        };
        var missing = groups.Where(g => g.Value == CostGroupStates.Unknown).Select(g => g.Key).ToList();

        var enough = past.Select(t => t.Date).Distinct().Count() >= settings.MinHistoryDays
            && !(await _coverage.GetForecastSummaryAsync(userId, ct)).IsPoor;
        var spent = SafeSpendComponents.LivingSpent(past.Where(t => t.Date >= monthStart).ToList(), excluded, rules);
        // Chi sinh hoạt hôm nay, lọc khoản định kỳ như S: /me/spendable trừ số này, không trừ tổng chi thô của hôm nay (Phase 108).
        var spentToday = SafeSpendComponents.LivingSpentOn(rows.Where(t => t.Date >= monthStart && t.Date <= today).ToList(), today, excluded, rules);
        var totalBudget = (await _budgets.GetListForUserAsync(userId, ct))
            .FirstOrDefault(b => b.CategoryId == null && b.GroupId == null && b.PeriodType == BudgetPeriodType.Monthly && b.LimitCents > 0);

        // Trần theo tiền thật dùng cùng kỳ "tới lần thu nhập kế tiếp" với màn Dự báo.
        var scoped = ForecastService.ActiveItemsFor(active, walletIds, accountId: null);
        var (periodEnd, _) = SpendableCalculator.Period(today, scoped);
        var recent = BoundaryTransfers.ForRecurring(
            rows, await BoundaryTransfers.OutflowsAsync(_data, userId, walletIds, today.AddDays(-settings.HistoryWindowDays), today, ct));
        var payable = SafeSpendComponents.PayableBeforeIncome(
            CashflowEngine.RecurringEvents(scoped, recent, today, periodEnd, rules), active, LoanForecast.DueForSpendable(loans, periodEnd), rules.OverdueGraceDays);
        var daysToIncome = periodEnd.DayNumber - today.DayNumber + 1;
        var reserve = user.ForecastReserveCents ?? income * settings.ReservePercentOfIncome / 100;

        var plan = new SafeSpendPlan(income, costs.Debt, costs.Fixed, costs.Irregular, saving);
        var result = SafeSpendCalculator.Calculate(new SafeSpendInput(
            plan, totalBudget?.LimitCents, spent, daysInMonth, daysLeft,
            new SafeSpendCash(wallets.Sum(a => a.BalanceCents), payable, Math.Max(0, saving - deposited), reserve, daysToIncome)));

        var status = income <= 0 ? SafeSpendStatuses.NoIncome
            : missing.Count > 0 ? SafeSpendStatuses.Incomplete
            : result.Today is null ? SafeSpendStatuses.Shortfall
            : SafeSpendStatuses.Ok;

        long? living = null;
        var reference = false;
        if (status is SafeSpendStatuses.Ok or SafeSpendStatuses.Shortfall)
        {
            if (enough)
            {
                var span = today.DayNumber - past.Min(t => t.Date).DayNumber;
                living = SafeSpendComponents.LivingSpent(past, excluded, rules) * daysInMonth / span;
            }
            else
            {
                living = SafeSpendCalculator.ExpectedLivingFromSurvey(await SurveySpendAsync(userId, document.Agent, ct), costs.Fixed, costs.Irregular);
                reference = living is not null;
            }
        }

        var warnings = new List<string>();
        if (costs.PossibleDuplicateDebt)
        {
            warnings.Add(SafeSpendWarnings.PossibleDuplicateDebt);
        }

        if (LoanForecast.Undated(loans) is { IOweCents: > 0 })
        {
            warnings.Add(SafeSpendWarnings.UndatedLoans);
        }

        return new SafeSpendDto(
            status, status == SafeSpendStatuses.Ok ? result.Today : null, groups, missing,
            income, costs.Debt, costs.Fixed, costs.Irregular, saving, result.Free, result.Pool, spent,
            daysInMonth, daysLeft, result.CashCap, daysToIncome, result.Binding, enough, result.LimitedByBudget,
            living is { } l ? SafeSpendCalculator.ExpectedSaving(saving, result.Free, l) : null, reference, warnings, spentToday, incomeSource);
    }

    public async Task<long> GetIncomeAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User", userId);
        var settings = (await _config.GetAsync(ct)).Document.Forecast;
        var rules = ForecastRules.From(settings);
        var today = VietnamTime.DateOf(_now());
        var active = await _items.ListAsync(userId, RecurringStatus.Active, ct);
        var completed = await _items.ListAsync(userId, RecurringStatus.Completed, ct);
        var excluded = RecurringExclusions.With(active.Select(i => i.ToView()).ToList(), completed, today, settings.HistoryWindowDays);
        return (await IncomeAsync(userId, user, active, excluded, today, settings, rules, ct)).Amount;
    }

    private async Task<(long Amount, string? Source)> IncomeAsync(
        Guid userId, User user, IReadOnlyList<RecurringItem> active, IReadOnlyList<RecurringItemView> excluded, DateOnly today,
        ForecastSettings settings, ForecastRules rules, CancellationToken ct)
    {
        var recurring = active.Where(i => i.Direction == RecurringDirection.Inflow).Sum(SafeSpendComponents.Monthly);
        var history = await _data.GetTransactionsAsync(userId, today.AddDays(-ForecastService.IrregularLookbackDays(settings)), today, ct);
        var conservative = IncomeEstimator.Irregular(history, excluded, today, settings.IrregularIncomeMonths, rules)?.ConservativeMonthlyCents;
        var variable = user.MonthlyIncomeCents is > 0 && await HasVariableIncomeAsync(userId, user, ct);
        return SafeSpendComponents.IncomeWithSource(user.MonthlyIncomeCents, recurring, conservative is > 0 ? conservative : null, variable);
    }

    /// <summary>Theo chính lời người dùng: ghi đè trong hồ sơ, không có thì tín hiệu của câu trả lời khảo sát.</summary>
    private async Task<bool> HasVariableIncomeAsync(Guid userId, User user, CancellationToken ct)
        => user.IncomeProfileOverride switch
        {
            "variable" => true,
            "stable" => false,
            _ => SurveySignals.FromAnswers(
                await _surveys.GetAnswersAsync(userId, ct),
                await _surveys.GetQuestionsAsync(includeInactive: true, ct),
                await _surveys.GetOptionsAsync(includeInactive: true, ct)).ContainsKey(FinanceSignals.IncomeVariable),
        };

    private async Task<long> GoalsPerMonthAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
        => GoalFeasibilityCalculator.ActiveGoalsPerMonth(await _goals.GetListForUserAsync(userId, SavingGoalStatus.Active, ct), now).Sum(g => g.PerMonthCents);

    private async Task<long> MethodSavingPercentAsync(Guid userId, AgentSettings agent, CancellationToken ct)
    {
        var primary = (await _methods.GetMineAsync(userId, ct))
            .FirstOrDefault(m => string.Equals(m.Role, nameof(UserMethodRole.Primary), StringComparison.OrdinalIgnoreCase));
        return primary is null ? 0 : Math.Min(100, agent.SavingParamKeys.Sum(k => primary.Effective.GetValueOrDefault(k)));
    }

    private async Task<long?> SurveySpendAsync(Guid userId, AgentSettings agent, CancellationToken ct)
        => agent.SurveySpendEstimate.Count == 0 ? null : PreliminaryCapacityService.SurveySpend(await _surveys.GetAnswersAsync(userId, ct), agent);
}
