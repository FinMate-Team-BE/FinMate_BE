using FinMate.Application.Categories;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.SafeSpend;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.SavingGoals.Queries;

public class GetGoalProgressQueryHandler : IGetGoalProgressQueryHandler
{
    private const int RecentContributionsLimit = 10;

    private readonly ISavingGoalRepository _savingGoalRepository;
    private readonly IUserRepository _userRepository;
    private readonly IBudgetRepository _budgetRepository;
    private readonly ISafeSpendService _safeSpend;
    private readonly ICategoryScope? _categoryScope;   // Phase 109 (P2-3)

    public GetGoalProgressQueryHandler(
        ISavingGoalRepository savingGoalRepository,
        IUserRepository userRepository,
        IBudgetRepository budgetRepository,
        ISafeSpendService safeSpend,
        ICategoryScope? categoryScope = null)
    {
        _categoryScope = categoryScope;
        _safeSpend = safeSpend;
        _savingGoalRepository = savingGoalRepository;
        _userRepository = userRepository;
        _budgetRepository = budgetRepository;
    }

    public async Task<GoalProgressDto> HandleAsync(GetGoalProgressQuery query, CancellationToken ct = default)
    {
        var goal = await _savingGoalRepository.GetByIdAsync(query.GoalId, query.UserId, ct)
            ?? throw new NotFoundException("SavingGoal", query.GoalId);

        var contributions = await _savingGoalRepository.GetContributionsAsync(
            goal.Id, query.UserId, RecentContributionsLimit, ct);

        var now = DateTimeOffset.UtcNow;
        var remaining = Math.Max(0, goal.TargetCents - goal.SavedCents);

        int? daysRemaining = null;
        long? requiredPerDay = null;

        if (goal.Deadline is not null)
        {
            daysRemaining = (int)Math.Ceiling((goal.Deadline.Value - now).TotalDays);
            if (remaining > 0)
            {
                // Quá hạn hoặc còn dưới 1 ngày → dồn hết phần thiếu vào 1 ngày.
                var days = Math.Max(1, daysRemaining.Value);
                requiredPerDay = (long)Math.Ceiling(remaining / (double)days);
            }
        }

        return new GoalProgressDto(
            goal.Id,
            goal.Name,
            goal.Status.ToString().ToLowerInvariant(),
            goal.TargetCents,
            goal.SavedCents,
            remaining,
            SavingGoalMapper.PercentComplete(goal),
            goal.Deadline,
            daysRemaining,
            requiredPerDay,
            IsOnTrack(goal, now),
            contributions.Select(SavingGoalMapper.ToDto).ToList(),
            await BuildFeasibilityAsync(goal, remaining, now, query.UserId, ct));
    }

    /// <summary>
    /// Docx Flow 3 bước 2.2: chia đều phần còn thiếu theo tháng rồi đối chiếu với phần thu
    /// nhập còn dư sau khi trừ tổng hạn mức ngân sách.
    ///
    /// Khác <see cref="IsOnTrack"/>: cái kia hỏi "đang đi đúng nhịp chưa" dựa trên tiến độ đã
    /// có, cái này hỏi "nhịp đó có nằm trong khả năng tài chính không" — một mục tiêu mới tinh
    /// luôn đúng nhịp nhưng vẫn có thể bất khả thi ngay từ đầu.
    /// </summary>
    private async Task<GoalFeasibilityDto?> BuildFeasibilityAsync(
        SavingGoal goal, long remaining, DateTimeOffset now, Guid userId, CancellationToken ct)
    {
        if (goal.Deadline is null || remaining <= 0 || goal.Status != SavingGoalStatus.Active)
        {
            return null;
        }

        // Công thức nằm ở GoalFeasibilityCalculator, dùng chung với bản xem trước cho mục tiêu chưa tạo; thu nhập và khả năng dành tiền lấy từ chi an toàn.
        var safe = await _safeSpend.GetAsync(userId, ct);
        var available = 0L;
        if (safe.IncomeCents > 0)
        {
            var budgetLimits = CategoryScope.LimitTotal(await _budgetRepository.GetListForUserAsync(userId, ct), await CategoryScopeExtensions.ParentMapOrEmptyAsync(_categoryScope, userId, ct));
            var others = (await _savingGoalRepository.GetListForUserAsync(userId, SavingGoalStatus.Active, ct))
                .Where(g => g.Id != goal.Id && g.Deadline is not null && g.TargetCents > g.SavedCents)
                .Sum(g => GoalFeasibilityCalculator.RequiredPerMonth(g.TargetCents - g.SavedCents, g.Deadline!.Value, now));
            available = GoalFeasibilityCalculator.Capacity(safe, budgetLimits, others);
        }

        return GoalFeasibilityCalculator.Compute(remaining, goal.SavedCents, goal.Deadline.Value, now, safe.IncomeCents, available);
    }

    /// <summary>
    /// So tiến độ thực tế với tiến độ tuyến tính kỳ vọng từ lúc tạo tới deadline. Mục tiêu
    /// không đặt deadline thì không có nhịp bắt buộc nào để lệch — luôn coi là đúng tiến độ.
    /// </summary>
    private static bool IsOnTrack(SavingGoal goal, DateTimeOffset now)
    {
        if (goal.Status == SavingGoalStatus.Completed)
        {
            return true;
        }

        if (goal.Deadline is null)
        {
            return true;
        }

        if (now >= goal.Deadline.Value)
        {
            return goal.SavedCents >= goal.TargetCents;
        }

        var totalDays = (goal.Deadline.Value - goal.CreatedAt).TotalDays;
        if (totalDays <= 0)
        {
            return goal.SavedCents >= goal.TargetCents;
        }

        var elapsedDays = Math.Max(0, (now - goal.CreatedAt).TotalDays);
        var expected = goal.TargetCents * (elapsedDays / totalDays);

        // Mốc kỳ vọng trôi liên tục theo thời gian, nên so bằng "≥" đúng nghĩa đen sẽ lật
        // trạng thái vì vài mili-giây: user tiết kiệm đúng 50% ở đúng nửa chặng vẫn bị coi
        // là trễ. Cho biên 1% mục tiêu để "đang bám đúng nhịp" không thành nhiễu.
        var tolerance = goal.TargetCents / 100.0;

        return goal.SavedCents + tolerance >= expected;
    }
}
