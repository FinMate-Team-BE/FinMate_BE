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
    /// <paramref name="transaction"/> (do ngân hàng báo, của ví này) đã nằm trong số dư lấy từ ngân hàng chưa: có thì xác nhận nó KHÔNG được cộng/trừ
    /// ví lần nữa. Khoản nhập tay không tính: ngân hàng không xác nhận nó. Mọi đường biến nháp thành đã xác nhận phải hỏi hàm này.
    /// </summary>
    public bool BankBalanceCovers(Transaction transaction)
        => transaction.IsBankReported && transaction.FinancialAccountId == Id && transaction.TransactedAt < BankBalanceAsOf;

    public User? User { get; set; }
    public ProviderConfig? ProviderConfig { get; set; }
}
