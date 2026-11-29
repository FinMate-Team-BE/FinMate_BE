namespace FinMate.Domain.Entities;

public enum KnowledgeReviewStatus
{
    Draft,
    Approved,
    Rejected,
    Retired,
}

/// <summary>
/// Phase 95: ai soạn và ai duyệt một tài liệu tri thức. Tài liệu nằm ở AI Service (không FK, chỉ trùng id); AI Service không nhận id người soạn, nên backend
/// tự ghi ở đây để chặn tự duyệt. <see cref="SubmittedBy"/> null = tài liệu tạo trước mốc <see cref="KnowledgeReviewCutover"/> (không biết người soạn).
/// </summary>
public class KnowledgeReview
{
    public Guid DocumentId { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public KnowledgeReviewStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Lý do từ chối. Không vào audit.</summary>
    public string? DecisionNote { get; set; }

    /// <summary>
    /// Ý định đang chờ AI Service (Approved / Rejected / Retired), ghi TRƯỚC khi gọi AI Service cùng <see cref="PendingBy"/>, <see cref="PendingAt"/>,
    /// <see cref="PendingNote"/>. <see cref="Status"/> và các cột Decided* giữ nguyên cho tới khi AI Service xác nhận, nên một ý định bị huỷ không xoá lịch sử
    /// duyệt cũ. Còn giá trị nghĩa là lượt đó đang chạy, hoặc đã xong ở AI Service mà backend chưa ghi xong: lượt thử lại hoặc danh sách sẽ đối chiếu rồi hoàn tất.
    /// </summary>
    public KnowledgeReviewStatus? PendingStatus { get; set; }

    /// <summary>Người của ý định đang chờ; là người được audit khi ý định được hoàn tất, kể cả khi hệ thống hoàn tất hộ.</summary>
    public Guid? PendingBy { get; set; }

    public DateTimeOffset? PendingAt { get; set; }

    /// <summary>Ghi chú từ chối đi kèm ý định. Không vào audit.</summary>
    public string? PendingNote { get; set; }
}

/// <summary>Một dòng duy nhất: thời điểm backend bắt đầu ghi người soạn (giờ chạy migration). Tài liệu tạo ở AI Service trước mốc này mới được coi là "cũ" (S3).</summary>
public class KnowledgeReviewCutover
{
    public int Id { get; set; }
    public DateTimeOffset TrackedSince { get; set; }
}
