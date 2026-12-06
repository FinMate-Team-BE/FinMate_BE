namespace FinMate.Application.Ops;

/// <summary>Loại dấu "đã báo" trong <c>ops_notification_marks</c>. Đổi chuỗi là mất dấu cũ và báo lại mọi mục.</summary>
public static class OpsNotificationMarkKinds
{
    public const string TicketOverdue = "ticket_overdue";
    public const string ApprovalExpired = "approval_expired";
}
