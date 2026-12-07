using FinMate.Application.Categories;
using System.Linq.Expressions;
using FinMate.Application.Common;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Budgets;

/// <summary>
/// MỘT định nghĩa duy nhất cho "giao dịch nào tính vào <c>spent_cents</c> của một ngân sách, với dấu nào" (Phase 81, D2).
/// Dùng chung cho: backfill khi tạo ngân sách (FR-BUD-01), tính lại kỳ khi có hoàn/đảo, tổng chi đã chia sẻ của nhóm, và tính lại nhóm khi
/// xoá cứng tài khoản (FR-GRP-16). Viết dạng <see cref="Expression{TDelegate}"/> để EF dịch sang SQL, và <c>Compile()</c> được để xét các
/// giao dịch đang sửa trong bộ nhớ (chưa lưu) theo ĐÚNG cùng điều kiện — hai bản viết tay sẽ lệch nhau.
/// </summary>
public static class BudgetSpendScope
{
    /// <summary>
    /// Có tham gia tổng chi không: đã xác nhận, không phải cho vay/mượn, và là khoản chi chưa bị đảo hoặc một khoản hoàn. Đảo (reversal)
    /// không có tác động riêng; khoản gốc của nó đã bị loại nhờ <c>IsReversed</c>, nên cả cặp ròng bằng 0 (BR-RF-08).
    /// </summary>
    public static readonly Expression<Func<Transaction, bool>> Counts = Predicates.And(
        LoanExclusion.NotLoan,
        t => t.Status == TransactionStatus.Confirmed
            && ((t.TransactionType == TransactionType.Debit && !t.IsReversed)
                || (t.TransactionType == TransactionType.Credit && t.Relation == TransactionRelation.Refund)));

    /// <summary>Số có dấu: chi +, hoàn −. Chỉ có nghĩa với giao dịch đã qua <see cref="Counts"/>.</summary>
    public static readonly Expression<Func<Transaction, long>> Signed = t =>
        t.TransactionType == TransactionType.Debit ? t.AmountCents : -t.AmountCents;

    private static readonly Func<Transaction, bool> CountsCompiled = Counts.Compile();
    private static readonly Func<Transaction, long> SignedCompiled = Signed.Compile();

    /// <summary>Ngân sách cá nhân: mọi giao dịch của user (kể cả đã chia sẻ vào nhóm). <paramref name="categoryId"/> null = ngân sách tổng.</summary>
    public static Expression<Func<Transaction, bool>> Personal(Guid userId, Guid? categoryId, DateTimeOffset from, DateTimeOffset to)
        => categoryId is { } id
            ? t => t.UserId == userId && t.CategoryId == id && t.TransactedAt >= from && t.TransactedAt < to
            : t => t.UserId == userId && t.TransactedAt >= from && t.TransactedAt < to;

    /// <summary>
    /// Phase 109: ngân sách cá nhân theo một danh mục cùng các con của nó (<see cref="Categories.ICategoryScope.ExpandAsync"/>). Một id thì
    /// đúng biểu thức của <see cref="Personal(Guid, Guid?, DateTimeOffset, DateTimeOffset)"/>, nên khi cờ tắt SQL không đổi.
    /// </summary>
    public static Expression<Func<Transaction, bool>> PersonalIn(Guid userId, IReadOnlyCollection<Guid> categoryIds, DateTimeOffset from, DateTimeOffset to)
        => categoryIds.Count == 1
            ? Personal(userId, categoryIds.First(), from, to)
            : t => t.UserId == userId && t.CategoryId != null && categoryIds.Contains(t.CategoryId.Value) && t.TransactedAt >= from && t.TransactedAt < to;

    /// <summary>
    /// Ngân sách nhóm: khoản đã chia sẻ vào nhóm. Danh mục nhóm thắng danh mục hệ thống; ngân sách theo danh mục hệ thống chỉ đếm khoản
    /// chưa được phân loại lại bằng danh mục nhóm. Cả hai null = ngân sách tổng của nhóm.
    /// </summary>
    public static Expression<Func<Transaction, bool>> Group(Guid groupId, Guid? systemCategoryId, Guid? groupCategoryId, DateTimeOffset from, DateTimeOffset to)
    {
        if (groupCategoryId is { } groupCategory)
        {
            return t => t.GroupId == groupId && t.GroupCategoryId == groupCategory && t.TransactedAt >= from && t.TransactedAt < to;
        }

        if (systemCategoryId is { } systemCategory)
        {
            return t => t.GroupId == groupId && t.GroupCategoryId == null && t.CategoryId == systemCategory && t.TransactedAt >= from && t.TransactedAt < to;
        }

        return t => t.GroupId == groupId && t.TransactedAt >= from && t.TransactedAt < to;
    }

    /// <summary>
    /// Khoản chi từ QUỸ nhóm (Phase 85, BR-FUND-10, D13) khớp đúng phạm vi ngân sách nhóm, theo CÙNG luật với <see cref="Group"/>: danh mục nhóm
    /// thắng, ngân sách theo danh mục hệ thống chỉ đếm dòng chưa có danh mục nhóm, cả hai null là ngân sách tổng. Chỉ dòng chi chưa xoá.
    /// Hai biểu thức phải đi cùng nhau: test bảng chạy cùng bộ ca qua cả hai.
    /// </summary>
    public static Expression<Func<GroupFundEntry, bool>> GroupFund(Guid groupId, Guid? systemCategoryId, Guid? groupCategoryId, DateTimeOffset from, DateTimeOffset to)
    {
        if (groupCategoryId is { } groupCategory)
        {
            return e => e.GroupId == groupId && e.Kind == GroupFundEntryKind.Expense && e.DeletedAt == null
                && e.GroupCategoryId == groupCategory && e.TransactedAt >= from && e.TransactedAt < to;
        }

        if (systemCategoryId is { } systemCategory)
        {
            return e => e.GroupId == groupId && e.Kind == GroupFundEntryKind.Expense && e.DeletedAt == null
                && e.GroupCategoryId == null && e.CategoryId == systemCategory && e.TransactedAt >= from && e.TransactedAt < to;
        }

        return e => e.GroupId == groupId && e.Kind == GroupFundEntryKind.Expense && e.DeletedAt == null && e.TransactedAt >= from && e.TransactedAt < to;
    }

    /// <summary>Hóa đơn chia của nhóm khớp phạm vi ngân sách nhóm, cùng luật danh mục như <see cref="GroupFund"/>. Tính toàn bộ số tiền hóa đơn.</summary>
    public static Expression<Func<GroupBill, bool>> GroupBillScope(Guid groupId, Guid? systemCategoryId, Guid? groupCategoryId, DateTimeOffset from, DateTimeOffset to)
    {
        if (groupCategoryId is { } groupCategory)
        {
            return b => b.GroupId == groupId && b.GroupCategoryId == groupCategory && b.OccurredAt >= from && b.OccurredAt < to;
        }

        if (systemCategoryId is { } systemCategory)
        {
            return b => b.GroupId == groupId && b.GroupCategoryId == null && b.CategoryId == systemCategory && b.OccurredAt >= from && b.OccurredAt < to;
        }

        return b => b.GroupId == groupId && b.OccurredAt >= from && b.OccurredAt < to;
    }

    public static long ContributionOf(GroupBill bill, Expression<Func<GroupBill, bool>> scope)
        => scope.Compile()(bill) ? bill.AmountCents : 0;

    /// <summary>Các phần của chi tiêu nhóm cho một phạm vi ngân sách: giao dịch cá nhân đã chia sẻ, khoản chi từ quỹ và hóa đơn chia.</summary>
    public static GroupSpendScope GroupAll(Guid groupId, Guid? systemCategoryId, Guid? groupCategoryId, DateTimeOffset from, DateTimeOffset to)
        => new(Group(groupId, systemCategoryId, groupCategoryId, from, to), GroupFund(groupId, systemCategoryId, groupCategoryId, from, to),
            GroupBillScope(groupId, systemCategoryId, groupCategoryId, from, to));

    /// <summary>
    /// Phase 109: như <see cref="GroupAll"/> với ngân sách theo một danh mục hệ thống cùng các con của nó. Một id thì đúng các biểu thức cũ,
    /// nên khi cờ tắt SQL không đổi. Danh mục nhóm vẫn phẳng (R9): luật "danh mục nhóm thắng" giữ nguyên.
    /// </summary>
    public static GroupSpendScope GroupAllIn(Guid groupId, IReadOnlyCollection<Guid> systemCategoryIds, DateTimeOffset from, DateTimeOffset to)
    {
        if (systemCategoryIds.Count == 1)
        {
            return GroupAll(groupId, systemCategoryIds.First(), null, from, to);
        }

        return new(
            t => t.GroupId == groupId && t.GroupCategoryId == null && t.CategoryId != null && systemCategoryIds.Contains(t.CategoryId.Value)
                && t.TransactedAt >= from && t.TransactedAt < to,
            e => e.GroupId == groupId && e.Kind == GroupFundEntryKind.Expense && e.DeletedAt == null && e.GroupCategoryId == null
                && e.CategoryId != null && systemCategoryIds.Contains(e.CategoryId.Value) && e.TransactedAt >= from && e.TransactedAt < to,
            b => b.GroupId == groupId && b.GroupCategoryId == null && b.CategoryId != null && systemCategoryIds.Contains(b.CategoryId.Value)
                && b.OccurredAt >= from && b.OccurredAt < to);
    }

    /// <summary>
    /// Phase 109: phạm vi chi của MỘT ngân sách cá nhân — danh mục của nó cùng các con (<see cref="ICategoryScope"/>). Mọi chỗ tính lại hay
    /// backfill kỳ ngân sách cá nhân đi qua đây. <paramref name="categoryScope"/> null hoặc cờ tắt = đúng <see cref="Personal(Guid, Guid?, DateTimeOffset, DateTimeOffset)"/>.
    /// </summary>
    public static async Task<Expression<Func<Transaction, bool>>> PersonalForBudgetAsync(
        ICategoryScope? categoryScope, Guid userId, Guid? categoryId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
        => categoryId is { } id && categoryScope is not null
            ? PersonalIn(userId, await categoryScope.ExpandAsync(userId, id, ct), from, to)
            : Personal(userId, categoryId, from, to);

    /// <summary>Như <see cref="PersonalForBudgetAsync"/> cho ngân sách nhóm. Danh mục nhóm vẫn phẳng (R9); con riêng của mọi thành viên được tính.</summary>
    public static async Task<GroupSpendScope> GroupForBudgetAsync(
        ICategoryScope? categoryScope, Guid groupId, Guid? systemCategoryId, Guid? groupCategoryId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
        => groupCategoryId is null && systemCategoryId is { } id && categoryScope is not null
            ? GroupAllIn(groupId, await categoryScope.ExpandAsync(null, id, ct), from, to)
            : GroupAll(groupId, systemCategoryId, groupCategoryId, from, to);

    /// <summary>Phần của MỘT dòng quỹ (đang ở trong bộ nhớ) vào một phạm vi: số tiền chi nếu khớp, ngược lại 0.</summary>
    public static long ContributionOf(GroupFundEntry entry, Expression<Func<GroupFundEntry, bool>> scope)
        => scope.Compile()(entry) ? entry.AmountCents : 0;

    /// <summary>Phần đóng góp có dấu của MỘT giao dịch (đang ở trong bộ nhớ) vào một phạm vi; 0 nếu nó không thuộc phạm vi hoặc không được tính.</summary>
    public static long ContributionOf(Transaction transaction, Expression<Func<Transaction, bool>> scope)
        => transaction.DeletedAt is null && CountsCompiled(transaction) && scope.Compile()(transaction) ? SignedCompiled(transaction) : 0;
}

/// <summary>Phạm vi một ngân sách nhóm trên hai nguồn chi (Phase 85, D13).</summary>
public sealed record GroupSpendScope(Expression<Func<Transaction, bool>> Shared, Expression<Func<GroupFundEntry, bool>> Fund, Expression<Func<GroupBill, bool>>? Bill = null);
