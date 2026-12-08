using FinMate.Application.Categories;
using FinMate.Application.Budgets;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

/// <summary>
/// Xóa cứng người dùng. Khóa ngoại tự xóa giao dịch đã chia sẻ và tư cách thành viên, nhưng không biết tới số tính sẵn của nhóm, nên phải tính
/// lại trong cùng một DB transaction: không bao giờ để nhóm còn tiền của người đã bị xóa.
/// </summary>
public class UserHardDeleter : IUserHardDeleter
{
    private readonly FinMateDbContext _context;

    private readonly ICategoryScope? _categoryScope;

    public UserHardDeleter(FinMateDbContext context, ICategoryScope? categoryScope = null)
    {
        _context = context;
        _categoryScope = categoryScope;
    }

    public async Task HardDeleteAsync(Guid userId, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await DeleteUserAsync(userId, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<bool> ProcessDeletionAsync(DataDeletionRequest request, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);

        // Điều kiện status = pending nằm trong cùng transaction: yêu cầu vừa bị huỷ sau khi job đọc danh sách thì không xoá ai.
        var claimed = await _context.DataDeletionRequests
            .Where(d => d.Id == request.Id && d.Status == DataDeletionStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DataDeletionStatus.Processed).SetProperty(d => d.ProcessedAt, now), ct);
        if (claimed == 0)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        await DeleteUserAsync(request.UserId, ct);
        await CloseLedgerRowAsync(request.Id, now, ct);
        await transaction.CommitAsync(ct);

        request.Status = DataDeletionStatus.Processed;
        request.ProcessedAt = now;
        return true;
    }

    /// <summary>Phase 98 (S3): dòng sổ của yêu cầu xoá đóng cùng transaction với việc xoá. Yêu cầu chưa có dòng (không thể sau backfill) thì bỏ qua.</summary>
    private async Task CloseLedgerRowAsync(Guid deletionRequestId, DateTimeOffset now, CancellationToken ct)
    {
        var requestId = await _context.DataSubjectRequests
            .Where(r => r.DeletionRequestId == deletionRequestId && r.Status == DataSubjectRequestStatus.Open)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);
        if (requestId is null)
        {
            return;
        }

        await _context.DataSubjectRequests.Where(r => r.Id == requestId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, DataSubjectRequestStatus.Completed)
                .SetProperty(r => r.Outcome, (DataSubjectRequestOutcome?)DataSubjectRequestOutcome.Fulfilled)
                .SetProperty(r => r.CompletedAt, now)
                .SetProperty(r => r.UpdatedAt, now), ct);
        _context.DataSubjectRequestEvents.Add(new DataSubjectRequestEvent
        {
            Id = Guid.NewGuid(),
            RequestId = requestId.Value,
            Kind = DataSubjectRequestEventKind.Completed,
            At = now,
            Detail = DataRequestEventDetails.Outcome(DataSubjectRequestOutcome.Fulfilled),
        });
        await _context.SaveChangesAsync(ct);
    }

    private async Task DeleteUserAsync(Guid userId, CancellationToken ct)
    {
        var periods = await FindAffectedPeriodsAsync(userId, ct);
        var goalIds = await FindGroupGoalsContributedToAsync(userId, ct);
        var groupIds = await FindGroupsAsync(userId, ct);

        // Review độc lập PR #60 (P2-1): khoá hàng groups của mọi nhóm liên quan TRƯỚC khi xoá user. Xoá user xoá dây chuyền hàng group_members
        // (và SET NULL groups.created_by_user_id), nên khoá trước giữ đúng thứ tự groups → group_members như các đường thành viên; khoá theo id
        // tăng dần để hai lượt xoá cứng chung nhóm không khoá chéo nhau. Khoá giữ tới khi transaction xoá cứng commit.
        if (groupIds.Count > 0)
        {
            var ordered = groupIds.Distinct().Order().ToArray();
            await _context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM groups WHERE id = ANY({ordered}) ORDER BY id FOR NO KEY UPDATE").ToListAsync(ct);
        }

        // Bảng này không có khóa ngoại theo người góp; mục tiêu cá nhân đã tự mất theo chủ của nó.
        await _context.GoalContributions.Where(c => c.UserId == userId && goalIds.Contains(c.SavingGoalId)).ExecuteDeleteAsync(ct);

        // IgnoreQueryFilters: the soft-delete filter would otherwise hide the very row we need to remove.
        await _context.Users.IgnoreQueryFilters().Where(u => u.Id == userId).ExecuteDeleteAsync(ct);

        foreach (var period in periods)
        {
            await RecalculateSpentAsync(period, ct);
        }

        foreach (var goalId in goalIds)
        {
            await RecalculateSavedAsync(goalId, ct);
        }

        foreach (var groupId in groupIds)
        {
            await SettleGroupAsync(groupId, ct);
        }
    }

    private sealed record AffectedPeriod(Guid PeriodId, Guid GroupId, Guid? CategoryId, Guid? GroupCategoryId, DateTimeOffset Start, DateTimeOffset End);

    private Task<List<AffectedPeriod>> FindAffectedPeriodsAsync(Guid userId, CancellationToken ct)
        => (from p in _context.BudgetPeriods
            join b in _context.Budgets.IgnoreQueryFilters() on p.BudgetId equals b.Id
            where b.GroupId != null
                && _context.Transactions.Any(t => t.UserId == userId && t.GroupId == b.GroupId && t.TransactedAt >= p.PeriodStart && t.TransactedAt < p.PeriodEnd)
            select new AffectedPeriod(p.Id, b.GroupId!.Value, b.CategoryId, b.GroupCategoryId, p.PeriodStart, p.PeriodEnd))
            .ToListAsync(ct);

    private Task<List<Guid>> FindGroupGoalsContributedToAsync(Guid userId, CancellationToken ct)
        => (from c in _context.GoalContributions
            join g in _context.SavingGoals.IgnoreQueryFilters() on c.SavingGoalId equals g.Id
            where c.UserId == userId && g.GroupId != null
            select g.Id)
            .Distinct()
            .ToListAsync(ct);

    private Task<List<Guid>> FindGroupsAsync(Guid userId, CancellationToken ct)
        => _context.GroupMembers.Where(m => m.UserId == userId).Select(m => m.GroupId).ToListAsync(ct);

    /// <summary>
    /// Đi qua <c>GroupFinanceRepository.SumGroupNetSpendAsync</c>, chỗ duy nhất cộng giao dịch chia sẻ và chi từ quỹ (<see cref="BudgetSpendScope"/>: chi − hoàn, bỏ cặp đảo, chặn ở 0);
    /// không cộng trừ dần nên chạy lại vẫn đúng. Cặp gốc–hoàn của người bị xoá đi cùng nhau nên không để lại khoản hoàn lẻ.
    /// </summary>
    private async Task RecalculateSpentAsync(AffectedPeriod period, CancellationToken ct)
    {
        // Phase 85 (D13, kịch bản h): cộng cả khoản chi từ quỹ. Dòng quỹ của người bị xoá ở lại (chỉ mất tên), nên nếu chỉ cộng giao dịch thì kỳ này
        // mất luôn phần chi từ quỹ của cả nhóm.
        var scope = await BudgetSpendScope.GroupForBudgetAsync(_categoryScope, period.GroupId, period.CategoryId, period.GroupCategoryId, period.Start, period.End, ct);
        // Greptile PR #55: lưu tổng THÔ vào net_spent_cents, chỉ chặn ở 0 cho spent_cents (cùng luật với BudgetPeriod.SetNetSpend), để một khoản hoàn
        // còn lại của người ở lại vẫn được nhớ cho các khoản chi sau.
        var net = await new GroupFinanceRepository(_context).SumGroupNetSpendAsync(scope, [], [], ct);
        var spent = BudgetPeriod.Displayed(net);
        await _context.BudgetPeriods.Where(p => p.Id == period.PeriodId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.SpentCents, spent).SetProperty(p => p.NetSpentCents, (long?)net).SetProperty(p => p.UpdatedAt, DateTimeOffset.UtcNow), ct);
    }

    /// <summary>Trạng thái hoàn thành giữ nguyên: nhóm đã đạt mục tiêu thì đó vẫn là sự thật, chỉ số tiền phản ánh phần còn lại.</summary>
    private async Task RecalculateSavedAsync(Guid goalId, CancellationToken ct)
    {
        var initial = await _context.SavingGoals.IgnoreQueryFilters().Where(g => g.Id == goalId).Select(g => g.InitialSavedCents).FirstOrDefaultAsync(ct);
        var saved = initial + (await _context.GoalContributions.Where(c => c.SavingGoalId == goalId).SumAsync(c => (long?)c.AmountCents, ct) ?? 0);
        await _context.SavingGoals.IgnoreQueryFilters().Where(g => g.Id == goalId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.SavedCents, saved).SetProperty(g => g.UpdatedAt, DateTimeOffset.UtcNow), ct);
    }

    /// <summary>
    /// Nhóm không còn ai thì xóa mềm. Còn người nhưng không còn chủ (không ai hoạt động lúc người này yêu cầu xóa) thì nâng người có vai trò cao
    /// nhất, lâu năm nhất; người đang chờ xoá tài khoản chỉ được chọn khi không còn ai khác. Review độc lập PR #60 (P2-1): chạy trong khoá nhóm (đã giữ từ đầu
    /// <see cref="DeleteUserAsync"/>), đọc danh sách sau khoá, và câu UPDATE còn đòi <c>left_at IS NULL</c>, nên người vừa rời không thành chủ.
    /// </summary>
    private Task SettleGroupAsync(Guid groupId, CancellationToken ct)
        => new GroupRepository(_context).RunWithGroupLockedAsync(groupId, async () =>
        {
            var members = await (from m in _context.GroupMembers.AsNoTracking()
                                 join u in _context.Users.IgnoreQueryFilters() on m.UserId equals u.Id
                                 where m.GroupId == groupId && m.LeftAt == null
                                 select new { m.Id, m.Role, m.JoinedAt, Pending = u.DeletedAt != null })
                .ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            if (members.Count == 0)
            {
                await _context.Groups.Where(g => g.Id == groupId)
                    .ExecuteUpdateAsync(s => s.SetProperty(g => g.DeletedAt, now).SetProperty(g => g.UpdatedAt, now), ct);
                return true;
            }

            // Người chờ xoá xếp sau mọi người đang hoạt động. Chỉ còn người chờ xoá thì vẫn nâng một người như trước: admin có thể huỷ yêu cầu
            // xoá của họ, và nhóm không chủ thì không ai quản lý được nữa.
            var successor = members.OrderBy(m => m.Pending).ThenBy(m => m.Role).ThenBy(m => m.JoinedAt).First();
            if (members.All(m => m.Role != GroupRole.Owner))
            {
                await _context.GroupMembers.Where(m => m.Id == successor.Id && m.LeftAt == null)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Role, GroupRole.Owner)
                        .SetProperty(m => m.PermissionsGranted, GroupPermission.None)
                        .SetProperty(m => m.PermissionsRevoked, GroupPermission.None)
                        .SetProperty(m => m.UpdatedAt, now), ct);
            }

            return true;
        }, ct);
}
