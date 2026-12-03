namespace FinMate.Domain.Entities;

/// <summary>Kết quả so hai sự kiện ngân hàng.</summary>
public enum BankEventOrdering
{
    /// <summary>Chắc chắn sớm hơn (khoảng kết thúc trước khi khoảng kia bắt đầu), hoặc chồng nhau và nhận trước.</summary>
    Before,

    /// <summary>Chồng nhau và nhận cùng lúc: cùng một thông báo (hoặc phần lãi / phí tách ra từ nó).</summary>
    Same,

    /// <summary>Chắc chắn muộn hơn, hoặc chồng nhau và nhận sau.</summary>
    After,

    /// <summary>Chồng nhau mà một bên không có lúc nhận (dòng cũ, nhập tay): không biết.</summary>
    Unknown,
}

/// <summary>
/// HÀM DUY NHẤT so thứ tự hai sự kiện ngân hàng (Greptile PR #55). Ngân hàng có khi chỉ ghi ngày hoặc chỉ tới phút; ai-service dựng thành 00:00:00
/// hoặc giây 0 giờ Việt Nam. Mỗi thời điểm vì vậy là một KHOẢNG: đúng 00:00:00 → cả ngày; giây (và phần lẻ) bằng 0 → cả phút; còn lại → một điểm.
/// Khoảng tách rời thì thứ tự rõ; chồng nhau thì lúc nhận thông báo quyết định (Quyết định 2). <see cref="FinancialAccount.Covers"/> (đã gồm =
/// <see cref="BankEventOrdering.Before"/> hoặc <see cref="BankEventOrdering.Same"/>) và kiểm "có giao dịch đã xác nhận mới hơn" trước khi lấy số
/// ngân hàng (<see cref="BankEventOrdering.After"/>) đều đi qua đây; không chỗ nào so giờ sự kiện ngân hàng thô.
/// </summary>
public static class BankEventOrder
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <summary>Khoảng nửa mở [start, end) theo giờ Việt Nam (không có giờ mùa hè). Một điểm có end = start + 1 tick.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) SpanOf(DateTimeOffset at)
    {
        var vn = at.ToOffset(VietnamOffset);
        if (vn.TimeOfDay == TimeSpan.Zero)
        {
            return (vn, vn.AddDays(1));
        }

        if (vn.Ticks % TimeSpan.TicksPerMinute == 0)
        {
            return (vn, vn.AddMinutes(1));
        }

        return (vn, vn.AddTicks(1));
    }

    /// <summary>So sự kiện (<paramref name="at"/>, <paramref name="received"/>) với (<paramref name="otherAt"/>, <paramref name="otherReceived"/>).</summary>
    public static BankEventOrdering Compare(DateTimeOffset at, DateTimeOffset? received, DateTimeOffset otherAt, DateTimeOffset? otherReceived)
    {
        var (start, end) = SpanOf(at);
        var (otherStart, otherEnd) = SpanOf(otherAt);
        if (end <= otherStart)
        {
            return BankEventOrdering.Before;
        }

        if (start >= otherEnd)
        {
            return BankEventOrdering.After;
        }

        if (received is not { } mine || otherReceived is not { } theirs)
        {
            return BankEventOrdering.Unknown;
        }

        return mine < theirs ? BankEventOrdering.Before : mine > theirs ? BankEventOrdering.After : BankEventOrdering.Same;
    }

    /// <summary>
    /// Cận dưới để lọc ứng viên bằng SQL trước khi so bằng <see cref="Compare"/>: một sự kiện bắt đầu trước mốc này thì khoảng của nó (dài tối đa một
    /// ngày) kết thúc không muộn hơn đầu khoảng của <paramref name="at"/>, nên không thể <see cref="BankEventOrdering.After"/>.
    /// </summary>
    public static DateTimeOffset EarliestStartOfAnythingAfter(DateTimeOffset at) => SpanOf(at).Start.AddDays(-1);
}
