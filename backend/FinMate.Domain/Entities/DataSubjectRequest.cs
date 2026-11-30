using FinMate.Domain.Enums;

namespace FinMate.Domain.Entities;

/// <summary>
/// Sổ theo dõi một yêu cầu dữ liệu cá nhân và hạn của nó (Phase 98). <see cref="UserId"/> không có khoá ngoại để dòng còn lại sau khi
/// khách bị xoá cứng: đó là bằng chứng đã xử lý đúng hạn. Không lưu nội dung yêu cầu (nội dung ở ticket và đi theo khách).
/// Hạn được chụp lúc nhận (<see cref="RuleSnapshot"/>), đổi cấu hình sau đó không đổi dòng đã có.
/// </summary>
public class DataSubjectRequest
{
    public Guid Id { get; set; }

    /// <summary>Null khi nhân viên chưa xác định được tài khoản.</summary>
    public Guid? UserId { get; set; }
    public DataSubjectRequestType Type { get; set; }
    public DataSubjectRequestSource Source { get; set; }
    public DataSubjectRequestStatus Status { get; set; } = DataSubjectRequestStatus.Open;
    public DataSubjectRequestOutcome? Outcome { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>Null khi không theo dõi mốc tiếp nhận (yêu cầu do hệ thống tạo đạt ngay lúc nhận).</summary>
    public DateTimeOffset? AckDueAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset CompleteDueAt { get; set; }

    /// <summary>Lúc đóng, theo hướng nào thì xem <see cref="Status"/>.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>JSON quy tắc đã dùng lúc nhận (loại, số ngày, đơn vị, phiên bản cấu hình).</summary>
    public string RuleSnapshot { get; set; } = "{}";

    public Guid? AssigneeUserId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public Guid? TicketId { get; set; }
    public Guid? DeletionRequestId { get; set; }
    public Guid? ExportId { get; set; }

    public DateTimeOffset? AckDueSoonNotifiedAt { get; set; }
    public DateTimeOffset? AckOverdueNotifiedAt { get; set; }
    public DateTimeOffset? CompleteDueSoonNotifiedAt { get; set; }
    public DateTimeOffset? CompleteOverdueNotifiedAt { get; set; }

    /// <summary>
    /// Khoá có hạn của lượt gửi email hạn đang xử lý dòng này. Các cột <c>*NotifiedAt</c> chỉ được ghi SAU khi gửi được; lượt chạy chết giữa chừng
    /// thì khoá tự hết hạn và lượt sau gửi lại (có thể trùng, không bao giờ sót).
    /// </summary>
    public DateTimeOffset? AlertLeaseUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Một bước trong lịch sử của yêu cầu. <see cref="Detail"/> chỉ chứa mã và id, không chữ tự do.</summary>
public class DataSubjectRequestEvent
{
    public Guid Id { get; set; }
    public Guid RequestId { get; set; }
    public DataSubjectRequestEventKind Kind { get; set; }
    public Guid? ActorUserId { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Detail { get; set; }
}
