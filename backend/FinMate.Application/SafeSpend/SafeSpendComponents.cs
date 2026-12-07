using FinMate.Application.Common;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.SafeSpend;

/// <summary>Thu nhập A lấy từ đâu (BR-SAFE-03): số người dùng khai, tổng khoản thu định kỳ, hay ước tính thận trọng từ lịch sử.</summary>
public static class IncomeSources
{
    public const string Declared = "declared";
    public const string Recurring = "recurring";
    public const string Estimated = "estimated";
}

public sealed record SafeSpendCosts(long Debt, long Fixed, long Irregular, bool PossibleDuplicateDebt);

/// <summary>Các khoản phải trừ hằng tháng cho kế hoạch tháng: theo danh mục (khoản định kỳ có danh mục) và phần còn lại (trả nợ, khoản không có danh mục).</summary>
public sealed record PlanFixedCosts(IReadOnlyDictionary<Guid, long> ByCategory, long Other);

/// <summary>Dựng các khoản của BR-SAFE từ dữ liệu đang có. Hàm thuần.</summary>
public static class SafeSpendComponents
{
    private const int WeeksPerYear = 52;
    private const int MonthsPerYear = 12;

    /// <summary>
    /// B (trả nợ), C (chi cố định) và D (khoản năm quy về tháng) — BR-SAFE-04, 05, 06. Khoản định kỳ có tổng số kỳ là trả góp (B).
    /// Khoản vay ghép được với một lần đến hạn của khoản trả góp trong tháng (<see cref="RepaymentMatcher"/>, theo ngày gốc) là một lần trả, chỉ trừ một lần.
    /// </summary>
    public static SafeSpendCosts MonthlyCosts(
        IReadOnlyList<RecurringItem> items, IReadOnlyList<Loan> openLoans, DateOnly today, int graceDays)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var counted = items.Where(i => i.Direction == RecurringDirection.Outflow && CountsThisMonth(i, monthStart, monthEnd)).ToList();

        var installments = counted.Where(i => i.TotalOccurrences is not null).ToList();
        // B tính khoản trả góp theo mức quy về một tháng; khoản vay ghép với từng lần đến hạn TRONG THÁNG (ngày gốc) qua luật chung, khoản không ghép được
        // là lần trả riêng và cộng vào B.
        var occurrences = installments
            .SelectMany(i => DueDatesWithin(i, monthStart, monthEnd).Select(d => new InstallmentOccurrence(i.Id, d, i.AmountCents, i.Cadence)))
            .ToList();
        var match = RepaymentMatcher.Match(occurrences, LoanForecast.DueForSpendable(openLoans, monthEnd), graceDays);
        var debt = installments.Sum(Monthly) + match.UnmatchedLoans.Sum(l => l.AmountCents);
        var duplicate = match.MatchedCount > 0;

        var rest = counted.Where(i => i.TotalOccurrences is null).ToList();
        return new SafeSpendCosts(
            debt,
            rest.Where(i => i.Cadence != RecurringCadence.Yearly).Sum(Monthly),
            rest.Where(i => i.Cadence == RecurringCadence.Yearly).Sum(Monthly),
            duplicate);
    }

    /// <summary>
    /// Cùng các khoản phải trừ với <see cref="MonthlyCosts"/> (nên khớp chi an toàn), chia theo danh mục để kế hoạch tháng dùng: khoản định kỳ KHÔNG phải trả góp
    /// và có danh mục vào đúng danh mục đó (khoản năm chia 12); trả góp, khoản vay và khoản không có danh mục vào "khác". Tổng luôn bằng nợ + cố định + khoản năm.
    /// </summary>
    public static PlanFixedCosts PlanCosts(IReadOnlyList<RecurringItem> items, IReadOnlyList<Loan> openLoans, DateOnly today, int graceDays)
    {
        var costs = MonthlyCosts(items, openLoans, today, graceDays);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var byCategory = items
            .Where(i => i.Direction == RecurringDirection.Outflow && i.TotalOccurrences is null && i.CategoryId is not null && CountsThisMonth(i, monthStart, monthEnd))
            .GroupBy(i => i.CategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(Monthly));
        return new PlanFixedCosts(byCategory, costs.Debt + costs.Fixed + costs.Irregular - byCategory.Values.Sum());
    }

    /// <summary>
    /// "Phải trả trước kỳ thu nhập kế tiếp" của trần tiền thật (BR-SAFE-14): mọi lần chi định kỳ trong kỳ cộng khoản đi vay đến hạn, nhưng một lần trả có cả
    /// trong sổ vay lẫn khoản trả góp chỉ tính một lần (BR-SAFE-04). Ghép qua <see cref="RepaymentMatcher"/> theo ngày đến hạn GỐC của từng lần chi
    /// (<see cref="CashflowEvent.DueDate"/>); lần quá hạn bị dời sang ngày mai vẫn ghép theo ngày gốc. Khoản vay không ghép được thì cộng.
    /// </summary>
    public static long PayableBeforeIncome(
        IReadOnlyList<CashflowEvent> recurringEvents, IReadOnlyList<RecurringItem> items, IReadOnlyList<SpendableLoanDto> dueLoans, int graceDays)
    {
        var outflows = recurringEvents.Where(e => e.AmountCents < 0).ToList();
        var installments = items.Where(i => i.TotalOccurrences is not null).ToDictionary(i => i.Id);
        var occurrences = outflows
            .Where(e => e.RecurringItemId is { } id && installments.ContainsKey(id))
            .Select(e => new InstallmentOccurrence(e.RecurringItemId!.Value, e.DueDate ?? e.Date, -e.AmountCents, installments[e.RecurringItemId!.Value].Cadence))
            .ToList();
        return -outflows.Sum(e => e.AmountCents) + RepaymentMatcher.Match(occurrences, dueLoans, graceDays).UnmatchedLoans.Sum(l => l.AmountCents);
    }

    /// <summary>Các ngày đến hạn GỐC của khoản trong [from, to], tính lùi và tiến từ <see cref="RecurringItem.NextDueDate"/>.</summary>
    private static List<DateOnly> DueDatesWithin(RecurringItem item, DateOnly from, DateOnly to)
    {
        var day = RecurringSchedule.DayOf(item);
        var due = item.NextDueDate;
        while (due >= from)
        {
            due = RecurringSchedule.Previous(due, item.Cadence, day);
        }

        var dates = new List<DateOnly>();
        for (due = RecurringSchedule.Next(due, item.Cadence, day); due <= to; due = RecurringSchedule.Next(due, item.Cadence, day))
        {
            if (due >= from)
            {
                dates.Add(due);
            }
        }

        return dates;
    }

    /// <summary>E — BR-SAFE-07. Số người dùng khai chỉ dùng khi không có mục tiêu và phương pháp không có tỷ lệ.</summary>
    public static long Saving(long goalsRequiredPerMonth, long income, long methodPercent, long depositedThisMonth, long declaredAmount)
    {
        var planned = Math.Max(goalsRequiredPerMonth, income * methodPercent / 100);
        return Math.Max(planned > 0 ? planned : declaredAmount, depositedThisMonth);
    }

    /// <summary>A — BR-SAFE-03. 0 nghĩa là không có nguồn thu nhập nào.</summary>
    public static long Income(long? declared, long recurringInflowMonthly, long? conservativeIrregular, bool variableIncome)
        => IncomeWithSource(declared, recurringInflowMonthly, conservativeIrregular, variableIncome).Amount;

    /// <summary>A kèm nguồn của nó (<see cref="IncomeSources"/>); nguồn null khi không có thu nhập nào.</summary>
    public static (long Amount, string? Source) IncomeWithSource(long? declared, long recurringInflowMonthly, long? conservativeIrregular, bool variableIncome)
    {
        if (declared is > 0)
        {
            return variableIncome && conservativeIrregular is > 0 && conservativeIrregular.Value < declared.Value
                ? (conservativeIrregular.Value, IncomeSources.Estimated)
                : (declared.Value, IncomeSources.Declared);
        }

        if (recurringInflowMonthly > 0)
        {
            return (recurringInflowMonthly, IncomeSources.Recurring);
        }

        return conservativeIrregular is > 0 ? (conservativeIrregular.Value, IncomeSources.Estimated) : (0, null);
    }

    /// <summary>Khoản thu/chi định kỳ quy về một tháng.</summary>
    public static long Monthly(RecurringItem item) => item.Cadence switch
    {
        RecurringCadence.Weekly => item.AmountCents * WeeksPerYear / MonthsPerYear,
        RecurringCadence.Yearly => item.AmountCents / MonthsPerYear,
        _ => item.AmountCents,
    };

    /// <summary>
    /// S — BR-SAFE-11. <paramref name="monthToYesterday"/> lấy từ <c>IForecastDataRepository.GetTransactionsAsync</c>
    /// (đã loại vay mượn, chuyển khoản, đã trừ hoàn); ở đây loại thêm các lần trả khoản định kỳ.
    /// </summary>
    public static long LivingSpent(
        IReadOnlyList<ForecastTransaction> monthToYesterday, IReadOnlyList<RecurringItemView> exclusionItems, ForecastRules rules)
    {
        var payments = RecurringPaymentFilter.For(monthToYesterday, exclusionItems, rules);
        return monthToYesterday.Where(t => t.Type == TransactionType.Debit && !payments.IsPayment(t)).Sum(t => t.AmountCents);
    }

    /// <summary>
    /// Chi sinh hoạt của riêng ngày <paramref name="day"/> (Phase 108): cùng luật với <see cref="LivingSpent"/>, lọc khoản định kỳ trên cả
    /// <paramref name="monthToDay"/> (để luật "một giao dịch mỗi kỳ" thấy đủ các kỳ), rồi chỉ cộng các khoản chi của ngày đó.
    /// Lần trả khoản định kỳ trong ngày đã nằm trong B/C/D nên không được trừ lần nữa.
    /// </summary>
    public static long LivingSpentOn(
        IReadOnlyList<ForecastTransaction> monthToDay, DateOnly day, IReadOnlyList<RecurringItemView> exclusionItems, ForecastRules rules)
    {
        var payments = RecurringPaymentFilter.For(monthToDay, exclusionItems, rules);
        return monthToDay.Where(t => t.Date == day && t.Type == TransactionType.Debit && !payments.IsPayment(t)).Sum(t => t.AmountCents);
    }

    // Khoản đã xong nhưng có trả trong tháng này vẫn tính cho tháng này (BR-SAFE-05).
    private static bool CountsThisMonth(RecurringItem item, DateOnly monthStart, DateOnly monthEnd)
    {
        var paidThisMonth = item.LastSeenAt is { } seen
            && VietnamTime.DateOf(seen) is var date && date >= monthStart && date <= monthEnd;
        return item.Status switch
        {
            RecurringStatus.Active => paidThisMonth || (!item.ToView().Exhausted && !(item.EndDate < monthStart)),
            RecurringStatus.Completed => paidThisMonth,
            _ => false,
        };
    }

    /// <summary>
    /// Khoản vay còn <paramref name="loanRemaining"/>, hạn <paramref name="loanDue"/>, có phải chính là một lần trả của khoản trả góp này không:
    /// bằng đúng một kỳ và hạn nằm trong cửa sổ trả. Chỉ tài sản ròng dùng; chi an toàn ghép theo từng lần đến hạn qua <see cref="RepaymentMatcher"/>.
    /// </summary>
    public static bool IsSameRepayment(RecurringItem item, long loanRemaining, DateOnly loanDue, int graceDays)
        => item.AmountCents == loanRemaining && DueNear(item, loanDue, graceDays);

    // Kỳ của tháng này có thể đã trả (ngày đến hạn đã đẩy sang kỳ sau) nên xét cả kỳ trước, kỳ này và kỳ sau.
    private static bool DueNear(RecurringItem item, DateOnly loanDue, int graceDays)
    {
        var day = RecurringSchedule.DayOf(item);
        DateOnly[] dues =
        [
            RecurringSchedule.Previous(item.NextDueDate, item.Cadence, day),
            item.NextDueDate,
            RecurringSchedule.Next(item.NextDueDate, item.Cadence, day),
        ];
        return dues.Any(due =>
        {
            var (from, to) = RecurringSchedule.PaymentWindow(due, item.Cadence, graceDays);
            return loanDue >= from && loanDue <= to;
        });
    }
}
