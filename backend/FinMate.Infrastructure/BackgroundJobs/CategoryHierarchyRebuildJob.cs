using FinMate.Application.Categories;
using FinMate.Infrastructure.Persistence;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Phase 109 (P2-4): chạy khi bật HOẶC tắt <c>features.categoryHierarchy</c> (xem <c>SystemConfigService</c>). Tính lại mọi kỳ ngân sách đang
/// chạy của các cha có con, cho mọi người (cá nhân và nhóm), theo đúng cờ mới: bật thì con cộng vào cha, tắt thì trả về như trước.
/// Dùng lại <see cref="CategoryBudgetRecomputeJob"/> nên cùng một đường tính và cùng thứ tự lưu–báo. Chạy lại an toàn (tính lại, không cộng dồn).
/// Thủ tục vận hành: <c>docs/ops-runbook.md</c>, mục "Bật/tắt categoryHierarchy".
/// </summary>
public class CategoryHierarchyRebuildJob(FinMateDbContext db, CategoryBudgetRecomputeJob recompute, ILogger<CategoryHierarchyRebuildJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        var parents = await db.Categories
            .Where(c => c.ParentCategoryId != null)
            .Select(c => c.ParentCategoryId!.Value)
            .Distinct()
            .ToArrayAsync(ct);

        if (parents.Length == 0)
        {
            logger.LogInformation("Category hierarchy rebuild: no parent categories, nothing to recompute");
            return;
        }

        await recompute.RunAsync(parents, null, DateTimeOffset.UtcNow, ct);
        logger.LogInformation("Category hierarchy rebuild finished for {ParentCount} parent categories", parents.Length);
    }
}

/// <summary>Xếp hàng <see cref="CategoryHierarchyRebuildJob"/>. Lỗi xếp hàng chỉ ghi loại lỗi: việc lưu cấu hình đã xong.</summary>
public class HangfireCategoryHierarchyRebuildTrigger(IBackgroundJobClient jobs, ILogger<HangfireCategoryHierarchyRebuildTrigger> logger) : ICategoryHierarchyRebuildTrigger
{
    public void Enqueue()
    {
        try
        {
            jobs.Enqueue<CategoryHierarchyRebuildJob>(job => job.RunAsync(CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning("Could not enqueue category hierarchy rebuild ({ErrorType})", ex.GetType().Name);
        }
    }
}
