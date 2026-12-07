using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class ActivateSavingGoalCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function50", typeof(ActivateSavingGoalCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        SavingGoalReportSetup setup = new(data); SavingGoal goal = setup.Stored(); goal.Deadline = setup.Deadline("deadline");
        ActivateSavingGoalCommandHandler handler = new(setup.Goals.Object);
        if (data.ExpectedString("outcome") != "Success")
        {
            await SavingGoalReportSetup.AssertErrorAsync(() => handler.HandleAsync(setup.UserId, goal.Id), data);
            goal.Status.Should().Be(Enum.Parse<SavingGoalStatus>(data.InputString("status")));
            setup.Goals.Verify(g => g.UpdateAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        DateTimeOffset before = DateTimeOffset.UtcNow;
        var result = await handler.HandleAsync(setup.UserId, goal.Id);
        goal.Status.Should().Be(SavingGoalStatus.Active); goal.UpdatedAt.Should().BeOnOrAfter(before);
        result.Id.Should().Be(goal.Id); setup.Goals.Verify(g => g.UpdateAsync(goal, It.IsAny<CancellationToken>()), Times.Once);
    }
}
