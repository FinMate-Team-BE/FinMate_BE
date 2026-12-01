using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Tests.Integration;

/// <summary>
/// Giao dịch nguồn notification chèn thẳng vào DB trong test phải mang khoá sự kiện ngân hàng như dữ liệu thật (đường thật gắn bằng
/// <c>BankEvent.Stamp</c> lúc tạo nháp), vì DB giữ CHECK <c>chk_transactions_bank_event_key</c>. Giao dịch nguồn khác thì không đổi gì.
/// Cố ý là một bước gọi tay ở từng chỗ chèn, không phải interceptor: interceptor sẽ che mất một đường production quên ghi khoá.
/// </summary>
internal static class TestBankEvent
{
    public static Transaction WithBankEventKey(this Transaction transaction, string? package = null)
    {
        if (transaction.Source == TransactionSource.Notification && transaction.BankTransactedAt is null)
        {
            transaction.BankTransactedAt = transaction.TransactedAt;
            transaction.BankReceivedAt = transaction.TransactedAt;
            transaction.BankPackageName = package;
        }

        return transaction;
    }
}
