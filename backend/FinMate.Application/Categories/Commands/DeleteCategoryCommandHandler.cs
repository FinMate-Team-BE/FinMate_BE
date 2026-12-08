using FinMate.Application.Common.Exceptions;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.Categories.Commands;

public class DeleteCategoryCommandHandler : IDeleteCategoryCommandHandler
{
    private readonly ICategoryRepository _categoryRepository;
    private readonly ITransactionRepository _transactionRepository;
    private readonly ICategoryBudgetRecomputeTrigger? _recompute;
    private readonly ISystemConfigProvider? _config;

    public DeleteCategoryCommandHandler(
        ICategoryRepository categoryRepository, ITransactionRepository transactionRepository, ICategoryBudgetRecomputeTrigger? recompute = null,
        ISystemConfigProvider? config = null)
    {
        _config = config;
        _categoryRepository = categoryRepository;
        _transactionRepository = transactionRepository;
        _recompute = recompute;
    }

    public async Task HandleAsync(DeleteCategoryCommand command, CancellationToken ct = default)
    {
        var category = await _categoryRepository.GetOwnedByUserAsync(command.CategoryId, command.UserId, ct)
            ?? throw new NotFoundException("Category", command.CategoryId);

        if (await _transactionRepository.HasAnyForCategoryAsync(category.Id, ct))
        {
            throw new ConflictException(
                CategoryErrorCodes.HasTransactions,
                "Không thể xóa danh mục đang có giao dịch.");
        }

        var now = DateTimeOffset.UtcNow;
        var oldParent = category.ParentCategoryId;
        category.DeletedAt = now;
        category.ParentCategoryId = null;   // review PR #64 (P1-2): danh mục đã xoá không còn là con, để không chặn đổi cha của danh mục hệ thống
        category.UpdatedAt = now;

        await _categoryRepository.UpdateAsync(category, ct);

        // Gỡ cha là đổi cây: kỳ ngân sách đang chạy của cha cũ (của chính người này) phải tính lại (R4, P2-7). Cờ tắt thì con không cộng vào cha,
        // nên không có gì để tính (lượt soát thứ hai PR #64, F5); lúc bật cờ, job rebuild tính lại hết.
        if (await CategoryRules.HierarchyEnabledAsync(_config, ct))
        {
            CategoryRules.EnqueueParentChange(_recompute, oldParent, null, command.UserId);
        }
    }
}
