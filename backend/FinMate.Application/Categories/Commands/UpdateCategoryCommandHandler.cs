using FinMate.Domain.Entities;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FluentValidation;

namespace FinMate.Application.Categories.Commands;

public class UpdateCategoryCommandHandler : IUpdateCategoryCommandHandler
{
    private readonly ICategoryRepository _categoryRepository;
    private readonly IValidator<UpdateCategoryCommand> _validator;

    private readonly ISystemConfigProvider? _config;

    private readonly ICategoryBudgetRecomputeTrigger? _recompute;

    public UpdateCategoryCommandHandler(
        ICategoryRepository categoryRepository, IValidator<UpdateCategoryCommand> validator, ISystemConfigProvider? config = null, ICategoryBudgetRecomputeTrigger? recompute = null)
    {
        _recompute = recompute;
        _config = config;
        _categoryRepository = categoryRepository;
        _validator = validator;
    }

    public async Task<CategoryDto> HandleAsync(UpdateCategoryCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        // GetOwnedByUserAsync chỉ trả category do chính user tạo — system category (UserId=null)
        // và category của user khác đều trả null ở đây, ném NotFound thay vì Forbidden để không
        // lộ sự tồn tại của resource không thuộc về mình (đúng AGENTS.md §6.2 cross-user isolation).
        var category = await _categoryRepository.GetOwnedByUserAsync(command.CategoryId, command.UserId, ct)
            ?? throw new NotFoundException("Category", command.CategoryId);

        category.Name = command.Name.Trim();
        category.IconName = command.IconName;

        // Trường mới: null = giữ nguyên (xem UpdateCategoryCommand); Guid.Empty / 0 = bỏ nhóm cha / hạn mức.
        if (command.Color is not null)
        {
            category.Color = CategoryRules.NormalizeColor(command.Color);
        }

        if (command.Kind is not null)
        {
            category.Kind = command.Kind;
        }

        var hierarchy = await CategoryRules.HierarchyEnabledAsync(_config, ct);
        var oldParent = category.ParentCategoryId;
        if (command.ParentCategoryId is { } parentId)
        {
            category.ParentCategoryId = parentId == Guid.Empty ? null : (await CategoryRules.ResolveParentAsync(_categoryRepository, parentId, hierarchy, ct))!.Id;
        }

        // R2: loại mới hoặc cha mới vẫn phải khớp loại của cha. Cờ tắt thì như trước (không đặt được cha mới; dữ liệu cũ không bị chặn).
        if (hierarchy && category.ParentCategoryId is { } currentParent && (command.Kind is not null || command.ParentCategoryId is not null)
            && await _categoryRepository.GetByIdAsync(currentParent, ct) is { } parent)
        {
            CategoryRules.EnsureSameKind(parent, category.Kind);
        }

        if (command.SuggestedBudgetCents is { } budget)
        {
            category.SuggestedBudgetCents = budget == 0 ? null : budget;
        }

        if (command.IsFavorite is { } favorite)
        {
            category.IsFavorite = favorite;
        }

        category.UpdatedAt = DateTimeOffset.UtcNow;

        await _categoryRepository.UpdateAsync(category, ct);
        if (hierarchy)
        {
            CategoryRules.EnqueueParentChange(_recompute, oldParent, category.ParentCategoryId);
        }

        return CategoryDto.From(category);
    }
}
