namespace FinMate.Application.Common;

/// <summary>
/// Cấu hình của client quản trị AI Service (<c>IAiRulesAdminClient</c>: luật, tri thức, bí mật). Program.cs đặt <c>HttpClient.Timeout</c> từ đây và
/// <c>AdminKnowledgeService</c> tính ngưỡng "ý định cũ" từ đây, nên hai con số không thể lệch nhau.
/// </summary>
public sealed class AiRulesClientOptions
{
    /// <summary>Thời gian tối đa một lần gọi.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Số lần gọi tối đa cho một yêu cầu. Client hiện không thử lại (không có Polly / resilience handler), nên là 1; thêm thử lại thì tăng số này.</summary>
    public int MaxAttempts { get; init; } = 1;

    /// <summary>Tổng thời gian tối đa một yêu cầu có thể kéo dài, gồm mọi lần thử.</summary>
    public TimeSpan WorstCaseCall => Timeout * MaxAttempts;
}
