using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.SavingGoals;
using FinMate.Domain.Enums;

namespace FinMate.Application.FinanceMethods;

public class GoalPlanningService : IGoalPlanningService
{
    private readonly IFinanceMethodRepository _methods;
    private readonly IUserMethodRepository _userMethods;
    private readonly ISurveyRepository _surveys;
    private readonly IUserRepository _users;
    private readonly IBudgetRepository _budgets;
    private readonly ISavingGoalRepository _goals;
    private readonly IFinanceSnapshotRepository _snapshots;
    // null (test cũ): coi như đủ lịch sử và không chặn theo số dư.
    private readonly IForecastDataRepository? _history;
    private readonly IFinancialAccountRepository? _accounts;
    private readonly ISystemConfigProvider? _config;

    public GoalPlanningService(
        IFinanceMethodRepository methods,
        IUserMethodRepository userMethods,
        ISurveyRepository surveys,
        IUserRepository users,
        IBudgetRepository budgets,
        ISavingGoalRepository goals,
        IFinanceSnapshotRepository snapshots,
        IForecastDataRepository? history = null,
        IFinancialAccountRepository? accounts = null,
        ISystemConfigProvider? config = null)
    {
        _history = history;
        _accounts = accounts;
        _config = config;
        _methods = methods;
        _userMethods = userMethods;
        _surveys = surveys;
        _users = users;
        _budgets = budgets;
        _goals = goals;
        _snapshots = snapshots;
    }

    public async Task<IReadOnlyList<GoalSuggestionDto>> GetSuggestionsAsync(Guid userId, CancellationToken ct = default)
    {
        var active = (await _userMethods.GetActiveAsync(userId, ct)).OrderBy(a => a.Role).ToList();   // cách chính trước
        if (active.Count == 0)
        {
            return [];
        }

        var methods = (await _methods.GetMethodsByIdsAsync(active.Select(a => a.MethodId), ct)).ToDictionary(m => m.Id);
        var links = (await _methods.GetLinksForMethodsAsync(methods.Keys, ct)).ToLookup(l => l.MethodId);
        var templates = (await _methods.GetTemplatesAsync(includeInactive: false, ct)).ToDictionary(t => t.Id);

        // Signals của người dùng quyết định mẫu nào KHÔNG được gợi ý (vd đang thiếu hụt dòng tiền thì không đẩy tiết kiệm). Chưa làm khảo sát = không signal nào = không loại gì.
        var signals = SurveySignals.FromAnswers(
            await _surveys.GetAnswersAsync(userId, ct),
            await _surveys.GetQuestionsAsync(includeInactive: true, ct),
            await _surveys.GetOptionsAsync(includeInactive: true, ct));

        var suggestions = new List<GoalSuggestionDto>();
        var seen = new HashSet<string>();
        foreach (var userMethod in active.Where(a => methods.ContainsKey(a.MethodId)))
        {
            var method = methods[userMethod.MethodId];
            foreach (var link in links[method.Id].OrderBy(l => l.SortOrder))
            {
                if (!templates.TryGetValue(link.TemplateId, out var template) || !seen.Add(template.Code))
                {
                    continue;
                }

                if (FinanceJson.ReadStringList(link.Conditions, "excludes").Any(signals.ContainsKey))
                {
                    seen.Remove(template.Code);   // bị loại ở cách này nhưng cách kia vẫn có thể gợi ý được
                    continue;
                }

                suggestions.Add(new GoalSuggestionDto(
                    template.Code, template.Name, template.Description, FinanceJson.ToElement(template.DefaultParams), method.Code));
            }
        }

        return suggestions;
    }

    /// <summary>
    /// Mức chi an toàn của HÔM NAY: phần còn lại của tháng TÍNH ĐẾN ĐẦU NGÀY (thu nhập − để dành − đã chi các ngày trước) chia đều cho số ngày còn lại kể cả hôm nay.
    /// Cố định suốt ngày (chi hôm nay không làm nó tụt), sang ngày mới thì tính lại. Âm khi tháng đã chi vượt; null khi chưa khai thu nhập.
    /// </summary>
    internal static long? SafeToday(long? income, long setAside, long spentBeforeToday, DateTimeOffset now, long? totalBudgetCents = null)
    {
        // Ngân sách tháng người dùng tự đặt là trần: lấy mức nhỏ hơn giữa thu nhập dự kiến và ngân sách tổng.
        // Có ngân sách mà chưa khai thu nhập thì vẫn tính theo ngân sách.
        long? monthlyCap = (income, totalBudgetCents) switch
        {
            (null, null) => null,
            (null, { } budget) => budget,
            ({ } inc, null) => inc,
            ({ } inc, { } budget) => Math.Min(inc, budget),
        };
        if (monthlyCap is null)
        {
            return null;
        }

        var today = VietnamTime.DateOf(now);
        var daysLeft = DateTime.DaysInMonth(today.Year, today.Month) - today.Day + 1;
        return (monthlyCap.Value - setAside - spentBeforeToday) / daysLeft;
    }

    public async Task<SpendableDto> GetSpendableAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User", userId);
        long? income = user.MonthlyIncomeCents is > 0 ? user.MonthlyIncomeCents : null;

        var now = DateTimeOffset.UtcNow;
        var (start, end) = VietnamTime.MonthRange(now);
        var spent = await _snapshots.GetDebitTotalAsync(userId, start, end, ct);
        var (dayStart, dayEnd) = VietnamTime.DayRange(VietnamTime.DateOf(now));
        var spentToday = await _snapshots.GetDebitTotalAsync(userId, dayStart, dayEnd, ct);

        var primary = (await _userMethods.GetActiveAsync(userId, ct)).FirstOrDefault(a => a.Role == UserMethodRole.Primary);
        var method = primary is null ? null : await _methods.GetMethodByIdAsync(primary.MethodId, ct);
        var mode = method?.GoalMode;

        var deposits = await _snapshots.GetGoalDepositsAsync(userId, start, end, ct);
        var goals = new List<SpendableGoalDto>();
        foreach (var goal in await _goals.GetListForUserAsync(userId, SavingGoalStatus.Active, ct))
        {
            var remaining = Math.Max(0, goal.TargetCents - goal.SavedCents);
            var reservesUpfront = mode is GoalMode.ReserveFirst or GoalMode.Envelope;
            var required = reservesUpfront && goal.Deadline is { } deadline && remaining > 0
                ? GoalFeasibilityCalculator.RequiredPerMonth(remaining, deadline, now)
                : 0;
            var deposited = deposits.GetValueOrDefault(goal.Id);

            goals.Add(new SpendableGoalDto(goal.Id, goal.Name, required, deposited, SetAside(mode, required, deposited)));
        }

        var setAside = goals.Sum(g => g.SetAsideCents);
        var totalBudget = (await _budgets.GetListForUserAsync(userId, ct))
            .FirstOrDefault(b => b.CategoryId == null && b.GroupId == null && b.PeriodType == BudgetPeriodType.Monthly && b.LimitCents > 0);
        var spentBeforeToday = spent - spentToday;
        var (safeToday, basis) = await SafeTodayWithBasisAsync(
            userId, SafeToday(income, setAside, spentBeforeToday, now, totalBudget?.LimitCents), totalBudget?.LimitCents ?? 0, spentBeforeToday, now, ct);
        return new SpendableDto(
            mode is null ? null : FinanceMapper.GoalModeText(mode.Value),
            income,
            spent,
            setAside,
            income - spent - setAside,   // null khi chưa khai thu nhập: "chưa biết" không phải "bằng 0"
            goals,
            spentToday,
            safeToday,
            basis);
    }

    public const string SafeBasisHistory = "history";
    public const string SafeBasisBudget = "budget";
    public const string SafeBasisSurvey = "survey";
    public const string SafeBasisNone = "none";

    /// <summary>
    /// Chặn mức "an toàn" bằng dữ liệu thật đang có. Chưa đủ chi tiêu thật thì KHÔNG được coi những ngày không ghi chép là không chi (nếu không, cả tháng lương dồn vào vài ngày cuối):
    /// chia ngân sách tổng, hoặc mức chi khai trong khảo sát, cho CẢ số ngày trong tháng; không có cả hai thì không đưa số. Mọi trường hợp đều không vượt số dư ví chia số ngày còn lại.
    /// Phần đã chi vượt vẫn ra số âm.
    /// </summary>
    /// <param name="planLimit">Kết quả của <see cref="SafeToday"/> (thu nhập / ngân sách trừ đã chi, chia số ngày còn lại).</param>
    /// <param name="balance">Tổng số dư các ví được tính vào dự báo; null = không biết nên không chặn.</param>
    internal static (long? Value, string Basis) LimitSafeToday(
        long? planLimit, long? balance, bool enoughHistory, long totalBudget, long surveyMonthlySpend, long spentBeforeToday, DateTimeOffset now)
    {
        var today = VietnamTime.DateOf(now);
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        var daysLeft = daysInMonth - today.Day + 1;

        var value = planLimit;
        var basis = SafeBasisHistory;
        if (!enoughHistory)
        {
            var monthly = totalBudget > 0 ? totalBudget : surveyMonthlySpend;
            if (monthly <= 0)
            {
                return (null, SafeBasisNone);
            }

            basis = totalBudget > 0 ? SafeBasisBudget : SafeBasisSurvey;
            var estimate = Math.Min(monthly / daysInMonth, (monthly - spentBeforeToday) / daysLeft);
            value = planLimit is { } plan ? Math.Min(plan, estimate) : estimate;
        }

        if (value is { } v && balance is { } money)
        {
            value = Math.Min(v, Math.Max(0, money) / daysLeft);
        }

        return (value, basis);
    }

    private async Task<(long? Value, string Basis)> SafeTodayWithBasisAsync(
        Guid userId, long? planLimit, long totalBudget, long spentBeforeToday, DateTimeOffset now, CancellationToken ct)
    {
        var today = VietnamTime.DateOf(now);
        var document = _config is null ? null : (await _config.GetAsync(ct)).Document;

        var enoughHistory = true;
        if (_history is not null && document is not null)
        {
            var rows = await _history.GetTransactionsAsync(userId, today.AddDays(-document.Forecast.HistoryWindowDays), today, ct);
            enoughHistory = rows.Where(t => t.Date < today).Select(t => t.Date).Distinct().Count() >= document.Forecast.MinHistoryDays;
        }

        long survey = 0;
        if (!enoughHistory && totalBudget <= 0 && document is { Agent.SurveySpendEstimate.Count: > 0 })
        {
            survey = Agent.PreliminaryCapacityService.SurveySpend(await _surveys.GetAnswersAsync(userId, ct), document.Agent) ?? 0;
        }

        long? balance = _accounts is null ? null : (await _accounts.GetListByUserAsync(userId, ct)).Where(a => a.IncludeInForecast).Sum(a => a.BalanceCents);
        return LimitSafeToday(planLimit, balance, enoughHistory, totalBudget, survey, spentBeforeToday, now);
    }

    public async Task<GoalFeasibilityDto?> PreviewFeasibilityAsync(
        Guid userId, long targetCents, long savedCents, DateTimeOffset deadline, CancellationToken ct = default, GoalContributionFrequency? frequency = null)
    {
        if (targetCents <= 0 || savedCents < 0)
        {
            throw new BusinessRuleException(FinanceErrorCodes.FeasibilityInputInvalid, "Số tiền mục tiêu phải lớn hơn 0 và số đã có không được âm.");
        }

        // Cùng ràng buộc với CreateSavingGoalCommandValidator/UpdateSavingGoalCommandValidator: hạn đã qua thì
        // MonthsRemaining bên dưới âm/0, bị kẹp về 1 tháng — cho ra con số "cần góp mỗi tháng" trông hợp lý nhưng sai,
        // thay vì báo lỗi rõ ràng ngay từ đầu.
        if (deadline <= DateTimeOffset.UtcNow)
        {
            throw new BusinessRuleException(FinanceErrorCodes.FeasibilityInputInvalid, "Hạn hoàn thành phải ở tương lai.");
        }

        var remaining = Math.Max(0, targetCents - savedCents);
        if (remaining == 0)
        {
            return null;
        }

        var user = await _users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User", userId);
        var income = user.MonthlyIncomeCents;

        // Giống GetGoalProgressQueryHandler: chỉ nạp ngân sách khi đã biết thu nhập.
        var budgetLimits = income is > 0
            ? (await _budgets.GetListForUserAsync(userId, ct)).Sum(b => b.LimitCents)
            : 0;

        return GoalFeasibilityCalculator.Compute(remaining, savedCents, deadline, DateTimeOffset.UtcNow, income, budgetLimits, frequency);
    }

    /// <summary>
    /// Khoản dành cho một mục tiêu trong tháng theo cách phương pháp đưa tiền để dành vào dòng tiền:
    /// <list type="bullet">
    /// <item><b>reserve_first / envelope</b>: giữ TRƯỚC phần cần góp mỗi tháng — hoặc số đã nạp nếu nhiều hơn, để nạp xong không bị trừ hai lần.</item>
    /// <item><b>available_to_spend</b>: chỉ trừ số ĐÃ nạp.</item>
    /// <item><b>track_only</b> hoặc chưa dùng phương pháp: mục tiêu không ảnh hưởng tiền khả dụng.</item>
    /// </list>
    /// </summary>
    private static long SetAside(GoalMode? mode, long required, long deposited) => mode switch
    {
        GoalMode.ReserveFirst or GoalMode.Envelope => Math.Max(required, deposited),
        GoalMode.AvailableToSpend => deposited,
        _ => 0,
    };
}
