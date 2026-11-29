using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98 (D1, S1, S2, S7): mặc định và giới hạn của cấu hình yêu cầu dữ liệu cá nhân.</summary>
public class DataRequestSettingsTests
{
    private readonly SystemConfigDocumentValidator _validator = new();

    [Fact]
    public void Defaults_AreTheApprovedPlaceholders()
    {
        var settings = new SystemConfigDocument().DataRequests;

        settings.Deadlines.Acknowledge.Should().Be(new DeadlineRule { Days = 2, Unit = DeadlineUnits.WorkingDays });
        settings.Deadlines.Access.Should().Be(new DeadlineRule { Days = 10, Unit = DeadlineUnits.CalendarDays });
        settings.Deadlines.Erasure.Should().Be(new DeadlineRule { Days = 20, Unit = DeadlineUnits.CalendarDays });
        settings.Deadlines.Other.Should().Be(new DeadlineRule { Days = 10, Unit = DeadlineUnits.CalendarDays });
        settings.ErasureSafetyDays.Should().Be(3);
        settings.DueSoonHours.Should().Be(24);
        settings.AlertRetryHours.Should().Be(24);
        settings.CustomerLookupsPerHour.Should().Be(20);
        settings.StaffCreatesPerHour.Should().Be(30);
        settings.Holidays.Should().BeEmpty("hệ thống không tự khẳng định lịch nghỉ");
        settings.ExtraWorkingDays.Should().BeEmpty();
        _validator.Validate(new SystemConfigDocument()).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AStoredConfigWrittenBeforePhase98_ReadsWithTheDefaults()
    {
        var doc = JsonSerializer.Deserialize<SystemConfigDocument>("""{"features":{"groups":true}}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        doc.DataRequests.Deadlines.Erasure.Days.Should().Be(20);
    }

    [Fact]
    public void HolidaysAndUnitsRoundTripThroughJson()
    {
        var doc = JsonSerializer.Deserialize<SystemConfigDocument>(
            """{"dataRequests":{"deadlines":{"erasure":{"days":15,"unit":"workingDays"}},"holidays":[{"name":"Tết","start":"2027-02-05","end":"2027-02-11"}],"extraWorkingDays":["2027-02-20"]}}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        doc.DataRequests.Deadlines.Erasure.Should().Be(new DeadlineRule { Days = 15, Unit = DeadlineUnits.WorkingDays });
        doc.DataRequests.Deadlines.Access.Days.Should().Be(10, "mốc không gửi lên giữ mặc định");
        doc.DataRequests.Holidays.Should().ContainSingle(h => h.Start == new DateOnly(2027, 2, 5) && h.End == new DateOnly(2027, 2, 11));
        _validator.Validate(doc).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(5, 7)]
    [InlineData(20, -1)]
    public void SafetyDays_MustBeSmallerThanTheErasureDeadline(int erasureDays, int safetyDays)
    {
        var settings = new DataRequestSettings
        {
            Deadlines = new DataRequestDeadlines { Erasure = new DeadlineRule { Days = erasureDays, Unit = DeadlineUnits.CalendarDays } },
            ErasureSafetyDays = safetyDays,
        };

        _validator.Validate(new SystemConfigDocument { DataRequests = settings }).Errors.Should().ContainSingle()
            .Which.PropertyName.Should().Contain(nameof(DataRequestSettings.ErasureSafetyDays));
    }

    public static TheoryData<DataRequestSettings> Invalid => new()
    {
        new DataRequestSettings { Deadlines = new DataRequestDeadlines { Access = new DeadlineRule { Days = 0, Unit = DeadlineUnits.CalendarDays } } },
        new DataRequestSettings { Deadlines = new DataRequestDeadlines { Other = new DeadlineRule { Days = 61, Unit = DeadlineUnits.CalendarDays } } },
        new DataRequestSettings { Deadlines = new DataRequestDeadlines { Acknowledge = new DeadlineRule { Days = 2, Unit = "hours" } } },
        new DataRequestSettings { DueSoonHours = 0 },
        new DataRequestSettings { AlertRetryHours = 0 },
        new DataRequestSettings { AlertRetryHours = 169 },
        new DataRequestSettings { CustomerLookupsPerHour = 0 },
        new DataRequestSettings { StaffCreatesPerHour = 0 },
        new DataRequestSettings { StaffCreatesPerHour = 501 },
        new DataRequestSettings { Holidays = [new DataRequestHoliday { Name = "Sai", Start = new DateOnly(2027, 2, 11), End = new DateOnly(2027, 2, 5) }] },
        new DataRequestSettings { Holidays = [new DataRequestHoliday { Name = "Dài", Start = new DateOnly(2027, 1, 1), End = new DateOnly(2027, 1, 20) }] },
        new DataRequestSettings { Holidays = [new DataRequestHoliday { Name = "", Start = new DateOnly(2027, 1, 1), End = new DateOnly(2027, 1, 1) }] },
        new DataRequestSettings
        {
            Holidays =
            [
                new DataRequestHoliday { Name = "A", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) },
                new DataRequestHoliday { Name = "B", Start = new DateOnly(2027, 2, 11), End = new DateOnly(2027, 2, 12) },
            ],
        },
        new DataRequestSettings { ExtraWorkingDays = [new DateOnly(2027, 2, 17)] },   // thứ Tư
        new DataRequestSettings
        {
            Holidays = [new DataRequestHoliday { Name = "Tết", Start = new DateOnly(2027, 2, 5), End = new DateOnly(2027, 2, 11) }],
            ExtraWorkingDays = [new DateOnly(2027, 2, 6)],   // thứ Bảy nằm trong Tết
        },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void InvalidSettings_AreRejectedWithOneError(DataRequestSettings settings)
        => _validator.Validate(new SystemConfigDocument { DataRequests = settings }).Errors.Should().ContainSingle();
}
