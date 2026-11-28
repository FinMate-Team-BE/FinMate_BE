using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence.Seed;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98: lịch xoá (S1), mốc lần chạy xoá gần nhất (S6), công thức backfill (iii) và trạng thái hạn.</summary>
public class DataRequestScheduleTests
{
    private static DateTimeOffset Vn(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, TimeSpan.FromHours(7));

    [Fact]
    public void HardDeleteIsTheDeadlineMinusTheSafetyDays()
    {
        var due = LegalDeadlineCalculator.EndOfDay(new DateOnly(2026, 12, 21));

        DataRequestSchedule.HardDeleteAt(due, new DataRequestSettings()).Should().Be(LegalDeadlineCalculator.EndOfDay(new DateOnly(2026, 12, 18)));
    }

    [Theory]
    [InlineData(4, 0, 0)]    // 04:00 VN → 03:30 hôm nay
    [InlineData(3, 30, 0)]   // đúng 03:30 → hôm nay
    [InlineData(3, 29, -1)]  // 03:29 → 03:30 hôm qua (job có thể đang chạy)
    [InlineData(0, 10, -1)]
    [InlineData(23, 59, 0)]
    public void LastDeletionRunMark_Is0330VietnamToday_OrYesterday(int hour, int minute, int dayOffset)
    {
        var now = Vn(2026, 12, 19, hour, minute);

        DataDeletionRunClock.LastRunMark(now).Should().Be(Vn(2026, 12, 19, 3, 30).AddDays(dayOffset));
        DataDeletionRunClock.LastRunMark(now).Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Backfill_KeepsTheEarlierOfOldAndNew_ButNeverBeforeTheFloor()
    {
        var floor = Vn(2026, 12, 5, 23, 59);

        // Xin 2 ngày trước: lịch cũ ngày 28, lịch mới ngày 15 → 15.
        DataRequestBackfill.NewSchedule(Vn(2026, 12, 26, 10, 0), Vn(2026, 12, 15, 23, 59), floor).Should().Be(Vn(2026, 12, 15, 23, 59));
        // Xin 15 ngày trước: lịch mới ngày 2 (đã qua) → mốc sàn.
        DataRequestBackfill.NewSchedule(Vn(2026, 12, 13, 10, 0), Vn(2026, 12, 2, 23, 59), floor).Should().Be(floor);
        // Lịch cũ sớm hơn lịch mới (không thể với 30 > 17, nhưng công thức vẫn giữ lịch cũ).
        DataRequestBackfill.NewSchedule(Vn(2026, 12, 10, 0, 0), Vn(2026, 12, 20, 0, 0), floor).Should().Be(Vn(2026, 12, 10, 0, 0));
    }

    [Fact]
    public void DueState_FlagsOverdueAndDueSoon_OnlyForOpenRequests()
    {
        var now = Vn(2026, 12, 10, 12, 0);
        var request = new DataSubjectRequest { Status = DataSubjectRequestStatus.Open, CompleteDueAt = now.AddHours(10) };

        DataRequestDueState.Of(request, now, 24).Should().Be((false, true));
        DataRequestDueState.Of(request, now, 5).Should().Be((false, false));
        var ackLate = new DataSubjectRequest { Status = DataSubjectRequestStatus.Open, CompleteDueAt = now.AddDays(9), AckDueAt = now.AddHours(-1) };
        DataRequestDueState.Of(ackLate, now, 24).Should().Be((true, false), "mốc tiếp nhận đã qua mà chưa tiếp nhận");
        ackLate.AcknowledgedAt = now.AddHours(-2);
        DataRequestDueState.Of(ackLate, now, 24).Should().Be((false, false));
        request.Status = DataSubjectRequestStatus.Completed;
        request.CompleteDueAt = now.AddDays(-3);
        DataRequestDueState.Of(request, now, 24).Should().Be((false, false));
    }
}
