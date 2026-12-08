using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class WeeklyDigestReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly string[] Names = ["A", "B", "C", "D"];

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function247", typeof(WeeklyDigestReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SendAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        int risky = (int)d.Input.GetProperty("riskyBudgetCount").GetInt64();
        List<BudgetForecastDto> budgets = [.. Enumerable.Range(0, risky)
            .Select(i => new BudgetForecastDto(Guid.NewGuid(), null, Names[i], 1_000_000, 900_000, 1_200_000, 150 - (i * 10), "at_risk", 0, 5, "habit"))];
        List<SavingGoal> goals = [];
        if (d.InputBool("hasGoal"))
        {
            goals.Add(new SavingGoal { Name = "Quỹ", TargetCents = d.Input.GetProperty("goalTargetCents").GetInt64(), SavedCents = d.Input.GetProperty("goalSavedCents").GetInt64() });
        }

        Mock<IBudgetForecastService> budgetService = new();
        budgetService.Setup(b => b.GetAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(budgets);
        Mock<ISavingGoalRepository> goalRepo = new();
        goalRepo.Setup(g => g.GetListForUserAsync(UserId, SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(goals);
        Mock<IForecastAlertDispatcher> dispatcher = new();
        ForecastAlertRequest? sent = null;
        dispatcher.Setup(x => x.RaiseAsync(It.IsAny<ForecastAlertRequest>(), It.IsAny<CancellationToken>()))
            .Callback<ForecastAlertRequest, CancellationToken>((r, _) => sent = r).ReturnsAsync(new ForecastAlert());
        WeeklyDigestService service = new(budgetService.Object, goalRepo.Object, dispatcher.Object);

        bool result = await service.SendAsync(UserId);

        result.Should().BeTrue();
        sent!.Body.Should().Be(d.ExpectedString("body"));
        sent.Data["riskyBudgets"].Should().Be(risky.ToString());
    }
}
