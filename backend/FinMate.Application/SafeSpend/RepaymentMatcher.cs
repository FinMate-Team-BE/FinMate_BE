using FinMate.Application.Forecasting;
using FinMate.Domain.Enums;

namespace FinMate.Application.SafeSpend;

/// <summary>Một lần đến hạn của khoản trả góp, theo NGÀY ĐẾN HẠN GỐC (lần quá hạn bị dời trên trục dự báo vẫn mang ngày gốc ở đây).</summary>
public sealed record InstallmentOccurrence(Guid ItemId, DateOnly DueDate, long AmountCents, RecurringCadence Cadence);

/// <param name="UnmatchedLoans">Khoản vay không ghép được với lần đến hạn nào: là lần trả riêng, phải cộng.</param>
public sealed record RepaymentMatch(IReadOnlyList<SpendableLoanDto> UnmatchedLoans, int MatchedCount);

/// <summary>
/// Luật ghép của chi an toàn (BR-SAFE-04/14) giữa khoản đi vay đến hạn và lần đến hạn của khoản trả góp, dùng cho cả B (<see cref="SafeSpendComponents.MonthlyCosts"/>)
/// lẫn "Phải trả" của trần (<see cref="SafeSpendComponents.PayableBeforeIncome"/>). Tài sản ròng (<c>GetNetWorthQueryHandler</c>) dùng
/// <see cref="SafeSpendComponents.IsSameRepayment"/> riêng, vì nó so DƯ NỢ CÒN LẠI của khoản vay với khoản trả góp để không báo nợ hai lần, một câu hỏi khác
/// với "lần trả nào rơi vào tháng / trước kỳ thu nhập" của chi an toàn. Mỗi khoản vay, theo hạn tăng dần, ghép với MỘT lần chưa ghép có đúng số
/// tiền và có cửa sổ trả (<see cref="RecurringSchedule.PaymentWindow"/> quanh ngày đến hạn gốc, theo <c>graceDays</c>) chứa hạn của khoản vay; gần hạn nhất
/// trước, bằng nhau lấy lần sớm hơn. Lần đó bị tiêu thụ. Hàm thuần.
/// </summary>
public static class RepaymentMatcher
{
    public static RepaymentMatch Match(IReadOnlyList<InstallmentOccurrence> occurrences, IReadOnlyList<SpendableLoanDto> loans, int graceDays)
    {
        var open = occurrences.ToList();
        var unmatched = new List<SpendableLoanDto>();
        foreach (var loan in loans.OrderBy(l => l.DueDate))
        {
            var match = open
                .Where(o => o.AmountCents == loan.AmountCents && Covers(o, loan.DueDate, graceDays))
                .OrderBy(o => Math.Abs(o.DueDate.DayNumber - loan.DueDate.DayNumber))
                .ThenBy(o => o.DueDate)
                .FirstOrDefault();
            if (match is null)
            {
                unmatched.Add(loan);
                continue;
            }

            open.Remove(match);
        }

        return new RepaymentMatch(unmatched, loans.Count - unmatched.Count);
    }

    private static bool Covers(InstallmentOccurrence occurrence, DateOnly loanDue, int graceDays)
    {
        var (from, to) = RecurringSchedule.PaymentWindow(occurrence.DueDate, occurrence.Cadence, graceDays);
        return loanDue >= from && loanDue <= to;
    }
}
