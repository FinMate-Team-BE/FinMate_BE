namespace FinMate.Application.Common.Interfaces;

/// <summary>
/// Người dùng ĐANG đồng ý xử lý bằng AI bên thứ ba hay không (đúng phiên bản câu chữ hiện hành). Chặn mọi luồng gửi dữ liệu của họ cho AI: tên món / cụm
/// sản phẩm (hoá đơn, chat, giọng nói), nội dung chuyển khoản để nhận diện người chuyển/nhận, và nội dung ca hỗ trợ cho trợ lý gợi ý trả lời
/// (<c>TicketAssistService</c>, đồng ý của người tạo ca). Người không còn trong bảng (xoá cứng hoặc đang chờ xoá) đọc ra là không đồng ý. Đọc từ DB mỗi lần
/// để rút đồng ý có hiệu lực ngay. Tách khỏi repository để các handler "chỉ hiểu câu" (chat phân tích, local-first) vẫn không chạm dữ liệu giao dịch.
/// </summary>
public interface IAiConsentReader
{
    Task<bool> HasAiConsentAsync(Guid userId, CancellationToken ct = default);
}
