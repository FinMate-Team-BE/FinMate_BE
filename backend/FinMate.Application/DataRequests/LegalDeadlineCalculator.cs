using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;

namespace FinMate.Application.DataRequests;

/// <summary>
/// Hạn của một yêu cầu dữ liệu cá nhân (Phase 98, D2). Hàm thuần: không đọc đồng hồ hay cấu hình, mọi thứ truyền vào.
/// Ngày tính theo giờ Việt Nam (UTC+7 cố định); ngày nhận không tính; hạn là 23:59:59.999999 VN của ngày thứ N.
/// <c>calendarDays</c> không xét ngày nghỉ. <c>workingDays</c> đếm thứ Hai–Sáu không thuộc khoảng nghỉ, cộng các ngày làm bù.
/// Danh sách nghỉ thiếu thì hạn ra sớm hơn thực tế, tức sai về phía an toàn.
/// </summary>
public static class LegalDeadlineCalculator
{
    /// <summary>Chặn vòng lặp khi danh sách nghỉ sai (ví dụ cả năm là ngày nghỉ).</summary>
    private const int MaxDaysScanned = 400;

    /// <summary>Postgres lưu tới micro giây; hạn phải đọc ra đúng như đã tính.</summary>
    private static readonly TimeSpan OneMicrosecond = TimeSpan.FromTicks(10);

    public static DateTimeOffset Due(DateTimeOffset receivedAt, DeadlineRule rule, IReadOnlyList<DataRequestHoliday> holidays, IReadOnlyList<DateOnly> extraWorkingDays)
        => EndOfDay(DueDate(VietnamTime.DateOf(receivedAt), rule, holidays, extraWorkingDays));

    public static DateTimeOffset Due(DateTimeOffset receivedAt, DeadlineRule rule, DataRequestSettings settings)
        => Due(receivedAt, rule, settings.Holidays, settings.ExtraWorkingDays);

    /// <summary>Ngày VN thứ N sau ngày nhận theo quy tắc.</summary>
    public static DateOnly DueDate(DateOnly receivedOn, DeadlineRule rule, IReadOnlyList<DataRequestHoliday> holidays, IReadOnlyList<DateOnly> extraWorkingDays)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rule.Days, 1);
        if (rule.Unit != DeadlineUnits.WorkingDays)
        {
            return receivedOn.AddDays(rule.Days);
        }

        var day = receivedOn;
        var counted = 0;
        for (var scanned = 0; scanned < MaxDaysScanned; scanned++)
        {
            day = day.AddDays(1);
            if (IsWorkingDay(day, holidays, extraWorkingDays) && ++counted == rule.Days)
            {
                return day;
            }
        }

        // Không thể xảy ra với cấu hình đã qua validator; vẫn trả một hạn (sớm) thay vì treo hay ném lỗi trên đường xoá tài khoản.
        return receivedOn.AddDays(rule.Days);
    }

    public static bool IsWorkingDay(DateOnly day, IReadOnlyList<DataRequestHoliday> holidays, IReadOnlyList<DateOnly> extraWorkingDays)
    {
        if (extraWorkingDays.Contains(day))
        {
            return true;
        }

        return day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
            && !holidays.Any(h => day >= h.Start && day <= h.End);
    }

    /// <summary>23:59:59.999999 giờ VN của ngày đó, ở offset 0.</summary>
    public static DateTimeOffset EndOfDay(DateOnly day) => VietnamTime.DayRange(day).End - OneMicrosecond;
}
