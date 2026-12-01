using FinMate.Domain.Enums;

namespace FinMate.Domain.Entities;

public class FinancialAccount
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ProviderConfigId { get; set; }
    public AccountType AccountType { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public string? PackageName { get; set; }
    public bool IsMonitored { get; set; } = true;
    public long BalanceCents { get; set; }

    /// <summary>
    /// Thời điểm giao dịch của thông báo ngân hàng gần nhất mà <see cref="BalanceCents"/> đã LẤY THEO số ngân hàng báo. Mọi sự kiện ngân hàng của
    /// ví xảy ra trước mốc này đã nằm trong số đó. Null: chưa lần nào lấy số ngân hàng.
    /// </summary>
    public DateTimeOffset? BankBalanceAsOf { get; set; }

    /// <summary>Nửa sau của mốc: lúc nhận thông báo đã tạo mốc. Null với mốc cũ (trước review 2026-12-01) không tìm lại được.</summary>
    public DateTimeOffset? BankBalanceReceivedAt { get; set; }

    /// <summary>Giao dịch đã tạo mốc. Không FK: chỉ để chẩn đoán và làm đường lui cho dòng cũ thiếu giờ nhận.</summary>
    public Guid? BankBalanceTransactionId { get; set; }

    /// <summary>Có cộng số dư ví này vào dự báo dòng tiền và số tiền có thể chi không (ví tiết kiệm dài hạn thường tắt).</summary>
    public bool IncludeInForecast { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Vị từ "số ngân hàng đã gồm" (review 2026-12-01): sự kiện ngân hàng <paramref name="transaction"/> đã nằm trong số dư ví lấy từ ngân hàng chưa.
    /// Đã gồm thì MỌI thao tác (xác nhận, sửa, xoá, gộp, chuyển đổi) không được đổi số dư ví theo vế này nữa: ví chỉ đổi lại ở lần lấy số ngân hàng sau
    /// (Quyết định 1). Hỏi tại thời điểm thao tác, không phải lúc xác nhận, và hỏi cho TỪNG vế (ví nguồn, ví đích của một Transfer). Nhập tay không
    /// bao giờ "đã gồm": ngân hàng không xác nhận nó.
    /// <para>
    /// Bất biến dựa vào: mỗi user có tối đa MỘT ví sống cho mỗi package (unique index <c>uq_financial_accounts_user_package</c> trên
    /// <c>(user_id, package_name)</c>, lọc <c>package_name IS NOT NULL AND deleted_at IS NULL</c>; test <c>WalletPackageUniquenessTests</c>). Nhờ đó
    /// package của khoá chỉ ra đúng một ví: khoá là của vế nào thì chỉ ví đó có thể "đã gồm". Bỏ ràng buộc này thì phải xem lại vị từ.
    /// </para>
    /// <para>Một Transfer mang một khoá: của chiều tiền ra nếu đã gộp, nếu không thì của chiều tiền vào. Vế kia không được nhận ra (giới hạn đã biết).</para>
    /// </summary>
    public bool Covers(Transaction transaction)
    {
        // Quy tắc đầu tiên (PR #55): KHÔNG có khoá sự kiện thì KHÔNG BAO GIỜ "đã gồm", bất kể loại giao dịch hay nguồn. Mọi dòng do ngân hàng báo
        // đều có khoá (BankEvent.Stamp, CHECK chk_transactions_bank_event_key, backfill dòng cũ); một Transfer chỉ nhận khoá của thông báo tiền ra.
        // Không còn nhánh nào rơi về so sánh theo ngày người dùng nhập.
        if (transaction.BankTransactedAt is not { } at)
        {
            return false;
        }

        // Một quy tắc cho mọi vế (PR #55): khoá là của ví này khi package của khoá và package của ví đều có giá trị và bằng nhau. Mỗi user có tối
        // đa một ví sống cho mỗi package (uq_financial_accounts_user_package), nên điều kiện này vừa chọn đúng vế (nguồn hay đích của một Transfer)
        // vừa loại sự kiện của ngân hàng khác (G5). Thiếu package ở bất kỳ bên nào thì không bao giờ "đã gồm" (dòng cũ không log giữ hành vi trước PR).
        if (transaction.BankPackageName is not { } package || PackageName is not { } mine || !string.Equals(package, mine, StringComparison.Ordinal))
        {
            return false;
        }

        if (!transaction.IsBankReported || (transaction.FinancialAccountId != Id && transaction.CounterAccountId != Id) || BankBalanceAsOf is not { } asOf)
        {
            return false;
        }

        if (transaction.Id == BankBalanceTransactionId)
        {
            return true;
        }

        // Thời điểm của ngân hàng, không phải ngày người dùng đã sửa (G4), so theo KHOẢNG (Greptile PR #55): ngân hàng có khi chỉ ghi ngày hoặc chỉ
        // tới phút, ai-service dựng thành 00:00:00 hoặc giây 0 giờ Việt Nam. Một quy tắc cho mọi mốc (mốc lấy số ngân hàng lẫn mốc điều chỉnh tay).
        var (start, end) = SpanOf(at);
        var (anchorStart, anchorEnd) = SpanOf(asOf);
        if (end <= anchorStart)
        {
            return true;    // hết khoảng trước khi khoảng của mốc bắt đầu: chắc chắn sớm hơn
        }

        if (start >= anchorEnd)
        {
            return false;   // bắt đầu sau khi khoảng của mốc kết thúc: chắc chắn muộn hơn
        }

        // Hai khoảng chồng nhau (cùng thời điểm, cùng phút, cùng ngày): thứ tự nhận thông báo quyết định (Quyết định 2). Bằng nhau = cùng một thông
        // báo: chính giao dịch tạo mốc, hoặc phần lãi tách ra từ nó. Dòng cũ thiếu lúc nhận ở bên nào thì không gồm (như so nghiêm trước đây).
        return transaction.BankReceivedAt is { } received && BankBalanceReceivedAt is { } anchorReceived && received <= anchorReceived;
    }

    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <summary>
    /// Khoảng thời gian một giờ ngân hàng có thể chỉ tới, theo giờ Việt Nam (không có giờ mùa hè): đúng 00:00:00 → cả ngày; giây (và phần lẻ) bằng 0 →
    /// cả phút; còn lại → một điểm. Nửa mở [start, end); một điểm có end = start + 1 tick.
    /// </summary>
    private static (DateTimeOffset Start, DateTimeOffset End) SpanOf(DateTimeOffset at)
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

    /// <summary>Lấy số ngân hàng báo trên <paramref name="transaction"/> làm số dư ví và dời mốc tới sự kiện đó. Caller đã kiểm nó là mới nhất.</summary>
    public void Adopt(Transaction transaction, long bankBalanceCents)
    {
        BalanceCents = bankBalanceCents;
        BankBalanceAsOf = transaction.BankTransactedAt ?? transaction.TransactedAt;
        BankBalanceReceivedAt = transaction.BankReceivedAt;
        BankBalanceTransactionId = transaction.Id;
    }

    /// <summary>
    /// <paramref name="transaction"/> rời ví này (chuyển sang ví khác): nếu chính nó tạo mốc thì bỏ mốc, vì số dư đang giữ thật ra là số ngân hàng báo
    /// cho một ví khác. Số dư không đổi; người dùng sửa bằng điều chỉnh tay. Mốc cũ không có id giao dịch thì không nhận ra được (giới hạn đã biết).
    /// </summary>
    public void ReleaseAnchorOf(Transaction transaction)
    {
        if (BankBalanceTransactionId == transaction.Id)
        {
            ClearBankAnchor();
        }
    }

    /// <summary>
    /// Điều chỉnh số dư tay (ultrareview PR #55, F3): số người dùng vừa đặt là sự thật tại <paramref name="at"/>, nên mọi sự kiện ngân hàng không muộn
    /// hơn nó coi như đã gồm (một nháp cũ xác nhận sau đó không được đè số này). Mốc = (at, at), một điểm, không có giao dịch tạo mốc; vị từ chỉ còn
    /// so thời điểm, với package của chính ví. Thông báo chỉ ghi ngày hay phút chồng lên lúc điều chỉnh thì lúc nhận quyết định.
    /// </summary>
    public void AnchorAtAdjustment(DateTimeOffset at)
    {
        // Mốc điều chỉnh là một ĐIỂM (Greptile PR #55): thêm một micro giây khi lúc điều chỉnh rơi đúng giây 0 (Postgres giữ tới micro giây), để
        // SpanOf không đọc nó thành cả phút hay cả ngày. Thêm chứ không bớt: điểm vẫn nằm trong đúng phút, đúng ngày của lúc điều chỉnh.
        if (at.Ticks % TimeSpan.TicksPerMinute == 0)
        {
            at = at.AddTicks(10);
        }

        BankBalanceAsOf = at;
        BankBalanceReceivedAt = at;
        BankBalanceTransactionId = null;
    }

    /// <summary>Bỏ mốc (số dư không đổi): giao dịch tạo mốc bị chuyển sang ví khác. Thông báo sau lấy số lại từ đầu.</summary>
    public void ClearBankAnchor()
    {
        BankBalanceAsOf = null;
        BankBalanceReceivedAt = null;
        BankBalanceTransactionId = null;
    }

    public User? User { get; set; }
    public ProviderConfig? ProviderConfig { get; set; }
}
