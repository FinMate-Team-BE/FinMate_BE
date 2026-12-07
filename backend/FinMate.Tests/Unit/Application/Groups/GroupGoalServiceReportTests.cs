using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupGoalServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function119", typeof(GroupGoalServiceReportTests).FullName!);
    [Theory, MemberData(nameof(Cases))]
    public async Task Contribute_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var goal = new SavingGoal { Id = EntityId, TargetCents = 1_000_000, SavedCents = 400_000, Name = "Trip",
            Status = Enum.Parse<SavingGoalStatus>(d.InputString("status")) };
        c.M<IGroupFinanceRepository>().Setup(r => r.GetGoalAsync(EntityId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("goalExists") ? goal : null);
        var amount = d.Input.GetProperty("amountCents").GetInt64();
        var act = () => c.Create<GroupGoalService>().ContributeAsync(new(UserId, EntityId, EntityId, amount, null));
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); goal.SavedCents.Should().Be(400_000 + amount);
        goal.Status.Should().Be(Enum.Parse<SavingGoalStatus>(d.ExpectedString("status")));
        c.M<IGroupFinanceRepository>().Verify(r => r.AddContribution(It.Is<GoalContribution>(v => v.AmountCents == amount && v.UserId == UserId)), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        c.M<IGroupAlertNotifier>().Verify(r => r.SendGoalAlertAsync(goal, It.IsAny<string>(), It.IsAny<string>(), "completed", It.IsAny<CancellationToken>()),
            Times.Exactly(goal.Status == SavingGoalStatus.Completed ? 1 : 0));
    }
}
