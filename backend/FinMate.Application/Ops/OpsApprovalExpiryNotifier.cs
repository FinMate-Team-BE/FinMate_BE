using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;

namespace FinMate.Application.Ops;

/// <summary>
/// Đề xuất việc nhạy cảm sống 7 ngày. Hết hạn là SUY RA (<c>ExpiresAt</c> đã qua mà vẫn Pending), không có lúc nào đổi trạng thái để bắt, nên một
/// đề xuất bị bỏ quên chỉ lặng lẽ chết. Chạy theo lịch: báo người đề xuất và những người duyệt được. Mỗi đề xuất báo MỘT lần, kể cả khi đã đọc:
/// dấu <c>approval_expired</c> trong <c>ops_notification_marks</c> không sớm hơn mốc hết hạn thì coi như đã báo.
/// </summary>
public interface IOpsApprovalExpiryNotifier
{
    /// <returns>Số đề xuất vừa được báo.</returns>
    Task<int> NotifyAsync(DateTimeOffset now, CancellationToken ct = default);
}

public sealed class OpsApprovalExpiryNotifier(IOpsRepository ops, IOpsNotificationService notifications, IOpsNotificationRepository marks) : IOpsApprovalExpiryNotifier
{
    private const int MaxPerRun = 200;

    public async Task<int> NotifyAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var sent = 0;
        // Chỉ đề xuất chưa báo: đề xuất hết hạn vẫn Pending mãi, lọc sau khi lấy N bản cũ nhất thì bản tồn chiếm hết chỗ.
        foreach (var approval in await ops.ListExpiredPendingNotNotifiedAsync(now, MaxPerRun, ct))
        {
            if (!await marks.TryMarkAsync(OpsNotificationMarkKinds.ApprovalExpired, approval.Id, approval.ExpiresAt, now, ct))
            {
                continue;
            }

            // Không có tên khách hay lý do: chỉ loại việc.
            const string title = "Đề xuất đã hết hạn";
            var body = $"Đề xuất {OpsApprovalService.TypeLabel(approval.Type)} đã hết hạn mà chưa ai duyệt.";
            if (approval.RequestedByUserId is { } proposer)
            {
                await notifications.NotifyUserAsync(OpsNotificationType.ApprovalProblem, proposer, title, body, "OpsApproval", approval.Id, ct);
            }

            await notifications.NotifyCapabilityAsync(
                OpsNotificationType.ApprovalProblem, OpsCapability.DecideApprovals, title, body, "OpsApproval", approval.Id,
                new[] { approval.RequestedByUserId ?? Guid.Empty, approval.TargetId }, ct);
            sent++;
        }

        return sent;
    }
}
