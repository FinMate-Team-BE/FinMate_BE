using System.Globalization;
using System.Text;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Monitoring;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.DataRequests;

public enum DataRequestAlertKind
{
    DueSoon,
    Overdue,
}

public enum DataRequestMilestone
{
    Acknowledge,
    Complete,
}

/// <summary>Một mốc cần báo của một yêu cầu. Chỉ id, loại, mốc và hạn: không có gì về khách.</summary>
public sealed record DataRequestAlert(Guid RequestId, DataSubjectRequestType Type, DataRequestMilestone Milestone, DataRequestAlertKind Kind, DateTimeOffset DueAt, Guid? AssigneeUserId)
{
    public DataRequestAlertSlot Slot => (Milestone, Kind) switch
    {
        (DataRequestMilestone.Acknowledge, DataRequestAlertKind.DueSoon) => DataRequestAlertSlot.AckDueSoon,
        (DataRequestMilestone.Acknowledge, _) => DataRequestAlertSlot.AckOverdue,
        (_, DataRequestAlertKind.DueSoon) => DataRequestAlertSlot.CompleteDueSoon,
        _ => DataRequestAlertSlot.CompleteOverdue,
    };
}

/// <summary>
/// Phase 98 (D14): email "sắp hạn" và "quá hạn" cho yêu cầu dữ liệu cá nhân. Sắp hạn → người phụ trách (chưa ai nhận → người có
/// <c>ViewDataRequestCompliance</c>); quá hạn → người phụ trách và người có <c>ViewDataRequestCompliance</c>. Mỗi mốc mỗi loại báo một lần.
/// Thứ tự: giữ dòng bằng khoá có hạn (<see cref="LeaseDuration"/>), đọc lại, gửi, rồi MỚI ghi "đã báo" cho mốc mà mọi email chứa nó đều gửi được;
/// cuối lượt bỏ khoá. Lượt chạy chết giữa chừng (hay một bước ném lỗi) không ghi "đã báo" nào chưa gửi; khoá hết hạn và lượt sau gửi lại.
/// Đổi lại có thể nhận trùng (thà trùng còn hơn sót). Một email gộp mỗi người nhận mỗi lần chạy. Dòng đã đóng không bao giờ được báo.
/// </summary>
public sealed class DataRequestDeadlineNotifier(
    IDataSubjectRequestRepository requests,
    IOpsAccessService access,
    ISystemConfigProvider config,
    IEmailSender email,
    IIncidentService incidents,
    ILogger<DataRequestDeadlineNotifier> logger,
    IOpsNotificationService? bell = null)
{
    private static readonly UserRole[] InternalRoles = [UserRole.Staff, UserRole.OpsManager, UserRole.Admin];

    /// <summary>Lâu hơn hẳn một lượt chạy, ngắn hơn khoảng cách giữa hai lượt (mỗi giờ).</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(15);

    /// <summary>Sự cố khi một mốc hết <c>alertRetryHours</c> mà vẫn còn người nhận gửi lỗi.</summary>
    public const string DeliveryIncidentFingerprint = "data_requests:alert_delivery";

    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var settings = (await config.GetAsync(ct)).Document.DataRequests;
        var candidates = await requests.ListNeedingAlertsAsync(now.AddHours(settings.DueSoonHours), ct);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var staff = await requests.ListStaffRecipientsAsync(InternalRoles, ct);
        var compliance = await HoldersAsync(staff, OpsCapability.ViewDataRequestCompliance, ct);
        var handlers = (await HoldersAsync(staff, OpsCapability.HandleDataRequests, ct)).ToDictionary(r => r.UserId);

        var leased = new List<Guid>();
        try
        {
            var alerts = await LeaseAndCollectAsync(candidates, now, settings.DueSoonHours, leased, ct);
            var outbox = BuildOutbox(alerts, handlers, compliance);
            await NotifyBellAsync(outbox, ct);
            var failedRecipients = new Dictionary<(Guid, DataRequestAlertSlot), int>();
            foreach (var (to, items) in outbox.Values)
            {
                if (!await SendAsync(to, items, ct))
                {
                    foreach (var key in items.Select(a => (a.RequestId, a.Slot)))
                    {
                        failedRecipients[key] = failedRecipients.GetValueOrDefault(key) + 1;
                    }
                }
            }

            await RecordOutcomeAsync(alerts, failedRecipients, outbox.Count > 0, now, settings, ct);
            return outbox.Count;
        }
        finally
        {
            await ReleaseLeasesAsync(leased);
        }
    }

    /// <summary>
    /// Ghi "đã báo" cho mốc mà mọi email chứa nó đều đi được. Mốc còn người nhận lỗi được để lượt sau gửi lại, trừ khi đã quá <c>alertRetryHours</c>
    /// kể từ lúc cần báo: khi đó log Error (id rút gọn, loại mốc, số người nhận lỗi), lưu sự cố, và CHỈ SAU KHI sự cố đã lưu mới ghi "đã báo" cho các mốc đó.
    /// Dừng hay lỗi giữa chừng thì các mốc bỏ cuộc chưa bị ghi, lượt sau báo lại (sự cố gom theo fingerprint nên không nhân bản) (review PR #43).
    /// </summary>
    private async Task RecordOutcomeAsync(IReadOnlyList<DataRequestAlert> alerts, IReadOnlyDictionary<(Guid, DataRequestAlertSlot), int> failedRecipients,
        bool sentAnything, DateTimeOffset now, DataRequestSettings settings, CancellationToken ct)
    {
        var retryWindow = TimeSpan.FromHours(settings.AlertRetryHours);
        var givenUp = new List<DataRequestAlert>();
        foreach (var alert in alerts)
        {
            if (!failedRecipients.TryGetValue((alert.RequestId, alert.Slot), out var failures))
            {
                await requests.MarkAlertSentAsync(alert.RequestId, alert.Slot, now, ct);
            }
            else if (now - NeededSince(alert, settings.DueSoonHours) >= retryWindow)
            {
                logger.LogError("Data request deadline email gave up after retry window: {RequestId} {Slot}, {FailedRecipients} recipient(s) failed",
                    alert.RequestId.ToString("N")[..8], alert.Slot, failures);
                givenUp.Add(alert);
            }
        }

        if (givenUp.Count == 0)
        {
            if (sentAnything && failedRecipients.Count == 0)
            {
                await incidents.ResolveAsync(DeliveryIncidentFingerprint, now, ct);
            }

            return;
        }

        await incidents.RaiseAsync(new IncidentSignal(DeliveryIncidentFingerprint, IncidentSource.Job, MonitoredServices.DataRequests.Key, IncidentSeverity.Normal,
            "Email nhắc hạn yêu cầu dữ liệu cá nhân không tới được một số người nhận", $"milestonesGivenUp={givenUp.Count}"), givenUp.Count, now, ct);
        foreach (var alert in givenUp)
        {
            await requests.MarkAlertSentAsync(alert.RequestId, alert.Slot, now, ct);
        }
    }

    /// <summary>Lúc mốc bắt đầu cần báo: sắp hạn là hạn − <c>dueSoonHours</c>, quá hạn là hạn.</summary>
    public static DateTimeOffset NeededSince(DataRequestAlert alert, int dueSoonHours)
        => alert.Kind == DataRequestAlertKind.DueSoon ? alert.DueAt.AddHours(-dueSoonHours) : alert.DueAt;

    private async Task<List<DataRequestAlert>> LeaseAndCollectAsync(IReadOnlyList<DataSubjectRequest> candidates, DateTimeOffset now, int dueSoonHours,
        List<Guid> leased, CancellationToken ct)
    {
        var alerts = new List<DataRequestAlert>();
        foreach (var candidate in candidates)
        {
            if (!await requests.TryLeaseAlertsAsync(candidate.Id, now, now + LeaseDuration, ct))
            {
                continue;   // lượt khác đang giữ
            }

            leased.Add(candidate.Id);
            if (await requests.GetUntrackedAsync(candidate.Id, ct) is { } fresh)
            {
                alerts.AddRange(AlertsFor(fresh, now, dueSoonHours));
            }
        }

        return alerts;
    }

    private static Dictionary<Guid, (DataRequestStaffRecipient To, List<DataRequestAlert> Alerts)> BuildOutbox(IEnumerable<DataRequestAlert> alerts,
        IReadOnlyDictionary<Guid, DataRequestStaffRecipient> handlers, IReadOnlyList<DataRequestStaffRecipient> compliance)
    {
        var outbox = new Dictionary<Guid, (DataRequestStaffRecipient To, List<DataRequestAlert> Alerts)>();
        foreach (var alert in alerts)
        {
            foreach (var recipient in RecipientsFor(alert, handlers, compliance))
            {
                if (!outbox.TryGetValue(recipient.UserId, out var entry))
                {
                    entry = (recipient, []);
                    outbox[recipient.UserId] = entry;
                }

                entry.Alerts.Add(alert);
            }
        }

        return outbox;
    }

    /// <summary>
    /// Chuông đi cùng email tới đúng những người nhận email. Nội dung chung cho cả "sắp hạn" lẫn "quá hạn" vì các thông báo chưa đọc của cùng một yêu cầu
    /// gộp thành một dòng (nội dung chi tiết nằm trong email và hàng đợi). Lỗi ghi chuông không bao giờ chặn email.
    /// </summary>
    private async Task NotifyBellAsync(Dictionary<Guid, (DataRequestStaffRecipient To, List<DataRequestAlert> Alerts)> outbox, CancellationToken ct)
    {
        if (bell is null)
        {
            return;
        }

        foreach (var (to, items) in outbox.Values)
        {
            foreach (var alert in items)
            {
                await bell.NotifyUserAsync(
                    OpsNotificationType.DataRequestDue, to.UserId,
                    "Yêu cầu dữ liệu cá nhân cần chú ý",
                    "Có yêu cầu dữ liệu cá nhân sắp tới hạn pháp lý hoặc đã quá hạn. Mở hàng đợi yêu cầu dữ liệu để xem.",
                    "DataSubjectRequest", alert.RequestId, ct);
            }
        }
    }

    /// <summary>Bỏ khoá kể cả khi lượt bị huỷ hay lỗi. Bỏ không được thì khoá tự hết hạn sau <see cref="LeaseDuration"/>.</summary>
    private async Task ReleaseLeasesAsync(IEnumerable<Guid> leased)
    {
        foreach (var id in leased)
        {
            try
            {
                await requests.ReleaseAlertLeaseAsync(id, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Could not release a data request alert lease: {ExceptionType}", ex.GetType().Name);
            }
        }
    }

    /// <summary>Các mốc cần báo của một dòng lúc <paramref name="now"/>. Quá hạn thay cho sắp hạn. Hàm thuần.</summary>
    public static IEnumerable<DataRequestAlert> AlertsFor(DataSubjectRequest r, DateTimeOffset now, int dueSoonHours)
    {
        if (r.Status != DataSubjectRequestStatus.Open)
        {
            yield break;
        }

        if (r.AckDueAt is { } ackDue && r.AcknowledgedAt is null
            && Kind(ackDue, now, dueSoonHours, r.AckDueSoonNotifiedAt, r.AckOverdueNotifiedAt) is { } ackKind)
        {
            yield return new DataRequestAlert(r.Id, r.Type, DataRequestMilestone.Acknowledge, ackKind, ackDue, r.AssigneeUserId);
        }

        if (Kind(r.CompleteDueAt, now, dueSoonHours, r.CompleteDueSoonNotifiedAt, r.CompleteOverdueNotifiedAt) is { } completeKind)
        {
            yield return new DataRequestAlert(r.Id, r.Type, DataRequestMilestone.Complete, completeKind, r.CompleteDueAt, r.AssigneeUserId);
        }
    }

    private static DataRequestAlertKind? Kind(DateTimeOffset due, DateTimeOffset now, int dueSoonHours, DateTimeOffset? dueSoonSent, DateTimeOffset? overdueSent)
    {
        if (due < now)
        {
            return overdueSent is null ? DataRequestAlertKind.Overdue : null;
        }

        return due <= now.AddHours(dueSoonHours) && dueSoonSent is null ? DataRequestAlertKind.DueSoon : null;
    }

    private static IEnumerable<DataRequestStaffRecipient> RecipientsFor(DataRequestAlert alert, IReadOnlyDictionary<Guid, DataRequestStaffRecipient> handlers,
        IReadOnlyList<DataRequestStaffRecipient> compliance)
    {
        var assignee = alert.AssigneeUserId is { } id && handlers.TryGetValue(id, out var found) ? found : null;
        if (alert.Kind == DataRequestAlertKind.DueSoon)
        {
            return assignee is not null ? [assignee] : compliance;
        }

        return (assignee is null ? compliance : compliance.Append(assignee)).DistinctBy(r => r.UserId);
    }

    private async Task<IReadOnlyList<DataRequestStaffRecipient>> HoldersAsync(IReadOnlyList<DataRequestStaffRecipient> staff, OpsCapability capability, CancellationToken ct)
    {
        var holders = new List<DataRequestStaffRecipient>();
        foreach (var role in staff.Select(s => s.Role).Distinct())
        {
            if (await access.HasAsync(role, capability, ct))
            {
                holders.AddRange(staff.Where(s => s.Role == role));
            }
        }

        return holders;
    }

    /// <summary>True nếu gửi được. Lỗi gửi không ném ra ngoài: mốc trong email này chỉ không được ghi "đã báo", lượt sau gửi lại.</summary>
    private async Task<bool> SendAsync(DataRequestStaffRecipient to, IReadOnlyList<DataRequestAlert> alerts, CancellationToken ct)
    {
        var (subject, body) = DataRequestDeadlineEmail.Build(alerts);
        try
        {
            return await email.SendAsync(to.Email, subject, body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Data request deadline email failed: {ExceptionType}", ex.GetType().Name);
            return false;
        }
    }
}

/// <summary>Nội dung email cố định: số yêu cầu, rồi mỗi dòng 8 ký tự đầu của id, loại, mốc, hạn giờ VN. Không email, tên hay nội dung của khách.</summary>
public static class DataRequestDeadlineEmail
{
    public static (string Subject, string Body) Build(IReadOnlyList<DataRequestAlert> alerts)
    {
        var overdue = alerts.Where(a => a.Kind == DataRequestAlertKind.Overdue).OrderBy(a => a.DueAt).ToList();
        var soon = alerts.Where(a => a.Kind == DataRequestAlertKind.DueSoon).OrderBy(a => a.DueAt).ToList();
        var subject = overdue.Count > 0
            ? $"FinMate: {overdue.Count} yêu cầu dữ liệu cá nhân đã quá hạn"
            : $"FinMate: {soon.Count} yêu cầu dữ liệu cá nhân sắp tới hạn";

        var body = new StringBuilder();
        Section(body, "Đã quá hạn", overdue);
        Section(body, "Sắp tới hạn", soon);
        body.Append("Xem và xử lý ở hàng chờ yêu cầu dữ liệu cá nhân trên web vận hành.");
        return (subject, body.ToString());
    }

    private static void Section(StringBuilder body, string title, IReadOnlyList<DataRequestAlert> alerts)
    {
        if (alerts.Count == 0)
        {
            return;
        }

        body.Append(title).Append(" (").Append(alerts.Count.ToString(CultureInfo.InvariantCulture)).Append("):\n");
        foreach (var a in alerts)
        {
            body.Append("- ").Append(a.RequestId.ToString("N")[..8]).Append(" · ").Append(TypeName(a.Type)).Append(" · ")
                .Append(a.Milestone == DataRequestMilestone.Acknowledge ? "tiếp nhận" : "hoàn thành")
                .Append(" · hạn ").Append(VietnamTime.ToLocal(a.DueAt).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)).Append(" giờ VN\n");
        }

        body.Append('\n');
    }

    private static string TypeName(DataSubjectRequestType type) => type switch
    {
        DataSubjectRequestType.Access => "cung cấp dữ liệu",
        DataSubjectRequestType.Erasure => "xoá dữ liệu",
        _ => "yêu cầu khác",
    };
}
