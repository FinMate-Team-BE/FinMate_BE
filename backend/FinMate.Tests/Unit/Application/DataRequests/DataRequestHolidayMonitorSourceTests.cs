using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Monitoring;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98 (D16, S9): mọi năm giao với [hôm nay VN, hôm nay + 90 ngày] phải có ít nhất một khoảng nghỉ.</summary>
public class DataRequestHolidayMonitorSourceTests
{
    private static readonly DataRequestHoliday National2026 = new() { Name = "Quốc khánh 2026", Start = new DateOnly(2026, 9, 1), End = new DateOnly(2026, 9, 2) };
    private static readonly DataRequestHoliday Tet2027 = new() { Name = "Tết 2027", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) };

    [Fact]
    public void On28November2026_OnlyTheNextYearIsDemanded()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 11, 28), [National2026]).Should().Equal(2027);

    [Fact]
    public void On15June2027_NothingIsDemanded()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2027, 6, 15), [Tet2027]).Should().BeEmpty();

    [Fact]
    public void AnEmptyList_DemandsEveryYearInTheWindow()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 11, 28), []).Should().Equal(2026, 2027);

    [Fact]
    public void ARangeCrossingNewYear_CountsForBothYears()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 12, 20),
            [new DataRequestHoliday { Name = "Nghỉ chuyển năm", Start = new DateOnly(2026, 12, 31), End = new DateOnly(2027, 1, 1) }]).Should().BeEmpty();

    [Fact]
    public async Task RaisesANormalIncidentForTheMissingYear_ResolvesTheOthers()
    {
        var incidents = await RunAsync(new DataRequestSettings { Holidays = [National2026] }, new DateTimeOffset(2026, 11, 28, 3, 0, 0, TimeSpan.Zero));

        incidents.Verify(i => i.RaiseAsync(It.Is<IncidentSignal>(s => s.Fingerprint == "data_requests:holidays:2027" && s.Severity == IncidentSeverity.Normal),
            1, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        incidents.Verify(i => i.ResolveAsync("data_requests:holidays:2026", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        incidents.Verify(i => i.RaiseAsync(It.Is<IncidentSignal>(s => s.Fingerprint != "data_requests:holidays:2027"), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task WithoutAnyWorkingDayDeadline_NothingIsDemanded()
    {
        var calendarOnly = new DataRequestSettings
        {
            Deadlines = new DataRequestDeadlines { Acknowledge = new DeadlineRule { Days = 2, Unit = DeadlineUnits.CalendarDays } },
        };

        var incidents = await RunAsync(calendarOnly, new DateTimeOffset(2026, 11, 28, 3, 0, 0, TimeSpan.Zero));

        incidents.Verify(i => i.RaiseAsync(It.IsAny<IncidentSignal>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static async Task<Mock<IIncidentService>> RunAsync(DataRequestSettings settings, DateTimeOffset now)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument { DataRequests = settings }, null));
        var incidents = new Mock<IIncidentService>();
        await new DataRequestHolidayMonitorSource(config.Object, incidents.Object).RunAsync(new MonitoringSettings(), now);
        return incidents;
    }
}
