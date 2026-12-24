namespace FinMate.Application.Common.Exceptions;

public static class BudgetErrorCodes
{
    public const string AlreadyExists = "BUDGET_CATEGORY_ALREADY_EXISTS";

    /// <summary>Chuyển hạn mức nhiều hơn phần chưa chi của ngân sách nguồn trong kỳ hiện tại.</summary>
    public const string TransferExceedsUnspent = "BUDGET_TRANSFER_EXCEEDS_UNSPENT";

    /// <summary>Chuyển hạn mức từ/vào ngân sách tổng: ngân sách tổng bao trùm mọi danh mục nên chuyển qua nó không có nghĩa.</summary>
    public const string TransferNeedsCategoryBudgets = "BUDGET_TRANSFER_NEEDS_CATEGORY_BUDGETS";

    /// <summary>Tổng hạn mức các danh mục vượt ngân sách tổng (422).</summary>
    public const string CategoryExceedsTotal = "BUDGET_CATEGORY_EXCEEDS_TOTAL";

    /// <summary>Ngân sách tổng thấp hơn tổng hạn mức các danh mục đã đặt (422).</summary>
    public const string TotalBelowCategories = "BUDGET_TOTAL_BELOW_CATEGORIES";
}
