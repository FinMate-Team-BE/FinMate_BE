using FinMate.Application.Categories;
using FinMate.Application.Categories.Commands;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.Forecasting;

/// <param name="CategorySlug">Slug danh mục hệ thống (như chat trả về); chỉ dùng khi không có <paramref name="CategoryId"/>.</param>
public sealed record PurchaseCheckCommand(
    Guid UserId, long AmountCents, DateOnly? PurchaseDate, string? Item, Guid? CategoryId, Guid? AccountId, int? HorizonDays, string? CategorySlug = null);

public sealed record PurchaseCheckDto(
    string Status,
    string Verdict,
    string Summary,
    long AmountCents,
    DateOnly PurchaseDate,
    string? Item,
    PurchasePeriodDto Period,
    PurchasePointDto? LowestBefore,
    PurchasePointDto? LowestAfter,
    long? ConservativeLowestAfterCents,
    long BufferCents,
    long ShortfallCents,
    PurchaseBudgetImpactDto Budget,
    PurchasePlanImpactDto Plan,
    long? MaxAffordableCents,
    DateOnly? EarliestSafeDate,
    IReadOnlyList<PurchaseLineDto> Lines,
    IReadOnlyList<PurchaseWarningDto> Warnings,
    string Confidence,
    DateTimeOffset? BalanceAsOf,
    DateTimeOffset ComputedAt)
{
    /// <summary>Phase 84 (BR-LH-08): độ phủ dữ liệu; <c>poor</c> thì không bao giờ <c>fits_plan</c>.</summary>
    public ListenerHealth.DataCoverageSummaryDto? DataCoverage { get; init; }

    /// <summary>Căn cứ của mức chi hằng ngày (<see cref="SpendingBaseline"/>); khác <c>history</c> thì kết quả chỉ để tham khảo.</summary>
    public string SpendBasis { get; init; } = SpendingBaseline.BasisHistory;

    /// <summary>Tiền tự do còn lại của tháng (chi an toàn); null khi chưa tính được.</summary>
    public long? MonthFreeRemainingCents { get; init; }
}

public interface IPurchaseCheckService
{
    /// <summary>Đánh giá "mua khoản này vào ngày đó có ổn không". Chỉ đọc: không tạo giao dịch, không lưu gì.</summary>
    Task<PurchaseCheckDto> CheckAsync(PurchaseCheckCommand command, CancellationToken ct = default);
}

/// <summary>
/// Dựng đầu vào cho <see cref="PurchaseVerdict"/> từ dự báo dòng tiền có sẵn: chạy cùng một engine hai lần (không mua / có khoản mua giả định)
/// để so điểm số dư thấp nhất trong kỳ tới kỳ thu nhập kế tiếp. Số liệu đều do code tính; không có AI trong đường này.
/// </summary>
public class PurchaseCheckService : IPurchaseCheckService
{
    private const long MaxAmountCents = 100_000_000_000;
    private const int ItemMaxLength = 60;
    private const string DefaultLabel = "Khoản mua";

    private readonly IForecastService _forecast;
    private readonly IFinancialAccountRepository _accounts;
    private readonly IRecurringItemRepository _items;
    private readonly IBudgetForecastService _budgets;
    private readonly IGoalPlanningService _goals;
    private readonly IUserRepository _users;
    private readonly ICategoryRepository _categories;
    private readonly ICategoryScope? _categoryScope;
    private readonly ISystemConfigProvider _config;
    private readonly ListenerHealth.IDataCoverageService? _coverage;   // null: không gắn độ phủ (test cũ)
    private readonly Func<DateTimeOffset> _now;
    private readonly SafeSpend.ISafeSpendService? _safeSpend;   // null: không so với tiền tự do (test cũ)
    private readonly ILogger<PurchaseCheckService>? _logger;

    public PurchaseCheckService(
        IForecastService forecast,
        IFinancialAccountRepository accounts,
        IRecurringItemRepository items,
        IBudgetForecastService budgets,
        IGoalPlanningService goals,
        IUserRepository users,
        ICategoryRepository categories,
        ISystemConfigProvider config,
        ListenerHealth.IDataCoverageService? coverage = null,
        SafeSpend.ISafeSpendService? safeSpend = null,
        ILogger<PurchaseCheckService>? logger = null,
        ICategoryScope? categoryScope = null)
        : this(forecast, accounts, items, budgets, goals, users, categories, config, () => DateTimeOffset.UtcNow, coverage, safeSpend, logger)
    {
        _categoryScope = categoryScope;
    }

    internal PurchaseCheckService(
        IForecastService forecast,
        IFinancialAccountRepository accounts,
        IRecurringItemRepository items,
        IBudgetForecastService budgets,
        IGoalPlanningService goals,
        IUserRepository users,
        ICategoryRepository categories,
        ISystemConfigProvider config,
        Func<DateTimeOffset> now,
        ListenerHealth.IDataCoverageService? coverage = null,
        SafeSpend.ISafeSpendService? safeSpend = null,
        ILogger<PurchaseCheckService>? logger = null)
    {
        _logger = logger;
        _safeSpend = safeSpend;
        _coverage = coverage;
        _forecast = forecast;
        _accounts = accounts;
        _items = items;
        _budgets = budgets;
        _goals = goals;
        _users = users;
        _categories = categories;
        _config = config;
        _now = now;
    }

    public async Task<PurchaseCheckDto> CheckAsync(PurchaseCheckCommand command, CancellationToken ct = default)
    {
        var settings = (await _config.GetAsync(ct)).Document.Forecast;
        var now = _now();
        var today = VietnamTime.DateOf(now);
        var purchaseDate = Validate(command, settings, today);
        var user = await _users.GetByIdAsync(command.UserId, ct) ?? throw new NotFoundException("User", command.UserId);

        // Cùng một cửa sổ cho cả hai lần chạy để hai đường số dư thẳng hàng theo ngày.
        var windowEnd = today.AddDays(settings.MaxHorizonDays);
        var label = string.IsNullOrWhiteSpace(command.Item) ? DefaultLabel : command.Item.Trim();
        var baseline = await _forecast.GetCashflowAsync(command.UserId, command.AccountId, windowEnd, ct);
        var withPurchase = await _forecast.RunScenarioAsync(
            new CashflowScenarioCommand(command.UserId, command.AccountId, windowEnd, [new ScenarioItem(purchaseDate, command.AmountCents, RecurringDirection.Outflow, label)]), ct);

        var accounts = await AccountsAsync(command, ct);
        var coverage = _coverage is null ? null : await _coverage.GetForecastSummaryAsync(command.UserId, ct);
        var days = baseline.Days.Zip(withPurchase.Days, (b, a) => new PurchaseDay(b.Date, b.ExpectedBalanceCents, a.ExpectedBalanceCents, a.LowBalanceCents)).ToList();
        var incomeDates = baseline.Days.Where(d => d.Events.Any(e => e.Kind == CashflowEventKinds.RecurringInflow)).Select(d => d.Date).ToList();
        var horizon = command.HorizonDays ?? settings.PurchaseDefaultHorizonDays;
        var period = PurchaseVerdict.ResolvePeriod(today, purchaseDate, incomeDates, command.HorizonDays, settings.PurchaseDefaultHorizonDays, windowEnd, settings.PurchaseMinWindowDays);
        // Tiền tự do còn lại của tháng lấy từ phép tính chi an toàn duy nhất của hệ thống; chưa tính được (thiếu dữ liệu) thì bỏ qua phép so này.
        var safe = await SafeSpendAsync(command.UserId, ct);
        var monthFree = safe?.TodayCents is null ? (long?)null : Math.Max(0, safe.MonthRemainingCents);

        var input = new PurchaseVerdictInput(
            today, purchaseDate, command.AmountCents, user.LowBalanceThresholdCents ?? 0, period, days, incomeDates, horizon,
            // "Biết lịch thu nhập" là có kỳ nhận sau ngày mua, không phải kiểu kỳ xét: kỳ bị kéo dài tối thiểu vẫn là đã biết ngày lương.
            QualityOf(command, baseline, period, accounts, today, settings) with { IncomeScheduleKnown = incomeDates.Any(d => d > purchaseDate), PoorCoverageWarning = coverage is { IsPoor: true } ? coverage.Warning : null, SpendBasis = baseline.Basis },
            await BudgetImpactAsync(command, purchaseDate, today, ct),
            await PlanImpactAsync(command, purchaseDate, today, ct),
            monthFree,
            command.HorizonDays is null ? settings.PurchaseMinWindowDays : 0);
        var result = PurchaseVerdict.Evaluate(input);

        return new PurchaseCheckDto(
            result.Status, result.Verdict, PurchaseVerdict.Summary(input, result, command.Item), command.AmountCents, purchaseDate, command.Item?.Trim(),
            period, result.LowestBefore, result.LowestAfter, result.ConservativeLowestAfterCents, input.BufferCents, result.ShortfallCents,
            input.Budget, input.Plan, result.MaxAffordableCents, result.EarliestSafeDate,
            await LinesAsync(command.UserId, withPurchase, period, today, ct), WithLoanWarnings(result.Warnings, baseline),
            coverage is { IsPoor: true } ? ListenerHealth.ForecastCoverage.LowConfidence : baseline.Confidence,
            accounts.Count == 0 ? null : accounts.Max(a => a.UpdatedAt), now)
        {
            DataCoverage = coverage,
            SpendBasis = baseline.Basis,
            MonthFreeRemainingCents = monthFree,
        };
    }

    /// <summary>Chi an toàn chỉ phục vụ phép so tiền tự do của tháng: lỗi thì bỏ phép so (ghi log tên kiểu lỗi), không làm hỏng cả purchase-check (review PR #61, P2-5).</summary>
    private async Task<SafeSpend.SafeSpendDto?> SafeSpendAsync(Guid userId, CancellationToken ct)
    {
        if (_safeSpend is null)
        {
            return null;
        }

        try
        {
            return await _safeSpend.GetAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning("Safe-spend unavailable for purchase check, month-free comparison skipped ({ErrorType})", ex.GetType().Name);
            return null;
        }
    }

    private static DateOnly Validate(PurchaseCheckCommand command, ForecastSettings settings, DateOnly today)
    {
        if (command.AmountCents <= 0 || command.AmountCents > MaxAmountCents)
        {
            throw Invalid("Giá phải lớn hơn 0 và không quá 100 tỷ đồng.");
        }

        if (command.Item is { } item && item.Trim().Length > ItemMaxLength)
        {
            throw Invalid($"Tên món tối đa {ItemMaxLength} ký tự.");
        }

        var date = command.PurchaseDate ?? today;
        if (date < today || date > today.AddDays(settings.MaxHorizonDays))
        {
            throw Invalid($"Ngày mua phải từ hôm nay tới tối đa {settings.MaxHorizonDays} ngày sau.");
        }

        if (command.HorizonDays is { } horizon && (horizon < 1 || horizon > settings.MaxHorizonDays))
        {
            throw Invalid($"Mốc thời gian phải từ 1 đến {settings.MaxHorizonDays} ngày.");
        }

        return date;
    }

    private static BusinessRuleException Invalid(string message) => new(ForecastErrorCodes.PurchaseInvalid, message);

    /// <summary>Cùng phạm vi ví với dự báo: một ví cụ thể của chính user, hoặc mọi ví đang được tính vào dự báo.</summary>
    private async Task<IReadOnlyList<FinancialAccount>> AccountsAsync(PurchaseCheckCommand command, CancellationToken ct)
    {
        if (command.AccountId is { } id)
        {
            return await _accounts.GetByIdAsync(id, command.UserId, ct) is { } one ? [one] : [];
        }

        return (await _accounts.GetListByUserAsync(command.UserId, ct)).Where(a => a.IncludeInForecast).ToList();
    }

    private static PurchaseQuality QualityOf(
        PurchaseCheckCommand command, CashflowForecastDto baseline, PurchasePeriodDto period,
        IReadOnlyList<FinancialAccount> accounts, DateOnly today, ForecastSettings settings)
    {
        // Chưa có cột "số dư cập nhật lúc nào": dùng lần cập nhật gần nhất của các ví trong phạm vi làm xấp xỉ.
        int? age = accounts.Count == 0 ? null : today.DayNumber - VietnamTime.DateOf(accounts.Max(a => a.UpdatedAt)).DayNumber;
        return new PurchaseQuality(
            accounts.Count > 0,
            baseline.Confidence == "low",
            period.Basis == PurchasePeriodBases.NextIncome,
            command.HorizonDays is not null,
            age,
            settings.PurchaseStaleBalanceDays);
    }

    /// <summary>Ngân sách chỉ là ràng buộc kế hoạch (không trừ thêm vào tiền mặt). Không có ngân sách tương ứng thì "chưa rõ", không phải 0.</summary>
    private async Task<PurchaseBudgetImpactDto> BudgetImpactAsync(PurchaseCheckCommand command, DateOnly purchaseDate, DateOnly today, CancellationToken ct)
    {
        var unknown = new PurchaseBudgetImpactDto(PurchaseImpactStatuses.Unknown, null, null, null, null);
        if (!SameMonth(purchaseDate, today))
        {
            return unknown;
        }

        var budgets = await _budgets.GetAsync(command.UserId, ct);
        var categoryId = command.CategoryId
            ?? (string.IsNullOrWhiteSpace(command.CategorySlug) ? null : (await _categories.GetVisibleSystemBySlugAsync(command.UserId, command.CategorySlug.Trim(), ct))?.Id);

        // Review PR #64 (P2-5): cây bật thì xét MỌI ngân sách bị ảnh hưởng (con, cha, tổng) và vượt bất kỳ cái nào là vượt kế hoạch.
        // Cây tắt thì giữ đúng như trước: một ngân sách đầu tiên tìm được.
        if (_categoryScope is not null && await _categoryScope.IsEnabledAsync(ct))
        {
            var scoped = categoryId is { } scopedId ? await _categoryScope.WithParentAsync(command.UserId, scopedId, ct) : [];
            return AffectedImpact(budgets, scoped, command.AmountCents) ?? unknown;
        }

        var match = MatchBudget(budgets, categoryId is { } id
            ? _categoryScope is null ? [id] : await _categoryScope.WithParentAsync(command.UserId, id, ct)
            : [], b => b.CategoryId);
        if (match is null)
        {
            return unknown;
        }

        var after = match.ProjectedCents + command.AmountCents;
        return new PurchaseBudgetImpactDto(
            after > match.LimitCents ? PurchaseImpactStatuses.Over : PurchaseImpactStatuses.Ok, match.CategoryName, match.LimitCents, match.ProjectedCents, after);
    }

    /// <summary>
    /// Phase 109 (P2-5): ngân sách bị ảnh hưởng theo thứ tự của danh mục (chính nó, rồi cha) và ngân sách tổng. Vượt BẤT KỲ cái nào thì trả
    /// đúng cái đó (cái đầu tiên vượt); không vượt thì trả cái đầu tiên. Không có ngân sách nào thì null ("chưa rõ").
    /// </summary>
    internal static PurchaseBudgetImpactDto? AffectedImpact(IReadOnlyList<BudgetForecastDto> budgets, IReadOnlyList<Guid> categoryIds, long amountCents)
    {
        var affected = categoryIds.Select(id => budgets.FirstOrDefault(b => b.CategoryId == id))
            .Concat(budgets.Where(b => b.CategoryId is null).Take(1))
            .OfType<BudgetForecastDto>()
            .ToList();
        if (affected.Count == 0)
        {
            return null;
        }

        var judged = affected.Select(b => (Budget: b, After: b.ProjectedCents + amountCents)).ToList();
        var over = judged.FirstOrDefault(x => x.After > x.Budget.LimitCents);
        var chosen = over.Budget is null ? judged[0] : over;
        return new PurchaseBudgetImpactDto(
            over.Budget is null ? PurchaseImpactStatuses.Ok : PurchaseImpactStatuses.Over,
            chosen.Budget.CategoryName, chosen.Budget.LimitCents, chosen.Budget.ProjectedCents, chosen.After);
    }

    /// <summary>Số còn lại của kế hoạch tháng (<c>/me/spendable</c>, đã tính <c>GoalMode</c>) sau khoản mua. Chưa khai thu nhập thì "chưa rõ".</summary>
    private async Task<PurchasePlanImpactDto> PlanImpactAsync(PurchaseCheckCommand command, DateOnly purchaseDate, DateOnly today, CancellationToken ct)
    {
        var unknown = new PurchasePlanImpactDto(PurchaseImpactStatuses.Unknown, null, null);
        if (!SameMonth(purchaseDate, today))
        {
            return unknown;
        }

        var plan = await _goals.GetSpendableAsync(command.UserId, ct);
        if (plan.SpendableCents is not { } spendable)
        {
            return unknown;
        }

        var after = spendable - command.AmountCents;
        return new PurchasePlanImpactDto(after < 0 ? PurchaseImpactStatuses.Over : PurchaseImpactStatuses.Ok, spendable, after);
    }

    private static bool SameMonth(DateOnly a, DateOnly b) => a.Year == b.Year && a.Month == b.Month;

    /// <summary>Bảng giải thích: số dư đầu kỳ, từng khoản thu/chi theo ngày, chi hằng ngày ước tính và khoản mua; mỗi dòng ghi nguồn.</summary>
    private async Task<IReadOnlyList<PurchaseLineDto>> LinesAsync(
        Guid userId, CashflowForecastDto forecast, PurchasePeriodDto period, DateOnly today, CancellationToken ct)
    {
        var manual = (await _items.ListAsync(userId, RecurringStatus.Active, ct)).Where(i => i.Source == RecurringSource.Manual).Select(i => i.Id).ToHashSet();
        var inPeriod = forecast.Days.Where(d => d.Date <= period.To).ToList();
        var lines = new List<PurchaseLineDto> { new(today, "Số dư hiện tại", forecast.StartBalanceCents, PurchaseSources.Confirmed) };
        foreach (var day in inPeriod)
        {
            // Khoản cho vay chỉ nằm ở đường lạc quan (BR-DEBT-16): không đưa vào các dòng của đường dự kiến.
            lines.AddRange(day.Events.Where(e => !e.OptimisticOnly).Select(e => new PurchaseLineDto(day.Date, e.Label, e.AmountCents, SourceOf(e, manual))));
        }

        // Phase 97: số dư dự kiến đã cộng thu không định kỳ, nên bảng giải thích phải có dòng này.
        var irregular = inPeriod.Sum(d => d.IrregularIncomeCents);
        if (irregular > 0)
        {
            lines.Add(new PurchaseLineDto(null, "Thu nhập không định kỳ (ước tính)", irregular, PurchaseSources.Estimated));
        }

        var flexible = inPeriod.Sum(d => d.FlexibleSpendCents);
        if (flexible > 0)
        {
            var label = forecast.Basis == SpendingBaseline.BasisSurvey ? "Chi tiêu hằng ngày (theo mức bạn khai trong khảo sát)" : "Chi tiêu hằng ngày (ước tính)";
            lines.Add(new PurchaseLineDto(null, label, -flexible, PurchaseSources.Estimated));
        }

        return lines;
    }

    /// <summary>Phase 90 (D13): khoản vay không có hạn không nằm trong đường số dư; nói ra để người dùng tự tính.</summary>
    private static IReadOnlyList<PurchaseWarningDto> WithLoanWarnings(IReadOnlyList<PurchaseWarningDto> warnings, CashflowForecastDto baseline)
        => baseline.UndatedLoans is { Count: > 0 } undated
            ? [.. warnings, new PurchaseWarningDto(
                PurchaseWarningCodes.UndatedLoan,
                $"Có {undated.Count} khoản vay chưa có hạn trả nên chưa được tính vào dự báo.")]
            : warnings;

    private static string SourceOf(CashflowEventDto e, IReadOnlySet<Guid> manual)
        => e.Kind is CashflowEventKinds.Scenario or CashflowEventKinds.LoanOutflow or CashflowEventKinds.LoanInflow
           || (e.RecurringItemId is { } id && manual.Contains(id))
            ? PurchaseSources.UserEntered
            : PurchaseSources.Confirmed;

    /// <summary>
    /// Phase 109 (R3): ngân sách để so một món mua — của chính danh mục, không có thì của danh mục cha (<paramref name="categoryIds"/> theo thứ tự
    /// <see cref="ICategoryScope.WithParentAsync"/>), cuối cùng là ngân sách tổng. Một id (cờ tắt) = như cũ.
    /// </summary>
    internal static T? MatchBudget<T>(IReadOnlyList<T> budgets, IReadOnlyList<Guid> categoryIds, Func<T, Guid?> categoryOf)
        where T : class
        => categoryIds.Select(id => budgets.FirstOrDefault(b => categoryOf(b) == id)).FirstOrDefault(b => b is not null)
            ?? budgets.FirstOrDefault(b => categoryOf(b) is null);
}
