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
    /// (Quyết định 1). Hỏi tại thời điểm thao tác, không phải lúc xác nhận. Chỉ vế nguồn: vế đích của một Transfer không bao giờ "đã gồm" (giới hạn đã
    /// biết). Nhập tay không bao giờ "đã gồm": ngân hàng không xác nhận nó.
    /// </summary>
    public bool Covers(Transaction transaction)
    {
        if (!transaction.IsBankReported || transaction.FinancialAccountId != Id || BankBalanceAsOf is not { } asOf)
        {
            return false;
        }

        // Transfer: vế nguồn chỉ "do ngân hàng báo" khi đã nhận khoá của thông báo tiền ra (BankEvent.UseKeyOf). Không có khoá nghĩa là chỉ thông báo
        // tiền vào (của ví đích) được gộp, hoặc chưa có thông báo nào: không được rơi về so sánh theo ngày (Greptile PR #55).
        if (transaction.TransactionType == TransactionType.Transfer && transaction.BankTransactedAt is null)
        {
            return false;
        }

        // G5: số dư của ngân hàng này không thể gồm sự kiện ngân hàng khác báo. Thiếu một bên thì không loại (dòng cũ giữ hành vi cũ).
        if (transaction.BankPackageName is { } package && PackageName is { } mine && !string.Equals(package, mine, StringComparison.Ordinal))
        {
            return false;
        }

        if (transaction.Id == BankBalanceTransactionId)
        {
            return true;
        }

        // Thời điểm của ngân hàng, không phải ngày người dùng đã sửa (G4); dòng cũ không có khoá thì dùng ngày hiện có như trước.
        var at = transaction.BankTransactedAt ?? transaction.TransactedAt;
        if (transaction.BankReceivedAt is { } received && BankBalanceReceivedAt is { } anchorReceived)
        {
            // So theo cặp (Quyết định 2). Bằng nhau = cùng một thông báo: chính giao dịch tạo mốc, hoặc phần lãi tách ra từ nó.
            return at < asOf || (at == asOf && received <= anchorReceived);
        }

        return at < asOf;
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

    /// <summary>Bỏ mốc (số dư không đổi): điều chỉnh tay, hoặc giao dịch tạo mốc bị chuyển sang ví khác. Thông báo sau lấy số lại từ đầu.</summary>
    public void ClearBankAnchor()
    {
        BankBalanceAsOf = null;
        BankBalanceReceivedAt = null;
        BankBalanceTransactionId = null;
    }

    public User? User { get; set; }
    public ProviderConfig? ProviderConfig { get; set; }
}
