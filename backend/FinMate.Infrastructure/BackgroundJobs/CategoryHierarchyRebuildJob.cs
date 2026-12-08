using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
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
public class CategoryHierarchyRebuildJob(
    FinMateDbContext db, CategoryBudgetRecomputeJob recompute, ISystemConfigProvider config, ILogger<CategoryHierarchyRebuildJob> logger)
{
    /// <param name="expectedEnabled">Giá trị cờ vừa lưu (lúc xếp hàng). Lượt soát thứ hai PR #64 (F2): bộ nhớ đệm cấu hình của máy chạy job có thể
    /// còn bản cũ, và tính lại theo cờ cũ là ghi đè số đúng bằng số sai. Đọc lệch thì <see cref="ISystemConfigProvider.Invalidate"/> rồi đọc lại;
    /// vẫn lệch thì BỎ QUA (log mức information, không ném lỗi; chủ dự án chốt 2026-12-08): cờ đã bị đổi thêm lần nữa, và job của lần đổi sau mang
    /// đúng giá trị sẽ làm việc này. Ném lỗi chỉ làm Hangfire thử lại vô ích rồi đánh dấu thất bại.</param>
    public async Task RunAsync(bool expectedEnabled, CancellationToken ct = default)
    {
        if (!await FlagMatchesAsync(expectedEnabled, ct))
        {
            return;
        }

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

    private async Task<bool> FlagMatchesAsync(bool expected, CancellationToken ct)
    {
        if ((await config.GetAsync(ct)).Document.Features.CategoryHierarchy == expected)
        {
            return true;
        }

        config.Invalidate();
        var current = (await config.GetAsync(ct)).Document.Features.CategoryHierarchy;
        if (current == expected)
        {
            return true;
        }

        logger.LogInformation(
            "Category hierarchy rebuild skipped: expected categoryHierarchy={Expected}, current={Current}; a later switch enqueues its own rebuild",
            expected, current);
        return false;
    }
}

/// <summary>Xếp hàng <see cref="CategoryHierarchyRebuildJob"/>. Lỗi xếp hàng chỉ ghi loại lỗi: việc lưu cấu hình đã xong.</summary>
public class HangfireCategoryHierarchyRebuildTrigger(IBackgroundJobClient jobs, ILogger<HangfireCategoryHierarchyRebuildTrigger> logger) : ICategoryHierarchyRebuildTrigger
{
    public void Enqueue(bool expectedEnabled)
    {
        try
        {
            jobs.Enqueue<CategoryHierarchyRebuildJob>(job => job.RunAsync(expectedEnabled, CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning("Could not enqueue category hierarchy rebuild ({ErrorType})", ex.GetType().Name);
        }
    }
}
