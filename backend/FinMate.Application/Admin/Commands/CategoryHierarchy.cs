using FinMate.Application.Catalog;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;

namespace FinMate.Application.Admin.Commands;

/// <summary>
/// Luật cây danh mục hệ thống do admin dựng: một cấp (cha → con), con cùng loại (chi/thu) với cha, cha là danh mục hệ thống.
/// Một chỗ duy nhất để tạo và sửa cùng gọi, không lặp luật ở hai handler.
/// </summary>
internal static class CategoryHierarchy
{
    /// <summary>"Cho vay / Mượn" có luật riêng (tự quản lý bởi sổ vay và bị loại khỏi chi/thu theo slug), chưa cho gắn con vào.</summary>
    /// <param name="hierarchyEnabled"><c>features.categoryHierarchy</c> (Phase 108): tắt thì không đặt được danh mục cha; gỡ cha vẫn được. Loại chỉ đặt lúc tạo.</param>
    public static async Task ApplyAsync(
        ICategoryRepository repository, Category category, Guid? parentId, bool clearParent, string? kind, bool hierarchyEnabled, CancellationToken ct)
    {
        // Danh mục code gọi theo slug (income, loan, other) không đổi loại hay nhóm cha ở BẤT KỲ kênh nào (admin lẫn ops), vì luồng tiền phụ thuộc vào chúng.
        if (category.Id != Guid.Empty && category.UserId is null && ProtectedCategories.IsProtected(category.Slug)
            && ((kind is not null && kind != category.Kind) || parentId is not null || clearParent))
        {
            throw new BusinessRuleException(ProtectedCategories.ErrorCode, $"Danh mục '{category.Slug}' được hệ thống dùng trực tiếp nên không đổi loại hay nhóm cha.");
        }

        // Review PR #62 P2-4: "có phải thu nhập" đọc Kind (Category.IsIncome), nên đổi loại một danh mục hệ thống đã có làm nó thành thu nhập/chi tiêu ở mẫu huấn luyện,
        // bộ nhớ hóa đơn, đồng bộ AI… cho MỌI người dùng. Như trước PR #62: loại của danh mục hệ thống không đổi được ở kênh nào; gửi lại đúng loại hiện tại thì không sao.
        if (category.Id != Guid.Empty && category.UserId is null && kind is not null && kind != category.Kind)
        {
            throw new BusinessRuleException(
                AdminErrorCodes.ImmutableField, $"Không đổi được loại của danh mục hệ thống '{category.Slug}'. Tạo danh mục mới đúng loại và tắt danh mục cũ.");
        }

        if (parentId is { } newParent && newParent != category.ParentCategoryId && !hierarchyEnabled)
        {
            throw new BusinessRuleException(
                AdminErrorCodes.CategoryHierarchyDisabled,
                "Danh mục cha–con đang tắt (features.categoryHierarchy): danh mục con chưa được cộng vào nhóm cha ở ngân sách, kế hoạch, dự báo và báo cáo.");
        }

        if (kind is not null)
        {
            if (kind is not (Category.KindExpense or Category.KindIncome))
            {
                throw Invalid("Loại danh mục chỉ là chi tiêu (expense) hoặc thu nhập (income).");
            }

            category.Kind = kind;
        }

        if (clearParent)
        {
            category.ParentCategoryId = null;
        }
        else if (parentId is { } id)
        {
            var parent = await repository.GetByIdAsync(id, ct);
            if (parent is null || parent.UserId is not null || !parent.IsSystem)
            {
                throw Invalid("Nhóm cha phải là một danh mục hệ thống có sẵn.");
            }

            if (parent.Id == category.Id)
            {
                throw Invalid("Một danh mục không thể là cha của chính nó.");
            }

            if (parent.ParentCategoryId is not null)
            {
                throw Invalid("Chỉ có hai cấp: cha và con. Danh mục được chọn làm cha đã là con của danh mục khác.");
            }

            if (parent.Slug == Category.LoanSlug)
            {
                throw Invalid("Chưa gắn danh mục con vào \"Cho vay / Mượn\": sổ vay tự quản lý nhóm này.");
            }

            if (kind is null && category.Id == Guid.Empty)
            {
                category.Kind = parent.Kind; // tạo con mà không nói loại: theo cha
            }

            category.ParentCategoryId = parent.Id;
        }

        if (category.ParentCategoryId is { } pid)
        {
            var parent = await repository.GetByIdAsync(pid, ct);
            if (parent is not null && parent.Kind != category.Kind)
            {
                throw Invalid("Danh mục con phải cùng loại (chi tiêu / thu nhập) với nhóm cha.");
            }

            if (category.Id != Guid.Empty && await repository.HasAnyChildAsync(category.Id, ct))
            {
                throw Invalid("Danh mục này đang có danh mục con nên không thể trở thành con của nhóm khác (chỉ hai cấp).");
            }
        }

    }

    private static BusinessRuleException Invalid(string message) => new(AdminErrorCodes.SystemCategoryHierarchyInvalid, message);
}
