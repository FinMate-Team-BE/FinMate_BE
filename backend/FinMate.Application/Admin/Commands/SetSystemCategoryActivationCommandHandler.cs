using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;

namespace FinMate.Application.Admin.Commands;

public class SetSystemCategoryActivationCommandHandler : ISetSystemCategoryActivationCommandHandler
{
    private readonly ICategoryRepository _categoryRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly IAiCategorySyncService _aiCategorySync;
    private readonly ISystemConfigProvider? _config;

    public SetSystemCategoryActivationCommandHandler(
        ICategoryRepository categoryRepository,
        IAuditLogService auditLogService,
        IAiCategorySyncService aiCategorySync,
        ISystemConfigProvider? config = null)
    {
        _config = config;
        _categoryRepository = categoryRepository;
        _auditLogService = auditLogService;
        _aiCategorySync = aiCategorySync;
    }

    public async Task<AdminCategoryDto> HandleAsync(
        SetSystemCategoryActivationCommand command, CancellationToken ct = default)
    {
        var category = await _categoryRepository.GetByIdAsync(command.CategoryId, ct);
        if (category is null || category.UserId is not null)
        {
            throw new NotFoundException("SystemCategory", command.CategoryId);
        }

        if (category.IsActive == command.IsActive)
        {
            return AdminMapper.ToDto(category);
        }

        // is_active chứ không phải deleted_at: Category có global query filter trên deleted_at,
        // nên soft delete sẽ kéo chi tiêu CŨ của danh mục này ra khỏi category-breakdown (báo
        // cáo đi qua navigation Transaction.Category). Tắt = ngừng cho chọn mới, lịch sử giữ nguyên.
        category.IsActive = command.IsActive;
        category.UpdatedAt = DateTimeOffset.UtcNow;
        await _categoryRepository.UpdateAsync(category, ct);

        // Phase 109 (R6): tắt cha thì tắt luôn các con (con của một danh mục không còn cho chọn thì cũng không chọn được). Bật lại cha
        // KHÔNG tự bật con: admin bật từng con. Cờ tắt = như cũ.
        if (!command.IsActive && await Categories.CategoryRules.HierarchyEnabledAsync(_config, ct))
        {
            foreach (var child in (await _categoryRepository.GetSystemListAsync(true, ct)).Where(c => c.ParentCategoryId == category.Id && c.IsActive))
            {
                child.IsActive = false;
                child.UpdatedAt = category.UpdatedAt;
                await _categoryRepository.UpdateAsync(child, ct);

                // Review PR #64 (R6): mỗi con bị tắt theo cha có một dòng audit riêng, cùng sự kiện với cha, để biết con nào đã ngừng và vì cha nào.
                await _auditLogService.LogAsync(
                    command.Channel == AuditChannel.Ops ? AuditEvents.OpsCatalogCategoryActivationChanged : AuditEvents.AdminCategoryActivationChanged,
                    command.AdminId,
                    command.IpAddress,
                    new { child.Id, child.Slug, child.IsActive, CascadeFromCategoryId = category.Id },
                    ct);
            }
        }

        await _auditLogService.LogAsync(
            command.Channel == AuditChannel.Ops ? AuditEvents.OpsCatalogCategoryActivationChanged : AuditEvents.AdminCategoryActivationChanged,
            command.AdminId,
            command.IpAddress,
            new { category.Id, category.Slug, category.IsActive },
            ct);

        // Tắt/bật phải sang AI Service để nó ngừng (hoặc tiếp tục) nhận danh mục này cho dữ liệu mới; thất bại thì job định kỳ kéo lại.
        await _aiCategorySync.TrySyncAsync(
            command.AdminId, $"Admin {(category.IsActive ? "bật" : "tắt")} danh mục hệ thống '{category.Slug}'", ct);

        return AdminMapper.ToDto(category);
    }
}
