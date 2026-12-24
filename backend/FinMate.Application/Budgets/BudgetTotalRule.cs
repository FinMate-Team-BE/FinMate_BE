using System.Globalization;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Budgets;

/// <summary>
/// Ngân sách tổng là trần của cả tháng, nên tổng hạn mức các danh mục không được vượt nó (chỉ khi người dùng có ngân sách tổng).
/// Phần danh mục chưa lấp đầy là "chưa phân bổ", hợp lệ. Chỉ ngân sách cá nhân theo tháng.
/// </summary>
public static class BudgetTotalRule
{
    /// <summary>Thêm hoặc sửa hạn mức một danh mục. Hạ hoặc giữ nguyên luôn được phép để dữ liệu cũ đã vượt vẫn sửa giảm được.</summary>
    public static void EnsureCategoryFits(IEnumerable<Budget> all, Guid? excludeBudgetId, long newLimit, long? oldLimit = null)
    {
        if (oldLimit is { } old && newLimit <= old) return;
        var mine = Personal(all).ToList();
        var total = mine.FirstOrDefault(b => b.CategoryId is null);
        if (total is null) return;

        var others = mine.Where(b => b.CategoryId is not null && b.Id != excludeBudgetId).Sum(b => b.LimitCents);
        if (others + newLimit <= total.LimitCents) return;

        var room = Math.Max(0, total.LimitCents - others);
        throw new BusinessRuleException(
            BudgetErrorCodes.CategoryExceedsTotal,
            $"Tổng hạn mức các danh mục không được vượt ngân sách tổng {Money(total.LimitCents)}. Danh mục này tối đa {Money(room)}.");
    }

    /// <summary>Đặt hoặc hạ ngân sách tổng xuống dưới tổng các danh mục đã đặt thì chặn. Nâng lên luôn được phép.</summary>
    public static void EnsureTotalCovers(IEnumerable<Budget> all, long newLimit, long? oldLimit = null)
    {
        if (oldLimit is { } old && newLimit >= old) return;
        var categories = Personal(all).Where(b => b.CategoryId is not null).Sum(b => b.LimitCents);
        if (newLimit >= categories) return;

        throw new BusinessRuleException(
            BudgetErrorCodes.TotalBelowCategories,
            $"Ngân sách tổng không được thấp hơn tổng hạn mức các danh mục đã đặt ({Money(categories)}).");
    }

    private static IEnumerable<Budget> Personal(IEnumerable<Budget> all)
        => all.Where(b => b.GroupId is null && b.DeletedAt is null && b.PeriodType == BudgetPeriodType.Monthly);

    // InvariantGlobalization: không có culture vi-VN, nên tự đổi dấu phân cách nghìn.
    private static string Money(long vnd) => vnd.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.') + " ₫";
}
