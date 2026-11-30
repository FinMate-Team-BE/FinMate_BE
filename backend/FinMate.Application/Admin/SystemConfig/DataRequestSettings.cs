namespace FinMate.Application.Admin.SystemConfig;

/// <summary>Đơn vị của một mốc hạn. Lưu dạng chữ trong cấu hình để Admin đọc được.</summary>
public static class DeadlineUnits
{
    public const string WorkingDays = "workingDays";
    public const string CalendarDays = "calendarDays";

    public static bool IsKnown(string? unit) => unit is WorkingDays or CalendarDays;
}

/// <summary>Một mốc hạn: số ngày và đơn vị. Ngày nhận không tính, hạn là cuối ngày thứ <see cref="Days"/> giờ VN.</summary>
public sealed record DeadlineRule
{
    public int Days { get; init; }
    public string Unit { get; init; } = DeadlineUnits.CalendarDays;
}

/// <summary>
/// Mốc của từng loại yêu cầu dữ liệu cá nhân (Phase 98, S2).
/// <b>Giá trị giữ chỗ</b> theo cách nhóm hiểu Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15 và Nghị định 356/2025/NĐ-CP, chưa đối chiếu điều khoản cụ thể:
/// cần người phụ trách pháp lý xác nhận (REQUIREMENTS §13.4). Không phải con số luật đã khẳng định.
/// </summary>
public sealed record DataRequestDeadlines
{
    /// <summary>Phản hồi tiếp nhận. Chỉ theo dõi với yêu cầu Staff tạo tay hoặc đến từ ticket; yêu cầu hệ thống tạo đạt ngay lúc nhận.</summary>
    public DeadlineRule Acknowledge { get; init; } = new() { Days = 2, Unit = DeadlineUnits.WorkingDays };

    /// <summary>Cung cấp bản sao dữ liệu.</summary>
    public DeadlineRule Access { get; init; } = new() { Days = 10, Unit = DeadlineUnits.CalendarDays };

    /// <summary>Xoá dữ liệu (xoá cứng tài khoản).</summary>
    public DeadlineRule Erasure { get; init; } = new() { Days = 20, Unit = DeadlineUnits.CalendarDays };

    /// <summary>Loại khác (chỉnh sửa, phản đối, hạn chế…) — tầng 1 xử lý tay.</summary>
    public DeadlineRule Other { get; init; } = new() { Days = 10, Unit = DeadlineUnits.CalendarDays };
}

/// <summary>Một khoảng ngày nghỉ hành chính (gồm hai đầu). Khác <see cref="ForecastHoliday"/>: không có hệ số chi tiêu, chỉ dùng để đếm ngày làm việc.</summary>
public sealed record DataRequestHoliday
{
    public string Name { get; init; } = string.Empty;
    public DateOnly Start { get; init; }
    public DateOnly End { get; init; }
}

/// <summary>
/// Yêu cầu dữ liệu cá nhân (Phase 98, D1). Admin sửa ở <c>/admin/system-config</c>. Hạn được chụp lúc nhận yêu cầu,
/// nên đổi cấu hình không đổi hạn của yêu cầu đã có. Không đưa ra <c>GET /app-config</c>.
/// </summary>
public sealed record DataRequestSettings
{
    /// <summary>Thay cho nhóm này trong <c>GET /app-config</c>: không lộ ngày nghỉ hay giới hạn nội bộ. App đọc <c>accountDeletion</c> thay vì nhóm này.</summary>
    public static readonly DataRequestSettings HiddenFromPublic = new();

    public DataRequestDeadlines Deadlines { get; init; } = new();

    /// <summary>S1: lịch xoá cứng sớm hơn hạn hoàn thành chừng này ngày, để job còn vài đêm thử lại trước hạn. 0 thì chỉ còn lần chạy sau hạn.</summary>
    public int ErasureSafetyDays { get; init; } = 3;

    /// <summary>Cảnh báo "sắp hạn" khi còn chừng này giờ.</summary>
    public int DueSoonHours { get; init; } = 24;

    /// <summary>
    /// Email nhắc hạn: một mốc còn người nhận gửi lỗi được thử lại trong chừng này giờ, tính từ lúc mốc cần báo (sắp hạn: hạn − <see cref="DueSoonHours"/>;
    /// quá hạn: hạn). Hết thời gian thì ghi "đã báo" và mở sự cố, để một hộp thư hỏng không làm những người khác bị gửi lại mãi.
    /// </summary>
    public int AlertRetryHours { get; init; } = 24;

    /// <summary>Security review PR #43 (Issue 4): số yêu cầu một nhân viên tạo tay trong 60 phút, để một tài khoản (hay token bị lộ) không làm ngập hàng chờ.</summary>
    public int StaffCreatesPerHour { get; init; } = 30;

    /// <summary>S7: số lần một nhân viên tra khách bằng email trong 60 phút.</summary>
    public int CustomerLookupsPerHour { get; init; } = 20;

    /// <summary>Ngày nghỉ lễ do nhà nước công bố từng năm; Admin nhập tay (Tết theo âm lịch, có hoán đổi). Mặc định rỗng: hệ thống không tự khẳng định lịch nghỉ.</summary>
    public IReadOnlyList<DataRequestHoliday> Holidays { get; init; } = [];

    /// <summary>Thứ Bảy / Chủ nhật phải đi làm bù.</summary>
    public IReadOnlyList<DateOnly> ExtraWorkingDays { get; init; } = [];
}
