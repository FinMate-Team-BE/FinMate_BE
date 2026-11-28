using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Monitoring;
using FinMate.Domain.Enums;

namespace FinMate.Application.DataRequests;

/// <summary>
/// Phase 98 (D16, S9): mọi năm giao với [hôm nay VN, hôm nay + 90 ngày] phải có ít nhất một khoảng nghỉ trong <c>dataRequests.holidays</c>;
/// thiếu → sự cố Normal <c>data_requests:holidays:{năm}</c>, có rồi → tự đóng. Chỉ kiểm khi có mốc tính theo ngày làm việc.
/// Thiếu ngày nghỉ làm hạn ra sớm hơn (an toàn), nên đây là nhắc việc, không phải sự cố nặng.
/// </summary>
public sealed class DataRequestHolidayMonitorSource(ISystemConfigProvider config, IIncidentService incidents) : IMonitorSource
{
    public const int LookaheadDays = 90;
    public const string FingerprintPrefix = "data_requests:holidays:";

    public async Task RunAsync(MonitoringSettings settings, DateTimeOffset now, CancellationToken ct = default)
    {
        var dataRequests = (await config.GetAsync(ct)).Document.DataRequests;
        var today = VietnamTime.DateOf(now);
        var missing = UsesWorkingDays(dataRequests.Deadlines) ? YearsMissingHolidays(today, dataRequests.Holidays) : [];

        // Năm trước cũng được đóng: sự cố của năm đã trôi khỏi cửa sổ không được treo mãi.
        for (var year = today.Year - 1; year <= today.AddDays(LookaheadDays).Year; year++)
        {
            if (missing.Contains(year))
            {
                await incidents.RaiseAsync(new IncidentSignal($"{FingerprintPrefix}{year}", IncidentSource.Job, MonitoredServices.DataRequests.Key, IncidentSeverity.Normal,
                    $"Chưa nhập ngày nghỉ năm {year} cho hạn yêu cầu dữ liệu cá nhân", null), 1, now, ct);
            }
            else
            {
                await incidents.ResolveAsync($"{FingerprintPrefix}{year}", now, ct);
            }
        }
    }

    /// <summary>Các năm giao với [<paramref name="today"/>, +90 ngày] mà không có khoảng nghỉ nào chạm vào năm đó. Hàm thuần.</summary>
    public static IReadOnlyList<int> YearsMissingHolidays(DateOnly today, IReadOnlyList<DataRequestHoliday> holidays)
    {
        var missing = new List<int>();
        for (var year = today.Year; year <= today.AddDays(LookaheadDays).Year; year++)
        {
            if (!holidays.Any(h => h.Start.Year <= year && h.End.Year >= year))
            {
                missing.Add(year);
            }
        }

        return missing;
    }

    private static bool UsesWorkingDays(DataRequestDeadlines d)
        => new[] { d.Acknowledge, d.Access, d.Erasure, d.Other }.Any(r => r.Unit == DeadlineUnits.WorkingDays);
}
