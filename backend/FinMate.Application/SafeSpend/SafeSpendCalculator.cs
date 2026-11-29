namespace FinMate.Application.SafeSpend;

/// <summary>Các khoản theo tháng của BR-SAFE (docs/business-rules/chi-an-toan.md), đơn vị đồng.</summary>
public sealed record SafeSpendPlan(long Income, long Debt, long Fixed, long Irregular, long Saving)
{
    /// <summary>F: tiền còn lại để chi sinh hoạt sau các khoản bắt buộc và tiết kiệm.</summary>
    public long Free => Income - Debt - Fixed - Irregular - Saving;
}

public sealed record SafeSpendCash(long Balance, long PayableBeforeIncome, long SavingNotSetAside, long Reserve, int DaysToIncome);

public sealed record SafeSpendInput(
    SafeSpendPlan Plan, long? TotalBudget, long LivingSpentBeforeToday, bool EnoughHistory, int DaysInMonth, int DaysLeft, SafeSpendCash Cash);

public static class SafeSpendBinding
{
    public const string Plan = "plan";
    public const string Cash = "cash";
    public const string Shortfall = "shortfall";
}

/// <param name="Today">Null khi thiếu tiền cho các khoản bắt buộc; âm khi đã chi quá.</param>
public sealed record SafeSpendResult(long? Today, long Free, long Pool, long CashCap, string Binding, bool LimitedByBudget);

public static class SafeSpendCalculator
{
    public static SafeSpendResult Calculate(SafeSpendInput input)
    {
        var (plan, cash) = (input.Plan, input.Cash);
        var free = plan.Free;

        // Ngân sách tổng gồm cả nợ và chi cố định, nên trừ chúng trước khi so với F.
        var budgetRoom = input.TotalBudget - plan.Debt - plan.Fixed - plan.Irregular;
        var limitedByBudget = budgetRoom < free;
        var pool = limitedByBudget ? budgetRoom!.Value : free;

        var cashCap = (cash.Balance - cash.PayableBeforeIncome - cash.SavingNotSetAside - cash.Reserve)
            / Math.Max(1, cash.DaysToIncome);

        if (free < 0 || pool < 0)
            return new SafeSpendResult(null, free, pool, cashCap, SafeSpendBinding.Shortfall, limitedByBudget);

        var today = (pool - input.LivingSpentBeforeToday) / Math.Max(1, input.DaysLeft);
        // Thiếu dữ liệu: không dồn tiền của những ngày không ghi chép vào cuối tháng.
        if (!input.EnoughHistory)
            today = Math.Min(pool / input.DaysInMonth, today);

        // Trần tiền thật chỉ hạ số dương; số âm (đã chi quá) được giữ nguyên.
        var capped = Math.Min(today, Math.Max(0, cashCap));
        return today > 0 && capped < today
            ? new SafeSpendResult(capped, free, pool, cashCap, SafeSpendBinding.Cash, limitedByBudget)
            : new SafeSpendResult(today, free, pool, cashCap, SafeSpendBinding.Plan, limitedByBudget);
    }

    /// <summary>Khảo sát là tổng chi, nên bỏ phần chi cố định và không đều đã tính riêng. Null: không ước được.</summary>
    public static long? ExpectedLivingFromSurvey(long? surveyMonthly, long fixedCost, long irregular)
        => surveyMonthly - fixedCost - irregular is > 0 and var living ? living : null;

    /// <summary>Tiết kiệm dự kiến = phần đã định để dành + phần F chưa tiêu tới (âm là hụt).</summary>
    public static long ExpectedSaving(long saving, long free, long expectedLiving) => saving + (free - expectedLiving);
}
