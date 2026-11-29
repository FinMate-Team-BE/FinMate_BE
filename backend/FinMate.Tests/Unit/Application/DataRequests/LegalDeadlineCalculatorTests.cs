using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.DataRequests;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98 (D2): ngày nhận không tính, hạn là cuối ngày thứ N giờ VN.</summary>
public class LegalDeadlineCalculatorTests
{
    private static readonly DeadlineRule TwoWorking = new() { Days = 2, Unit = DeadlineUnits.WorkingDays };
    private static readonly DeadlineRule TwentyCalendar = new() { Days = 20, Unit = DeadlineUnits.CalendarDays };
    private static readonly DataRequestHoliday[] NoHolidays = [];
    private static readonly DateOnly[] NoExtra = [];

    private static DateTimeOffset Vn(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, TimeSpan.FromHours(7));

    private static DateTimeOffset EndOfVnDay(int y, int m, int d) => new DateTimeOffset(y, m, d, 16, 59, 59, TimeSpan.Zero).AddTicks(9_999_990);

    [Fact]
    public void TheDeadlineIsTheLastMicrosecondOfTheVietnameseDay_AtOffsetZero()
    {
        var due = LegalDeadlineCalculator.Due(Vn(2026, 12, 1, 10, 0), TwentyCalendar, NoHolidays, NoExtra);

        due.Should().Be(EndOfVnDay(2026, 12, 21));
        due.Offset.Should().Be(TimeSpan.Zero);
        (due.Ticks % 10).Should().Be(0, "Postgres giữ micro giây");
    }

    [Fact]
    public void AReceiptAt2330Vietnam_Is1630Utc_AndStillCountsAsTheSameVietnameseDay()
    {
        var receivedAt = Vn(2026, 12, 1, 23, 30);
        receivedAt.UtcDateTime.Should().Be(new DateTime(2026, 12, 1, 16, 30, 0, DateTimeKind.Utc));

        LegalDeadlineCalculator.Due(receivedAt, TwentyCalendar, NoHolidays, NoExtra).Should().Be(EndOfVnDay(2026, 12, 21));
        LegalDeadlineCalculator.Due(receivedAt.AddMinutes(31), TwentyCalendar, NoHolidays, NoExtra).Should().Be(EndOfVnDay(2026, 12, 22), "00:01 VN là ngày hôm sau");
    }

    [Fact]
    public void CalendarDays_IgnoreWeekendsAndHolidays()
    {
        DataRequestHoliday[] tet = [new() { Name = "Tết", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) }];

        LegalDeadlineCalculator.Due(Vn(2027, 2, 1, 9, 0), TwentyCalendar, tet, NoExtra).Should().Be(EndOfVnDay(2027, 2, 21));
    }

    public static TheoryData<DateTimeOffset, DateOnly> WorkingDayCases => new()
    {
        // Thứ Hai 30/11/2026 → thứ Ba, thứ Tư.
        { Vn(2026, 11, 30, 10, 0), new DateOnly(2026, 12, 2) },
        // Thứ Sáu 27/11/2026 16:00 VN → thứ Hai, thứ Ba.
        { Vn(2026, 11, 27, 16, 0), new DateOnly(2026, 12, 1) },
        // Thứ Sáu 23:30 VN là 16:30 UTC cùng ngày: vẫn là thứ Sáu.
        { Vn(2026, 11, 27, 23, 30), new DateOnly(2026, 12, 1) },
        // Thứ Bảy 00:30 VN là thứ Sáu 17:30 UTC: ngày nhận là thứ Bảy, ngày 1 là thứ Hai.
        { Vn(2026, 11, 28, 0, 30), new DateOnly(2026, 12, 1) },
        // Chủ nhật → thứ Hai, thứ Ba.
        { Vn(2026, 11, 29, 20, 0), new DateOnly(2026, 12, 1) },
    };

    [Theory]
    [MemberData(nameof(WorkingDayCases))]
    public void WorkingDays_SkipTheWeekend(DateTimeOffset receivedAt, DateOnly expected)
        => LegalDeadlineCalculator.Due(receivedAt, TwoWorking, NoHolidays, NoExtra).Should().Be(LegalDeadlineCalculator.EndOfDay(expected));

    [Fact]
    public void WorkingDays_SkipAHolidayRange()
    {
        DataRequestHoliday[] tet = [new() { Name = "Tết", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) }];

        // Nhận thứ Năm 4/2/2027: Tết 5–11/2 (thứ Sáu → thứ Năm), ngày 1 là thứ Sáu 12/2, ngày 2 là thứ Hai 15/2.
        LegalDeadlineCalculator.DueDate(new DateOnly(2027, 2, 4), TwoWorking, tet, NoExtra).Should().Be(new DateOnly(2027, 2, 15));
    }

    [Fact]
    public void WorkingDays_CountAMakeUpSaturday()
    {
        // Nhận thứ Năm 18/2/2027; thứ Bảy 20/2 làm bù: ngày 1 thứ Sáu 19, ngày 2 thứ Bảy 20.
        LegalDeadlineCalculator.DueDate(new DateOnly(2027, 2, 18), TwoWorking, NoHolidays, [new DateOnly(2027, 2, 20)])
            .Should().Be(new DateOnly(2027, 2, 20));
    }

    [Fact]
    public void ABrokenHolidayList_DoesNotHang_AndFallsBackToAnEarlyDeadline()
    {
        DataRequestHoliday[] everything = Enumerable.Range(0, 40)
            .Select(i => new DataRequestHoliday { Name = $"x{i}", Start = new DateOnly(2027, 1, 1).AddDays(i * 15), End = new DateOnly(2027, 1, 1).AddDays(i * 15 + 14) })
            .ToArray();

        LegalDeadlineCalculator.DueDate(new DateOnly(2026, 12, 31), TwoWorking, everything, NoExtra).Should().Be(new DateOnly(2027, 1, 2));
    }
}
