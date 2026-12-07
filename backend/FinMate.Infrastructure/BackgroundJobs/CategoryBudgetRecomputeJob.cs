using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Infrastructure.Persistence;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Phase 109 (R4): tính lại kỳ ngân sách ĐANG CHẠY của các danh mục vừa đổi con (cha cũ và cha mới), cho mọi user và mọi nhóm có ngân sách ở đó.
/// Đi qua đúng <see cref="IBudgetPeriodService.RecomputeAsync"/> và <see cref="IGroupLedger"/>, nên phạm vi con–cha là của <see cref="ICategoryScope"/>
/// (đọc DB lúc job chạy, sau khi thay đổi đã lưu). Không gửi cảnh báo: <c>BudgetAlertJob</c> quét mỗi giờ. Chạy lại vẫn đúng (tính lại, không cộng dồn).
/// </summary>
public class CategoryBudgetRecomputeJob(FinMateDbContext db, IBudgetPeriodService periods, IGroupLedger ledger)
{
    public async Task RunAsync(Guid[] categoryIds, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var budgets = await db.Budgets
            .Where(b => b.CategoryId != null && categoryIds.Contains(b.CategoryId.Value) && b.GroupCategoryId == null)
            .Select(b => new { b.UserId, b.GroupId, CategoryId = b.CategoryId!.Value })
            .Distinct()
            .ToListAsync(ct);

        foreach (var budget in budgets)
        {
            if (budget.UserId is { } userId)
            {
                await periods.RecomputeAsync(userId, [], [(budget.CategoryId, now)], ct);
            }
            else if (budget.GroupId is { } groupId)
            {
                await ledger.RecomputeAsync([], [new GroupScopeTouch(groupId, budget.CategoryId, null, now)], ct);
            }
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Xếp hàng <see cref="CategoryBudgetRecomputeJob"/>. Lỗi xếp hàng chỉ ghi loại lỗi: thay đổi danh mục đã lưu không bị hỏng.</summary>
public class HangfireCategoryBudgetRecomputeTrigger(IBackgroundJobClient jobs, ILogger<HangfireCategoryBudgetRecomputeTrigger> logger) : ICategoryBudgetRecomputeTrigger
{
    public void Enqueue(IReadOnlyCollection<Guid> categoryIds)
    {
        if (categoryIds.Count == 0)
        {
            return;
        }

        try
        {
            var ids = categoryIds.ToArray();
            jobs.Enqueue<CategoryBudgetRecomputeJob>(job => job.RunAsync(ids, CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning("Could not enqueue category budget recompute ({ErrorType})", ex.GetType().Name);
        }
    }
}
