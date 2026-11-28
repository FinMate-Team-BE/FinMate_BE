using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Monitoring;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98 (D16, S9 sửa 2026-11-29): chỉ kiểm năm của (hôm nay VN + 90 ngày).</summary>
public class DataRequestHolidayMonitorSourceTests
{
    private static readonly DataRequestHoliday[] Empty = [];
    private static readonly DataRequestHoliday Tet2027 = new() { Name = "Tết 2027", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) };

    [Fact]
    public void On28November2026_AnEmptyListDemandsOnly2027()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 11, 28), Empty).Should().Equal(2027);

    [Fact]
    public void On15December2026_AnEmptyListDemands2027()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 12, 15), Empty).Should().Equal(2027);

    [Fact]
    public void On15June2027_AnEmptyListDemands2027()
        => DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2027, 6, 15), Empty).Should().Equal(2027);

    [Fact]
    public void WithA2027HolidayRange_NothingIsDemanded()
    {
        DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2026, 11, 28), [Tet2027]).Should().BeEmpty();
        DataRequestHolidayMonitorSource.YearsMissingHolidays(new DateOnly(2027, 6, 15), [Tet2027]).Should().BeEmpty();
    }

    [Fact]
    public async Task RaisesANormalIncidentForTheMissingYear_ResolvesTheOthers()
    {
        var incidents = await RunAsync(new DataRequestSettings(), new DateTimeOffset(2026, 11, 28, 3, 0, 0, TimeSpan.Zero));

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
