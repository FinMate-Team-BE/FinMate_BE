using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.ForecastConfig;

/// <summary>
/// "Cũ" của bản nháp tham số dự báo không phải trạng thái lưu: nó suy ra từ <c>base_version</c> khác phiên bản đang chạy. Nên không có lúc nào để bắt
/// khi nó xảy ra ngoài chính lúc phiên bản mới xuất hiện: Admin lưu hoặc hoàn tác cấu hình, hoặc một bản nháp khác được duyệt. Cả hai đường gọi chung chỗ này
/// để người soạn biết bản của mình phải làm lại thay vì tới lúc gửi duyệt mới thấy lỗi.
/// Gọi SAU khi phiên bản mới đã lưu, nên không bao giờ ném: lỗi (vd đọc danh sách nháp) chỉ ghi log tên kiểu lỗi (review PR #61, P2-5).
/// </summary>
internal static class ForecastDraftStaleNotifier
{
    private const int MaxDrafts = 200;

    public static async Task NotifyAuthorsAsync(
        IOpsNotificationService notifications, ISystemConfigRepository repository, int activeVersion, Guid? exceptDraftId, ILogger? logger, CancellationToken ct)
    {
        try
        {
            await NotifyAsync(notifications, repository, activeVersion, exceptDraftId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Could not notify authors of stale forecast drafts ({ErrorType})", ex.GetType().Name);
        }
    }

    private static async Task NotifyAsync(
        IOpsNotificationService notifications, ISystemConfigRepository repository, int activeVersion, Guid? exceptDraftId, CancellationToken ct)
    {
        foreach (var status in new[] { SystemConfigStatus.Draft, SystemConfigStatus.PendingApproval })
        {
            var (drafts, _) = await repository.ListDraftsAsync(SystemConfigNames.App, ForecastConfigSections.Scope, status, 0, MaxDrafts, ct);
            foreach (var draft in drafts.Where(d => d.Id != exceptDraftId && (d.BaseVersion ?? 0) != activeVersion))
            {
                await notifications.NotifyUserAsync(
                    OpsNotificationType.DraftStale, draft.CreatedBy,
                    "Bản nháp của bạn đã cũ",
                    "Cấu hình dự báo vừa có phiên bản mới nên bản nháp tham số dự báo của bạn không còn duyệt được. Làm lại từ bản mới.",
                    "ForecastConfigDraft", draft.Id, ct);
            }
        }
    }
}
