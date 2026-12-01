using FinMate.Domain.Entities;

namespace FinMate.Application.Transactions;

/// <summary>
/// Khoá sự kiện ngân hàng của một giao dịch (review 2026-12-01): log thông báo, thời điểm ngân hàng báo, lúc nhận, package. Nơi DUY NHẤT gán
/// <see cref="Transaction.NotificationLogId"/> và ba cột khoá (test kiến trúc giữ điều này). Thiếu một cột ở một đường là giao dịch đó rơi về
/// nhánh "dòng cũ" của vị từ <c>FinancialAccount.Covers</c> và lỗi cộng/trừ hai lần quay lại lặng lẽ.
/// </summary>
public static class BankEvent
{
    /// <summary>Nháp mới từ thông báo: gắn log và ghi khoá. <paramref name="bankTransactedAt"/> là thời điểm AI đọc được, hoặc lúc nhận.</summary>
    public static void Stamp(Transaction transaction, NotificationLog log, DateTimeOffset bankTransactedAt)
    {
        transaction.NotificationLogId = log.Id;
        transaction.BankTransactedAt = bankTransactedAt;
        transaction.BankReceivedAt = log.ReceivedAt;
        transaction.BankPackageName = log.PackageName;
    }

    /// <summary>
    /// Gộp / chuyển đổi: bên giữ lại nhận khoá của bên bị gộp khi chính nó chưa có (bên giữ lại là bản nhập tay, bên kia là thông báo). Gọi TRƯỚC khi
    /// tính số dư, để vị từ "đã gồm" thấy đúng sự kiện ngân hàng. Bên bị gộp giữ nguyên khoá của nó (đã xoá mềm, chỉ để đối chiếu).
    /// </summary>
    public static void CopyKey(Transaction from, Transaction to)
    {
        if (to.BankTransactedAt is not null || from.BankTransactedAt is null)
        {
            return;
        }

        to.BankTransactedAt = from.BankTransactedAt;
        to.BankReceivedAt = from.BankReceivedAt;
        to.BankPackageName = from.BankPackageName;
    }

    /// <summary>
    /// Gộp hai dòng mà ví đích KHÔNG bị trừ vì khoá của bên bị gộp đã nằm trong số ngân hàng (Greptile PR #55): bên giữ lại nhận đúng khoá đó, ghi
    /// đè khoá của chính nó. Nếu không, bên giữ lại mang khoá chưa gồm, và xoá hay sửa nó sau này hoàn lại một khoản chưa từng trừ.
    /// </summary>
    public static void KeepCoveredKey(Transaction covered, Transaction survivor) => UseKeyOf(covered, survivor);

    /// <summary>
    /// Vế NGUỒN của một Transfer mang khoá của thông báo TIỀN RA (Greptile PR #55), ghi đè khoá đang có: dòng được giữ lại có thể là chiều tiền vào
    /// (khoá của ngân hàng nhận), còn vế nguồn là ví chuyển đi. Không làm gì khi <paramref name="debit"/> không có khoá.
    /// </summary>
    public static void UseKeyOf(Transaction debit, Transaction transfer)
    {
        if (debit.BankTransactedAt is null)
        {
            return;
        }

        transfer.BankTransactedAt = debit.BankTransactedAt;
        transfer.BankReceivedAt = debit.BankReceivedAt;
        transfer.BankPackageName = debit.BankPackageName;
    }

    /// <summary>
    /// Bước 1 của chuyển log: <c>notification_log_id</c> là duy nhất, nên gỡ khỏi bên bị gộp (caller lưu bên đó) rồi mới <see cref="AttachLog"/>.
    /// Trả null khi không có gì để chuyển.
    /// </summary>
    public static Guid? DetachLog(Transaction loser, Transaction survivor)
    {
        if (survivor.NotificationLogId is not null || loser.NotificationLogId is not { } log)
        {
            return null;
        }

        loser.NotificationLogId = null;
        return log;
    }

    /// <summary>
    /// Cùng sự kiện ngân hàng của <paramref name="transaction"/> nhưng đặt ở ví <paramref name="accountId"/> (một bản tạm, không lưu): để ví khác hỏi
    /// <c>FinancialAccount.Covers</c> trước khi entity thật bị ghi đè.
    /// </summary>
    public static Transaction In(Transaction transaction, Guid accountId, Guid? counterAccountId = null) => new()
    {
        Id = transaction.Id,
        TransactionType = transaction.TransactionType,
        Source = transaction.Source,
        MergedSources = transaction.MergedSources,
        FinancialAccountId = accountId,
        CounterAccountId = counterAccountId,
        TransactedAt = transaction.TransactedAt,
        BankTransactedAt = transaction.BankTransactedAt,
        BankReceivedAt = transaction.BankReceivedAt,
        BankPackageName = transaction.BankPackageName,
    };

    /// <summary>Bước 2 của chuyển log, sau khi bên bị gộp đã được lưu.</summary>
    public static void AttachLog(Transaction survivor, Guid log) => survivor.NotificationLogId = log;
}
