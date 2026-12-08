using System.Text.RegularExpressions;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentValidation;

namespace FinMate.Application.Categories;

/// <summary>Luật chung cho tạo và sửa danh mục riêng, để hai đường không lệch nhau.</summary>
public static class CategoryRules
{
    public static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    /// <summary>Trần hạn mức gợi ý: 100 tỷ đồng, cùng trần với các số tiền khác của backend.</summary>
    public const long MaxSuggestedBudgetCents = 100_000_000_000L;

    public static string? NormalizeColor(string? color) => string.IsNullOrWhiteSpace(color) ? null : color.Trim().ToUpperInvariant();

    public static IRuleBuilderOptions<T, string?> ColorRule<T>(this IRuleBuilder<T, string?> rule)
        => rule.Must(c => string.IsNullOrWhiteSpace(c) || HexColor.IsMatch(c.Trim())).WithMessage("Màu phải có dạng #RRGGBB.");

    public static IRuleBuilderOptions<T, string?> KindRule<T>(this IRuleBuilder<T, string?> rule)
        => rule.Must(k => k is null || k is Category.KindExpense or Category.KindIncome).WithMessage("Loại danh mục phải là expense hoặc income.");

    public static IRuleBuilderOptions<T, long?> SuggestedBudgetRule<T>(this IRuleBuilder<T, long?> rule)
        => rule.Must(v => v is null || (v >= 0 && v <= MaxSuggestedBudgetCents)).WithMessage("Hạn mức gợi ý phải từ 0 đến 100 tỷ đồng.");

    /// <summary>
    /// Nhóm cha phải là một danh mục HỆ THỐNG đang dùng: không lồng danh mục riêng, không dùng danh mục người khác hay danh mục đã tắt.
    /// Phase 109: cờ <c>features.categoryHierarchy</c> tắt thì không đặt được cha (P2-5); cha không được là con (R1) hay "Cho vay / Mượn" (R7).
    /// </summary>
    public static async Task<Category?> ResolveParentAsync(ICategoryRepository repository, Guid? parentId, bool hierarchyEnabled, CancellationToken ct)
    {
        if (parentId is null)
        {
            return null;
        }

        if (!hierarchyEnabled)
        {
            throw new BusinessRuleException(CategoryErrorCodes.HierarchyDisabled,
                "Danh mục cha–con đang tắt: chưa đặt được nhóm cha cho danh mục.");
        }

        var parent = await repository.GetByIdAsync(parentId.Value, ct);
        if (parent is null || !parent.IsSystem || parent.UserId is not null || !parent.IsActive)
        {
            throw new BusinessRuleException(CategoryErrorCodes.ParentInvalid, "Nhóm danh mục cha phải là một danh mục hệ thống đang dùng.");
        }

        if (parent.ParentCategoryId is not null)
        {
            throw new BusinessRuleException(CategoryErrorCodes.ParentHasParent, "Chỉ có hai cấp: danh mục được chọn làm cha đã là con của danh mục khác.");
        }

        if (parent.Slug == Category.LoanSlug)
        {
            throw new BusinessRuleException(CategoryErrorCodes.ParentProtected, "Không gắn danh mục con vào \"Cho vay / Mượn\".");
        }

        return parent;
    }

    /// <summary>R2: danh mục con cùng loại (chi tiêu / thu nhập) với nhóm cha.</summary>
    public static void EnsureSameKind(Category parent, string kind)
    {
        if (parent.Kind != kind)
        {
            throw new BusinessRuleException(CategoryErrorCodes.ParentKindMismatch, "Danh mục con phải cùng loại (chi tiêu / thu nhập) với nhóm cha.");
        }
    }

    /// <summary>
    /// R4: cha đổi thì xếp hàng tính lại kỳ ngân sách đang chạy của cha cũ và cha mới. <paramref name="ownerUserId"/> = người sở hữu danh mục
    /// (null với danh mục hệ thống). Thời điểm đổi lấy ngay lúc xếp hàng (P2-7).
    /// </summary>
    public static void EnqueueParentChange(ICategoryBudgetRecomputeTrigger? trigger, Guid? oldParent, Guid? newParent, Guid? ownerUserId)
    {
        if (trigger is not null && oldParent != newParent)
        {
            trigger.Enqueue(new[] { oldParent, newParent }.OfType<Guid>().ToList(), ownerUserId, DateTimeOffset.UtcNow);
        }
    }

    public static async Task<bool> HierarchyEnabledAsync(ISystemConfigProvider? config, CancellationToken ct)
        => config is not null && (await config.GetAsync(ct)).Document.Features.CategoryHierarchy;
}
