using FinMate.Application.Common.Models;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.SavingGoals;

/// <summary>
/// Công thức khả thi của một mục tiêu (docx Flow 3 bước 2.2), tách ra để DÙNG CHUNG giữa tiến độ của mục tiêu đã có
/// (<c>GetGoalProgressQueryHandler</c>) và bản xem trước cho mục tiêu chưa tạo (<c>GoalPlanningService</c>) — hai nơi cùng một công thức
/// thì mới không lệch nhau khi ai đó chỉnh một bên.
/// </summary>
internal static class GoalFeasibilityCalculator
{
    /// <summary>Làm tròn LÊN: còn 45 ngày là còn 2 tháng để góp, không phải 1,5 tháng.</summary>
    public static int MonthsRemaining(DateTimeOffset deadline, DateTimeOffset now)
        => Math.Max(1, (int)Math.Ceiling((deadline - now).TotalDays / 30.0));

    /// <summary>Cùng quy ước tháng 30 ngày với <see cref="MonthsRemaining"/>; làm tròn LÊN theo ngày/tuần còn lại.</summary>
    public static int DaysRemaining(DateTimeOffset deadline, DateTimeOffset now)
        => Math.Max(1, (int)Math.Ceiling((deadline - now).TotalDays));

    public static long RequiredPerDay(long remainingCents, DateTimeOffset deadline, DateTimeOffset now)
        => (long)Math.Ceiling(remainingCents / (double)DaysRemaining(deadline, now));

    public static long RequiredPerWeek(long remainingCents, DateTimeOffset deadline, DateTimeOffset now)
        => (long)Math.Ceiling(remainingCents / (double)Math.Max(1, (int)Math.Ceiling(DaysRemaining(deadline, now) / 7.0)));

    public static long RequiredPerMonth(long remainingCents, DateTimeOffset deadline, DateTimeOffset now)
        => (long)Math.Ceiling(remainingCents / (double)MonthsRemaining(deadline, now));

    /// <summary>Tiền cần để dành mỗi tháng cho từng mục tiêu đang chạy có hạn và còn thiếu; mục tiêu không hạn không có "mỗi tháng".</summary>
    public static IEnumerable<(SavingGoal Goal, long PerMonthCents)> ActiveGoalsPerMonth(IEnumerable<SavingGoal> goals, DateTimeOffset now)
        => goals.Where(g => g.Deadline is not null && g.TargetCents > g.SavedCents)
            .Select(g => (g, RequiredPerMonth(g.TargetCents - g.SavedCents, g.Deadline!.Value, now)));

    /// <summary>
    /// Phần tiền có thể góp cho MỘT mục tiêu mỗi tháng, cùng con số "tiết kiệm dự kiến" của chi an toàn (thu nhập − nợ − cố định − khoản năm − chi sống ước tính),
    /// trừ phần các mục tiêu KHÁC đang cần góp. Chưa ước được chi sống (thiếu lịch sử và khảo sát) thì thay bằng tổng hạn mức ngân sách đã đặt.
    /// Trước đây chỉ lấy thu nhập trừ ngân sách nên bỏ sót tiền nhà và trả nợ, cho con số cao hơn khả năng thật.
    /// </summary>
    public static long Capacity(SafeSpendDto safe, long budgetLimitsCents, long otherGoalsPerMonthCents)
        => (safe.ExpectedSavingCents ?? safe.IncomeCents - safe.DebtCents - safe.FixedCents - safe.IrregularCents - budgetLimitsCents) - otherGoalsPerMonthCents;

    /// <param name="remainingCents">Phần còn thiếu, &gt; 0.</param>
    /// <param name="incomeCents">Thu nhập hằng tháng của chi an toàn; null hoặc ≤ 0 = chưa có.</param>
    /// <param name="availablePerMonthCents">Phần có thể dành cho mục tiêu mỗi tháng, từ <see cref="Capacity"/>; có thể âm (đang thiếu).</param>
    public static GoalFeasibilityDto Compute(
        long remainingCents,
        long savedCents,
        DateTimeOffset deadline,
        DateTimeOffset now,
        long? incomeCents,
        long availablePerMonthCents,
        GoalContributionFrequency? frequency = null)
    {
        var monthsRemaining = MonthsRemaining(deadline, now);
        var requiredPerMonth = RequiredPerMonth(remainingCents, deadline, now);
        var perWeek = RequiredPerWeek(remainingCents, deadline, now);
        var perDay = RequiredPerDay(remainingCents, deadline, now);

        if (incomeCents is not { } income || income <= 0)
        {
            // Chưa khai thu nhập: vẫn trả về "mỗi tháng cần bao nhiêu" vì đó là con số hữu ích
            // tự thân, nhưng không kết luận khả thi hay không.
            return new GoalFeasibilityDto(requiredPerMonth, null, null, null, null, null, perWeek, perDay, null, null);
        }

        var available = availablePerMonthCents;
        if (requiredPerMonth <= available)
        {
            return new GoalFeasibilityDto(
                requiredPerMonth, available, true, null, null, 100, perWeek, perDay, income,
                AutoSave(requiredPerMonth, available, requiredPerMonth, perWeek, frequency));
        }

        // Hai hướng điều chỉnh docx nêu. Chỉ gợi ý kéo dài hạn khi còn dư ra được đồng nào —
        // thu nhập đã hết sạch vào ngân sách thì kéo dài bao lâu cũng không góp nổi.
        DateTimeOffset? suggestedDeadline = null;
        long? suggestedTarget = null;

        if (available > 0)
        {
            var monthsNeeded = (int)Math.Ceiling(remainingCents / (double)available);
            suggestedDeadline = now.AddMonths(monthsNeeded);
            suggestedTarget = savedCents + available * monthsRemaining;
        }

        var percent = available <= 0 ? 0 : (int)Math.Min(100, available * 100 / requiredPerMonth);
        return new GoalFeasibilityDto(
            requiredPerMonth, available, false, suggestedDeadline, suggestedTarget, percent, perWeek, perDay, income,
            AutoSave(requiredPerMonth, available, requiredPerMonth, perWeek, frequency));
    }

    /// <summary>
    /// Khoản tự động để dành gợi ý theo nhịp người dùng chọn (tuần hoặc tháng; "tùy chọn"/chưa chọn dùng tháng). Số có thể dành ra theo tuần
    /// quy từ tháng theo cùng tháng 30 ngày. Không còn dư ra đồng nào thì không gợi ý (null).
    /// </summary>
    private static AutoSaveSuggestionDto? AutoSave(long requiredPerMonth, long availablePerMonth, long _, long requiredPerWeek, GoalContributionFrequency? frequency)
    {
        if (availablePerMonth <= 0)
        {
            return null;
        }

        if (frequency == GoalContributionFrequency.Weekly)
        {
            var availablePerWeek = (long)Math.Floor(availablePerMonth * 7 / 30.0);
            return availablePerWeek <= 0
                ? null
                : new AutoSaveSuggestionDto("weekly", Math.Min(requiredPerWeek, availablePerWeek), requiredPerWeek <= availablePerWeek);
        }

        return new AutoSaveSuggestionDto("monthly", Math.Min(requiredPerMonth, availablePerMonth), requiredPerMonth <= availablePerMonth);
    }
}
