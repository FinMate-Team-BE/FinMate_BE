using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Tests.Integration;

/// <summary>
/// Giao dịch nguồn notification chèn thẳng vào DB trong test phải mang khoá sự kiện ngân hàng như dữ liệu thật, vì DB giữ CHECK
/// <c>chk_transactions_bank_event_key</c>. Cố ý là một bước gọi tay ở từng chỗ chèn, không phải interceptor: interceptor sẽ che mất một đường
/// production quên ghi khoá. Giao dịch nguồn khác thì không đổi gì.
/// </summary>
internal static class TestBankEvent
{
    /// <summary>Như <c>BankEvent.Stamp</c>: thời điểm ngân hàng = lúc nhận = <c>TransactedAt</c>, package = package của ví (ví được chọn theo package).</summary>
    public static Transaction WithBankEventKey(this Transaction transaction, DbContext db)
        => Stamp(transaction, db.Set<FinancialAccount>().IgnoreQueryFilters().Where(a => a.Id == transaction.FinancialAccountId).Select(a => a.PackageName).SingleOrDefault());

    /// <summary>
    /// Dòng notification CŨ không có log: migration <c>RequireBankEventKeyOnNotifications</c> chỉ điền thời điểm, không điền package. Vị từ
    /// "đã gồm" không bao giờ nhận nó (một quy tắc, PR #55).
    /// </summary>
    public static Transaction WithLegacyBankEventKey(this Transaction transaction)
    {
        if (transaction.Source == TransactionSource.Notification && transaction.BankTransactedAt is null)
        {
            transaction.BankTransactedAt = transaction.TransactedAt;
        }

        return transaction;
    }

    private static Transaction Stamp(Transaction transaction, string? package)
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
