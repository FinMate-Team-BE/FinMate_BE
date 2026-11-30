using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Monitoring;
using FinMate.Domain.Enums;

namespace FinMate.Application.DataRequests;

/// <summary>
/// Phase 98 (D15, S6): yêu cầu xoá đã tới lịch mà lần chạy <c>data-deletion</c> gần nhất vẫn chưa xoá được → sự cố High ngay sau lần thất bại đầu tiên
/// (gồm cả trường hợp job không chạy). Hết yêu cầu kẹt thì tự đóng. Tiêu đề không có id hay người dùng; chi tiết (chỉ Admin) chỉ có số đếm và lịch sớm nhất.
/// </summary>
public sealed class DataDeletionMonitorSource(IDataDeletionRequestRepository deletions, IIncidentService incidents) : IMonitorSource
{
    public const string Fingerprint = "data_deletion:stuck";

    public async Task RunAsync(MonitoringSettings settings, DateTimeOffset now, CancellationToken ct = default)
    {
        var (count, earliest) = await deletions.CountPendingScheduledBeforeAsync(DataDeletionRunClock.LastRunMark(now), ct);
        if (count == 0)
        {
            await incidents.ResolveAsync(Fingerprint, now, ct);
            return;
        }

        await incidents.RaiseAsync(
            new IncidentSignal(Fingerprint, IncidentSource.Job, MonitoredServices.DataRequests.Key, IncidentSeverity.High,
                "Xoá dữ liệu tài khoản bị kẹt", $"pending={count} earliestScheduled={earliest:O}"),
            1, now, ct);
    }
}

/// <summary>Mốc của lần chạy <c>data-deletion</c> (03:00 VN) gần nhất đã qua, cộng 30 phút cho job chạy xong. Hàm thuần.</summary>
public static class DataDeletionRunClock
{
    public static readonly TimeSpan RunFinishedAt = new(3, 30, 0);

    public static DateTimeOffset LastRunMark(DateTimeOffset now)
    {
        var local = VietnamTime.ToLocal(now);
        var today = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, VietnamTime.Offset) + RunFinishedAt;
        return (local >= today ? today : today.AddDays(-1)).ToUniversalTime();
    }
}
