using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Support;

/// <summary>
/// Báo ca hỗ trợ quá hạn. Hàng đợi chỉ ĐẾM ca trễ (bộ lọc "trễ hạn"); không ai được báo, nên ca trễ chỉ lộ ra khi có người tình cờ mở dashboard.
/// Chạy theo lịch (vài phút một lần). Mỗi lần trễ chỉ báo MỘT lần, kể cả khi người nhận đã đọc: dấu <c>ticket_overdue</c> trong
/// <c>ops_notification_marks</c> không sớm hơn mốc hạn thì coi như đã báo. Hai mốc khác nhau (phản hồi đầu, rồi giải quyết) nên một ca có thể được báo hai lần trong đời.
/// </summary>
public interface ISupportOverdueNotifier
{
    /// <returns>Số ca vừa được báo.</returns>
    Task<int> NotifyAsync(DateTimeOffset now, CancellationToken ct = default);
}

public sealed class SupportOverdueNotifier(
    ISupportRepository support, IOpsNotificationService notifications, IOpsNotificationRepository marks) : ISupportOverdueNotifier
{
    /// <summary>Trần mỗi lượt để một đợt dồn ca không làm job chạy quá lâu; phần còn lại được báo ở lượt sau.</summary>
    private const int MaxPerRun = 200;

    public async Task<int> NotifyAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var sent = 0;
        // Truy vấn chỉ trả ca CHƯA báo cho mốc đang trễ, nên ca tồn đã báo không chiếm chỗ của ca mới và lượt không có gì mới chỉ tốn một truy vấn.
        foreach (var ticket in await support.ListOverdueNotNotifiedAsync(now, MaxPerRun, ct))
        {
            // Quá cả hạn giải quyết thì báo theo mốc nặng hơn (một thông báo thay cho hai).
            var resolveLate = ticket.ResolveDueAt < now;
            var dueAt = resolveLate ? ticket.ResolveDueAt : ticket.FirstResponseDueAt;
            if (!await marks.TryMarkAsync(OpsNotificationMarkKinds.TicketOverdue, ticket.Id, dueAt, now, ct))
            {
                continue;   // một lượt chạy chồng đã giành trước
            }

            await NotifyAsync(ticket, resolveLate, ct);
            sent++;
        }

        return sent;
    }

    private async Task NotifyAsync(SupportTicket ticket, bool resolveLate, CancellationToken ct)
    {
        var title = resolveLate ? "Ca hỗ trợ trễ hạn giải quyết" : "Ca hỗ trợ trễ hạn phản hồi đầu";
        var body = resolveLate
            ? $"Một yêu cầu hỗ trợ mức ưu tiên {ticket.Priority} đã quá hạn giải quyết."
            : $"Một yêu cầu hỗ trợ mức ưu tiên {ticket.Priority} đã quá hạn phản hồi đầu tiên.";

        if (ticket.AssigneeUserId is { } assignee)
        {
            await notifications.NotifyUserAsync(OpsNotificationType.TicketOverdue, assignee, title, body, "SupportTicket", ticket.Id, ct);
            return;
        }

        // Chưa ai nhận: báo người điều phối, không đổ lên mọi nhân viên.
        await notifications.NotifyCapabilityAsync(
            OpsNotificationType.TicketOverdue, OpsCapability.ManageTickets, title, body, "SupportTicket", ticket.Id, new[] { ticket.RequesterUserId }, ct);
    }
}
