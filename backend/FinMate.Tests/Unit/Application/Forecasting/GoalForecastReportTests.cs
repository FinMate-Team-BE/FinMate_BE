using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class GoalForecastReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid GoalId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function233", typeof(GoalForecastReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ForecastAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly today = VietnamTime.Today();
        long? deadlineDays = d.InputNullableLong("deadlineDaysFromNow");
        SavingGoal goal = new()
        {
            Id = GoalId,
            UserId = UserId,
            TargetCents = d.Input.GetProperty("targetCents").GetInt64(),
            SavedCents = d.Input.GetProperty("savedCents").GetInt64(),
            Deadline = deadlineDays is { } days ? new DateTimeOffset(today.AddDays((int)days).ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset) : null,
            CreatedAt = DateTimeOffset.UtcNow.AddYears(-2),
        };
        long monthly = d.Input.GetProperty("monthlyContributionCents").GetInt64();
        DateOnly currentMonth = new(today.Year, today.Month, 1);
        List<GoalContribution> contributions = monthly == 0 ? [] :
            [.. Enumerable.Range(1, 24).Select(i => new GoalContribution
            {
                Id = Guid.NewGuid(),
                SavingGoalId = GoalId,
                UserId = UserId,
                AmountCents = monthly,
                ContributedAt = new DateTimeOffset(currentMonth.AddMonths(-i).AddDays(1).ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset),
            })];
        Mock<ISavingGoalRepository> goals = new();
        goals.Setup(g => g.GetContributionsSinceAsync(GoalId, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(contributions);
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        GoalForecastService service = new(goals.Object, config.Object);

        GoalForecast forecast = await service.ForecastAsync(goal, goal.TargetCents);

        forecast.Status.Should().Be(d.ExpectedString("status"));
        forecast.RemainingCents.Should().Be(d.Expected.GetProperty("remaining").GetInt64());
        forecast.AverageMonthlyCents.Should().Be(monthly);
        forecast.IsScenario.Should().BeFalse();
        forecast.RequiredMonthlyCents.HasValue.Should().Be(d.Expected.GetProperty("hasRequired").GetBoolean());
    }
}
