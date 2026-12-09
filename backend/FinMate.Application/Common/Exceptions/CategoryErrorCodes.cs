namespace FinMate.Application.Common.Exceptions;

public static class CategoryErrorCodes
{
    public const string SlugDuplicate = "CATEGORY_SLUG_DUPLICATE";
    public const string HasTransactions = "CATEGORY_HAS_TRANSACTIONS";
    public const string CannotHide = "CATEGORY_CANNOT_HIDE";
    public const string ParentInvalid = "CATEGORY_PARENT_INVALID";

    // Phase 109: luật cây danh mục cho danh mục riêng (R1, R2, R5, R7; lỗi P2-5).
    public const string HierarchyDisabled = "CATEGORY_HIERARCHY_DISABLED";
    public const string ParentKindMismatch = "CATEGORY_PARENT_KIND_MISMATCH";
    public const string ParentHasParent = "CATEGORY_PARENT_HAS_PARENT";
    public const string ParentProtected = "CATEGORY_PARENT_PROTECTED";
    /// <summary>Trigger DB <c>trg_categories_hierarchy_guard</c> chặn (23514) mà lớp ứng dụng chưa bắt: luôn 422, không bao giờ 500 (review PR #64, P2-1).</summary>
    public const string HierarchyInvalid = "CATEGORY_HIERARCHY_INVALID";
}
