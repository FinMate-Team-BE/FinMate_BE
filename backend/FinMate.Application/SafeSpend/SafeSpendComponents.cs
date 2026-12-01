using FinMate.Application.Common;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.SafeSpend;

public sealed record SafeSpendCosts(long Debt, long Fixed, long Irregular, bool PossibleDuplicateDebt);

/// <summary>Dựng các khoản của BR-SAFE từ dữ liệu đang có. Hàm thuần.</summary>
public static class SafeSpendComponents
{
    private const int WeeksPerYear = 52;
    private const int MonthsPerYear = 12;

    /// <summary>
    /// B (trả nợ), C (chi cố định) và D (khoản năm quy về tháng) — BR-SAFE-04, 05, 06. Khoản định kỳ có tổng số kỳ là trả góp (B).
    /// Khoản vay bằng đúng một kỳ trả góp, hạn nằm trong cửa sổ trả của kỳ đó, được coi là một lần trả và chỉ trừ một lần.
    /// </summary>
    public static SafeSpendCosts MonthlyCosts(
        IReadOnlyList<RecurringItem> items, IReadOnlyList<Loan> openLoans, DateOnly today, int graceDays)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var counted = items.Where(i => i.Direction == RecurringDirection.Outflow && CountsThisMonth(i, monthStart, monthEnd)).ToList();

        var installments = counted.Where(i => i.TotalOccurrences is not null).ToList();
        var debt = installments.Sum(Monthly);
        var duplicate = false;
        // B tính khoản trả góp theo mức quy về một tháng (khoản tuần ≈ 4,33 lần), nên mỗi khoản hấp thụ được tối đa số lần đến hạn của nó trong
        // tháng: khoản tuần 4–5 khoản vay khớp, khoản tháng / năm một. Ghép cả khoản một lần thì khoản vay khớp thứ hai của khoản tuần bị cộng thêm.
        var capacity = installments.ToDictionary(i => i.Id, i => Math.Max(1, DuesWithin(i, monthStart, monthEnd)));
        foreach (var loan in LoanForecast.DueForSpendable(openLoans, monthEnd))
        {
            var same = installments.FirstOrDefault(i => capacity[i.Id] > 0 && IsSameRepayment(i, loan.AmountCents, loan.DueDate, graceDays));
            if (same is null)
            {
                debt += loan.AmountCents;
                continue;
            }

            capacity[same.Id]--;
            duplicate = true;
        }

        var rest = counted.Where(i => i.TotalOccurrences is null).ToList();
        return new SafeSpendCosts(
            debt,
            rest.Where(i => i.Cadence != RecurringCadence.Yearly).Sum(Monthly),
            rest.Where(i => i.Cadence == RecurringCadence.Yearly).Sum(Monthly),
            duplicate);
    }

    /// <summary>
    /// "Phải trả trước kỳ thu nhập kế tiếp" của trần tiền thật (BR-SAFE-14): mọi lần chi định kỳ trong kỳ cộng khoản đi vay đến hạn, nhưng một lần trả có cả
    /// trong sổ vay lẫn khoản trả góp chỉ tính một lần (BR-SAFE-04). Ghép theo từng LẦN chi, không theo cả khoản: mỗi khoản vay đến hạn ghép với một lần chi
    /// chưa ghép của khoản trả góp có đúng số tiền và có cửa sổ trả (<see cref="RecurringSchedule.PaymentWindow"/>, theo <paramref name="graceDays"/>) chứa hạn
    /// của khoản vay, gần hạn nhất trước; lần chi đó bị tiêu thụ. Không khớp lần nào thì khoản vay là một lần trả riêng và được cộng.
    /// </summary>
    public static long PayableBeforeIncome(
        IReadOnlyList<CashflowEvent> recurringEvents, IReadOnlyList<RecurringItem> items, IReadOnlyList<SpendableLoanDto> dueLoans, int graceDays)
    {
        var outflows = recurringEvents.Where(e => e.AmountCents < 0).ToList();
        var payable = -outflows.Sum(e => e.AmountCents);
        var installments = items.Where(i => i.TotalOccurrences is not null).ToDictionary(i => i.Id);
        var unmatched = outflows
            .Where(e => e.RecurringItemId is { } id && installments.ContainsKey(id))
            .Select(e => (Event: e, Item: installments[e.RecurringItemId!.Value]))
            .ToList();

        foreach (var loan in dueLoans.OrderBy(l => l.DueDate))
        {
            var match = unmatched
                .Where(o => -o.Event.AmountCents == loan.AmountCents && Within(RecurringSchedule.PaymentWindow(o.Event.Date, o.Item.Cadence, graceDays), loan.DueDate))
                .OrderBy(o => Math.Abs(o.Event.Date.DayNumber - loan.DueDate.DayNumber))
                .ThenBy(o => o.Event.Date)
                .Select(o => (Found: true, o))
                .FirstOrDefault();
            if (!match.Found)
            {
                payable += loan.AmountCents;
                continue;
            }

            unmatched.Remove(match.o);
        }

        return payable;
    }

    private static bool Within((DateOnly From, DateOnly To) window, DateOnly date) => date >= window.From && date <= window.To;

    /// <summary>Số lần đến hạn của khoản trong [from, to], tính lùi và tiến từ <see cref="RecurringItem.NextDueDate"/>.</summary>
    private static int DuesWithin(RecurringItem item, DateOnly from, DateOnly to)
    {
        var day = RecurringSchedule.DayOf(item);
        var due = item.NextDueDate;
        while (due >= from)
        {
            due = RecurringSchedule.Previous(due, item.Cadence, day);
        }

        var count = 0;
        for (due = RecurringSchedule.Next(due, item.Cadence, day); due <= to; due = RecurringSchedule.Next(due, item.Cadence, day))
        {
            count += due >= from ? 1 : 0;
        }

        return count;
    }

    /// <summary>E — BR-SAFE-07. Số người dùng khai chỉ dùng khi không có mục tiêu và phương pháp không có tỷ lệ.</summary>
    public static long Saving(long goalsRequiredPerMonth, long income, long methodPercent, long depositedThisMonth, long declaredAmount)
    {
        var planned = Math.Max(goalsRequiredPerMonth, income * methodPercent / 100);
        return Math.Max(planned > 0 ? planned : declaredAmount, depositedThisMonth);
    }

    /// <summary>A — BR-SAFE-03. 0 nghĩa là không có nguồn thu nhập nào.</summary>
    public static long Income(long? declared, long recurringInflowMonthly, long? conservativeIrregular, bool variableIncome)
    {
        if (declared is > 0)
        {
            return variableIncome && conservativeIrregular is > 0 ? Math.Min(declared.Value, conservativeIrregular.Value) : declared.Value;
        }

        return recurringInflowMonthly > 0 ? recurringInflowMonthly : conservativeIrregular ?? 0;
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
    /// bằng đúng một kỳ và hạn nằm trong cửa sổ trả. Chi an toàn và tài sản ròng cùng dùng.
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
