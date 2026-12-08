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
/// (đọc DB lúc job chạy, sau khi thay đổi đã lưu). Gửi cảnh báo của từng người/nhóm SAU khi lưu (như BudgetAlertJob). Chạy lại vẫn đúng (tính lại, không cộng dồn).
/// </summary>
public class CategoryBudgetRecomputeJob(FinMateDbContext db, IBudgetPeriodService periods, IGroupLedger ledger, IBudgetAlertNotifier notifier)
{
    /// <param name="categoryIds">Các danh mục cha bị ảnh hưởng.</param>
    /// <param name="onlyUserId">Null = mọi người có ngân sách ở các cha này (danh mục hệ thống); có giá trị = chỉ người đó (danh mục riêng).</param>
    /// <param name="asOf">Thời điểm đổi (lúc xếp hàng). Tháng của nó là tháng được tính lại, dù job chạy ở tháng sau.</param>
    public async Task RunAsync(Guid[] categoryIds, Guid? onlyUserId, DateTimeOffset asOf, CancellationToken ct = default)
    {
        var budgets = await db.Budgets
            .Where(b => b.CategoryId != null && categoryIds.Contains(b.CategoryId.Value) && b.GroupCategoryId == null
                && (onlyUserId == null || b.UserId == onlyUserId))
            .Select(b => new { b.UserId, b.GroupId, CategoryId = b.CategoryId!.Value })
            .Distinct()
            .ToListAsync(ct);

        // Review PR #64 (P1-1): mỗi người / mỗi nhóm lưu RIÊNG rồi mới gửi cảnh báo của chính họ, đúng thứ tự của BudgetAlertJob (đánh dấu, lưu, báo).
        // Cảnh báo chưa lưu thì không được báo: nếu lưu lỗi, lượt sau tính lại và báo. Chạy lại (Hangfire retry) vẫn đúng: tính lại, không cộng dồn.
        foreach (var owner in budgets.GroupBy(b => (b.UserId, b.GroupId)))
        {
            if (owner.Key.UserId is { } userId)
            {
                var alerts = await periods.RecomputeAsync(userId, [], owner.Select(b => ((Guid?)b.CategoryId, asOf)).Distinct().ToList(), ct);
                await db.SaveChangesAsync(ct);
                await notifier.SendAsync(alerts, ct);
            }
            else if (owner.Key.GroupId is { } groupId)
            {
                var alerts = await ledger.RecomputeAsync([], owner.Select(b => new GroupScopeTouch(groupId, b.CategoryId, null, asOf)).ToList(), ct);
                await db.SaveChangesAsync(ct);
                await ledger.SendAlertsAsync(alerts, ct);
            }
        }
    }
}

/// <summary>Xếp hàng <see cref="CategoryBudgetRecomputeJob"/>. Lỗi xếp hàng chỉ ghi loại lỗi: thay đổi danh mục đã lưu không bị hỏng.</summary>
public class HangfireCategoryBudgetRecomputeTrigger(IBackgroundJobClient jobs, ILogger<HangfireCategoryBudgetRecomputeTrigger> logger) : ICategoryBudgetRecomputeTrigger
{
    public void Enqueue(IReadOnlyCollection<Guid> categoryIds, Guid? ownerUserId, DateTimeOffset asOf)
    {
        if (categoryIds.Count == 0)
        {
            return;
        }

        try
        {
            var ids = categoryIds.ToArray();
            jobs.Enqueue<CategoryBudgetRecomputeJob>(job => job.RunAsync(ids, ownerUserId, asOf, CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning("Could not enqueue category budget recompute ({ErrorType})", ex.GetType().Name);
        }
    }
}
