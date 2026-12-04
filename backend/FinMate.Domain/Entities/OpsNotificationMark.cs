namespace FinMate.Domain.Entities;

/// <summary>
/// Dấu "đã báo" của các job thông báo theo lịch (ca trễ hạn, đề xuất hết hạn): một dòng cho mỗi (loại, mục), giữ lần báo gần nhất.
/// Tách khỏi <see cref="OpsNotification"/> vì dịch vụ chuông không thêm dòng khi người nhận còn thông báo chưa đọc cùng mục, khi loại bị tắt hay khi
/// không ai nhận: dựa vào hộp thư thì mục đó bị chọn lại mãi. Tách khỏi dòng của ca và đề xuất vì hai bảng đó có khóa <c>xmin</c>: ghi dấu lên đó
/// làm người đang sửa ca nhận 409 giả.
/// </summary>
public class OpsNotificationMark
{
    public string Kind { get; set; } = string.Empty;
    public Guid EntityId { get; set; }

    /// <summary>Lần báo gần nhất. Mục coi là đã báo cho một mốc hạn khi giá trị này không sớm hơn mốc đó.</summary>
    public DateTimeOffset MarkedAt { get; set; }
}
