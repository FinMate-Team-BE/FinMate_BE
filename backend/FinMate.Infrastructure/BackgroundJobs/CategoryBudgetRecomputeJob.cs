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
public class CategoryBudgetRecomputeJob(
    FinMateDbContext db, IBudgetPeriodService periods, IGroupLedger ledger, IBudgetAlertNotifier notifier, ILogger<CategoryBudgetRecomputeJob>? logger = null)
{
    /// <summary>Số lần thử một người / một nhóm khi lần lưu gặp xung đột xmin, trước khi chuyển sang người tiếp theo (lượt soát thứ hai PR #64, F3).</summary>
    public const int MaxAttemptsPerOwner = 3;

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
        // Lượt soát thứ hai (F3): mỗi người dùng bộ theo dõi riêng (Clear sau mỗi người), xung đột xmin chỉ thử lại người đó; còn người nào chưa xong
        // thì ném lỗi SAU KHI đã làm hết người khác, để Hangfire thử lại cả job (tính lại, không cộng dồn; cờ alert_*_sent_at chặn báo lặp).
        var failed = 0;
        foreach (var owner in budgets.GroupBy(b => (b.UserId, b.GroupId)))
        {
            var ids = owner.Select(b => b.CategoryId).Distinct().ToList();
            if (!await RunOwnerAsync(owner.Key.UserId, owner.Key.GroupId, ids, asOf, ct))
            {
                failed++;
            }
        }

        if (failed > 0)
        {
            throw new InvalidOperationException(
                $"Category budget recompute: {failed} owner(s) still conflicting after {MaxAttemptsPerOwner} attempts; Hangfire will retry the job");
        }
    }

    private async Task<bool> RunOwnerAsync(Guid? userId, Guid? groupId, IReadOnlyList<Guid> categoryIds, DateTimeOffset asOf, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttemptsPerOwner; attempt++)
        {
            try
            {
                if (userId is { } user)
                {
                    var alerts = await periods.RecomputeAsync(user, [], categoryIds.Select(c => ((Guid?)c, asOf)).ToList(), ct);
                    await db.SaveChangesAsync(ct);
                    await notifier.SendAsync(alerts, ct);
                }
                else if (groupId is { } group)
                {
                    var alerts = await ledger.RecomputeAsync([], categoryIds.Select(c => new GroupScopeTouch(group, c, null, asOf)).ToList(), ct);
                    await db.SaveChangesAsync(ct);
                    await ledger.SendAlertsAsync(alerts, ct);
                }

                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Một request khác vừa đổi kỳ ngân sách này: bỏ bản đã nạp, lần thử sau đọc lại từ DB.
                logger?.LogWarning("Category budget recompute hit a concurrency conflict (attempt {Attempt}/{MaxAttempts})", attempt, MaxAttemptsPerOwner);
            }
            finally
            {
                db.ChangeTracker.Clear();   // mỗi người một bộ theo dõi: job dài không giữ mọi kỳ đã nạp, và lỗi của người này không dính sang người sau
            }
        }

        return false;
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
