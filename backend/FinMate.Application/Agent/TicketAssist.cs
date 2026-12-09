using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Support;

namespace FinMate.Application.Agent;

/// <param name="Role"><c>user</c> hoặc <c>staff</c>.</param>
public sealed record TicketAssistMessage(string Role, string Text);

public sealed record TicketAssistResult(string Summary, string? SuggestedReply, bool Verified, AgentUsage? Usage);

/// <param name="Available">false = không có gợi ý cho ticket này; nhân sự vẫn xử lý ticket bình thường. Lý do ở <paramref name="UnavailableReason"/>.</param>
/// <param name="Verified">false = câu trả lời gợi ý bị bỏ vì chứa số tiền không có trong ticket; <c>Summary</c> khi đó chỉ là tiêu đề.</param>
/// <param name="UnavailableReason">Chỉ có khi <paramref name="Available"/> là false: một giá trị của <see cref="TicketAssistUnavailableReasons"/>.</param>
public sealed record TicketAssistDto(bool Available, string? Summary, string? SuggestedReply, bool Verified, string? UnavailableReason = null);

public static class TicketAssistUnavailableReasons
{
    /// <summary>Người tạo ticket chưa (hoặc không còn) đồng ý xử lý bằng AI ở phiên bản câu chữ hiện hành: nội dung ticket không được gửi đi.</summary>
    public const string NoAiConsent = "no_ai_consent";

    /// <summary>AI Service hoặc mô hình không trả lời được lúc này.</summary>
    public const string AiUnavailable = "ai_unavailable";
}

/// <summary>
/// Trợ lý gợi ý cho nhân sự vận hành khi xử lý ticket (Phase 62): tóm tắt vấn đề và nháp một câu trả lời. CHỈ GỢI Ý: không đổi ticket, không gửi gì cho khách; câu trả lời chỉ ra ngoài khi nhân sự tự gửi qua
/// <c>POST /ops/tickets/{id}/messages</c>. Quyền xem ticket và ghi nhận truy cập do <see cref="IOpsTicketService.GetAsync"/> quyết định (đúng như khi nhân sự mở ticket). Ghi chú nội bộ KHÔNG bao giờ gửi cho mô hình;
/// ai-service không nhận mã người dùng, chỉ tiêu đề + nội dung + các tin nhắn công khai (đã cắt theo giới hạn của hợp đồng).
/// </summary>
/// <remarks>
/// Nội dung ticket do KHÁCH viết, nên chỉ gửi cho mô hình khi người tạo ticket đang đồng ý xử lý bằng AI (<see cref="IAiConsentReader"/>, đọc DB mỗi lần để
/// rút đồng ý có hiệu lực ngay), giống luồng thông báo ngân hàng và chat. Quyền xem ticket được kiểm trước, để nhân sự không có quyền nhận 403/404 chứ
/// không biết được trạng thái đồng ý của khách.
/// </remarks>
public sealed class TicketAssistService(IOpsTicketService tickets, IAgentAiClient ai, IAiConsentReader consent)
{
    private const int MaxSubject = 120;
    private const int MaxText = 2000;
    private const int MaxHistory = 10;

    public async Task<TicketAssistDto> AssistAsync(Guid actorId, Guid ticketId, CancellationToken ct = default)
    {
        var detail = await tickets.GetAsync(actorId, ticketId, ct);
        if (!await consent.HasAiConsentAsync(detail.Ticket.RequesterUserId, ct))
        {
            return Unavailable(TicketAssistUnavailableReasons.NoAiConsent);
        }

        var messages = detail.Messages.Where(m => m.Kind != "InternalNote" && !string.IsNullOrWhiteSpace(m.Body)).OrderBy(m => m.CreatedAt).ToList();
        var subject = Clip(detail.Ticket.Subject, MaxSubject);
        var firstCustomer = messages.FirstOrDefault(m => m.Kind == "Customer");
        var body = Clip(firstCustomer?.Body ?? subject, MaxText);
        var history = messages
            .Where(m => m != firstCustomer)
            .TakeLast(MaxHistory)
            .Select(m => new TicketAssistMessage(m.Kind == "Customer" ? "user" : "staff", Clip(m.Body, MaxText)))
            .ToList();

        try
        {
            var result = await ai.TicketAssistAsync(subject, body, history, ct);
            return result is null ? Unavailable(TicketAssistUnavailableReasons.AiUnavailable) : new TicketAssistDto(true, result.Summary, result.SuggestedReply, result.Verified);
        }
        catch (AIServiceUnavailableException)
        {
            return Unavailable(TicketAssistUnavailableReasons.AiUnavailable);
        }
    }

    private static TicketAssistDto Unavailable(string reason) => new(false, null, null, false, reason);

    private static string Clip(string text, int max)
    {
        text = text.Trim();
        return text.Length <= max ? text : text[..max];
    }
}
