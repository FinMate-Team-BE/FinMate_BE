namespace FinMate.Application.Common;

public static class CacheKeys
{
    /// <summary>v2 (mobile handoff 2026-12-02): hồ sơ có thêm <c>hasPassword</c>; bản đệm cũ không có trường này nên bị bỏ qua thay vì đọc ra false.</summary>
    public static string UserProfile(Guid userId) => $"user:{userId}:profile:v2";

    public static readonly TimeSpan UserProfileTtl = TimeSpan.FromMinutes(15);

    public static string BudgetSummary(Guid userId, int year, int month)
        => $"user:{userId}:budget_summary:{year}:{month}";

    public static readonly TimeSpan BudgetSummaryTtl = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Thói quen chi tiêu dùng cho dự báo, tính từ lịch sử KHÔNG gồm hôm nay nên chỉ đổi khi sang ngày mới hoặc khi user sửa dữ liệu dự báo.
    /// <c>v2</c>: giá trị là <c>CachedSpendingBaseline</c> { Method, Baseline } (PR #51). Khoá cũ <c>forecast_baseline</c> giữ <c>SpendingBaseline</c> trần;
    /// không đọc, không ghi nó, để bản cũ (rollback hoặc chạy song song) không gặp cấu trúc mới ở khoá của nó. Đổi cấu trúc lần nữa thì tăng phiên bản.
    /// </summary>
    public static string ForecastBaseline(Guid userId, DateOnly date) => $"user:{userId}:forecast_baseline_v2:{date:yyyy-MM-dd}";

    /// <summary>Ngữ cảnh hội thoại ngắn hạn của agent (các "ô" có cấu trúc của lượt trước, không có văn bản thô). TTL: <c>AgentLimits.ConversationTtl</c>.</summary>
    public static string AgentConversation(Guid userId) => $"user:{userId}:agent_conversation";

    public static readonly TimeSpan ForecastBaselineTtl = TimeSpan.FromHours(24);

    /// <summary>Phase 92 (S3): đã xếp hàng một lượt tracker khoản định kỳ cho user, chưa chạy.</summary>
    public static string RecurringTrackingQueued(Guid userId) => $"user:{userId}:recurring_tracking_queued";

    /// <summary>Đã hỏi chia sẻ lên cộng đồng trong ngày.</summary>
    public static string CommunityPromptDay(Guid userId, DateOnly date) => $"user:{userId}:community_prompt:{date:yyyy-MM-dd}";

    public static readonly TimeSpan CommunityPromptDayTtl = TimeSpan.FromHours(25);

    /// <summary>Đã hỏi về quán này. <paramref name="placeHash"/> là giá trị băm, để khóa không cho thấy người dùng đã chi ở đâu.</summary>
    public static string CommunityPromptPlace(Guid userId, string placeHash) => $"user:{userId}:community_prompt_place:{placeHash}";
}
