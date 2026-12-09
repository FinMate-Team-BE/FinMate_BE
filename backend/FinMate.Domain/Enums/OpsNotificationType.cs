namespace FinMate.Domain.Enums;

/// <summary>Loại thông báo gửi cho đội vận hành trên web vận hành. Cột TEXT dạng snake_case; mỗi loại bật/tắt được ở nhóm <c>opsNotifications</c> của cấu hình hệ thống.</summary>
public enum OpsNotificationType
{
    /// <summary>Khách vừa tạo yêu cầu hỗ trợ. Gửi cho người điều phối ticket.</summary>
    TicketNew,

    /// <summary>Ticket vừa được giao cho bạn.</summary>
    TicketAssigned,

    /// <summary>Ca vừa được chuyển cấp, chờ Manager rà soát.</summary>
    TicketEscalated,

    /// <summary>Có đề xuất việc nhạy cảm chờ người thứ hai duyệt.</summary>
    ApprovalPending,

    /// <summary>Đề xuất của bạn đã được duyệt hoặc bị từ chối.</summary>
    ApprovalDecided,

    /// <summary>Sự cố hệ thống mức Cao hoặc Nghiêm trọng chưa có người nhận.</summary>
    IncidentOpened,

    /// <summary>Đã ngừng, không tạo mới (Cộng đồng đã gỡ 2026-12-09). Giữ để đọc được dòng cũ và để CHECK, <c>disabledTypes</c> của cấu hình cũ vẫn hợp lệ.</summary>
    CommunityReport,

    /// <summary>Đã ngừng, không tạo mới (Cộng đồng đã gỡ 2026-12-09). Giữ như <see cref="CommunityReport"/>.</summary>
    CommunityImagePending,

    /// <summary>Có yêu cầu xóa dữ liệu mới.</summary>
    DataDeletionRequested,

    /// <summary>Khách nhắn thêm vào ca đang xử lý. Gửi cho người phụ trách; ca chưa ai nhận thì cho người xử lý được ca.</summary>
    TicketCustomerReply,

    /// <summary>Khách đồng ý, từ chối hoặc thu hồi quyền xem dữ liệu. Gửi cho người phụ trách ca.</summary>
    AccessRequestDecided,

    /// <summary>Ca quá hạn phản hồi đầu hoặc hạn giải quyết. Gửi cho người phụ trách; ca chưa ai nhận thì cho người điều phối.</summary>
    TicketOverdue,

    /// <summary>Có bản nháp (tham số dự báo, giả định kinh tế, tài liệu tri thức) chờ người có quyền duyệt.</summary>
    DraftPendingReview,

    /// <summary>Bản nháp của bạn đã được duyệt hoặc bị từ chối.</summary>
    DraftDecided,

    /// <summary>Nhân viên vừa khóa khẩn cấp tài khoản khách. Gửi cho người điều phối để rà soát.</summary>
    EmergencyLock,

    /// <summary>Manager vừa xử lý (đổi trạng thái) ca mà bạn đã chuyển cấp. Gửi cho người phụ trách ca.</summary>
    TicketEscalationHandled,

    /// <summary>Cấu hình dự báo vừa có phiên bản mới nên bản nháp của bạn không còn duyệt được.</summary>
    DraftStale,

    /// <summary>Có bản nháp Điều khoản / Chính sách chờ xuất bản (chỉ Admin xuất bản được).</summary>
    LegalDraftReady,

    /// <summary>Vai trò hoặc trạng thái khóa của một tài khoản nhân sự vừa đổi. Gửi cho các Admin khác.</summary>
    StaffAccessChanged,

    /// <summary>Đề xuất của bạn duyệt xong mà không thực hiện được, hoặc hết hạn mà chưa ai duyệt.</summary>
    ApprovalProblem,

    /// <summary>Yêu cầu dữ liệu cá nhân sắp tới hạn hoặc đã quá hạn pháp lý.</summary>
    DataRequestDue,

    /// <summary>Đơn đăng ký cần người kiểm tra tay (tiền về nhưng không cấp gói được, hoặc hoàn tiền bất thường).</summary>
    OrderNeedsReview,

    /// <summary>Sự cố đã được khắc phục (trước đây chỉ có email).</summary>
    IncidentResolved,

    /// <summary>Chế độ bảo trì vừa được bật. Gửi cho Admin khác người bật.</summary>
    MaintenanceOn,

    /// <summary>Khách đánh giá thấp (1-2 sao) một ca hỗ trợ đã giải quyết.</summary>
    LowRating,
}
