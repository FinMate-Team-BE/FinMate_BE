namespace FinMate.Domain.Enums;

/// <summary>Loại yêu cầu dữ liệu cá nhân (Phase 98). Chỉnh sửa, phản đối, hạn chế… nằm trong <see cref="Other"/> và xử lý tay ở tầng 1.</summary>
public enum DataSubjectRequestType
{
    Access,
    Erasure,
    Other,
}

/// <summary>Yêu cầu vào sổ từ đâu.</summary>
public enum DataSubjectRequestSource
{
    /// <summary>Khách yêu cầu gói dữ liệu đầy đủ trong app.</summary>
    AppExport,

    /// <summary>Khách gọi <c>DELETE /auth/account</c>.</summary>
    AppDeletion,

    /// <summary>Ticket loại <c>PersonalDataRequest</c>.</summary>
    Ticket,

    /// <summary>Nhân viên tạo tay (email, thư…).</summary>
    Staff,

    /// <summary>Yêu cầu xoá đang chờ lúc triển khai Phase 98 (D8).</summary>
    Backfill,
}

public enum DataSubjectRequestStatus
{
    Open,
    Completed,
    Rejected,

    /// <summary>Khách rút yêu cầu hoặc yêu cầu xoá bị huỷ.</summary>
    Withdrawn,
}

/// <summary>Mã kết quả cố định khi đóng; không có chữ tự do để không ai ghi dữ liệu của khách vào sổ.</summary>
public enum DataSubjectRequestOutcome
{
    Fulfilled,
    Unverifiable,
    NotARequest,
    Duplicate,
    CustomerWithdrew,
    DeletionCancelled,
}

public enum DataSubjectRequestEventKind
{
    Received,
    Acknowledged,
    Claimed,
    Assigned,
    TypeChanged,
    Linked,
    Completed,
    Rejected,
    Withdrawn,
    Rescheduled,

    /// <summary>Ticket gắn với dòng vừa đóng (khách, nhân viên hay hệ thống tự đóng). Chỉ ghi lại; trạng thái và hạn của dòng không đổi (mục 3, D10).</summary>
    TicketClosed,
}
