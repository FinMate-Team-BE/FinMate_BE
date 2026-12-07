using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class UpdateSavingGoalCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function49", typeof(UpdateSavingGoalCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        SavingGoalReportSetup setup = new(data); SavingGoal goal = setup.Stored();
        UpdateSavingGoalCommandHandler handler = new(setup.Goals.Object, new UpdateSavingGoalCommandValidator(setup.Config.Object, setup.Goals.Object));
        UpdateSavingGoalCommand command = new(setup.UserId, goal.Id, data.InputString("name"), data.Input.GetProperty("targetCents").GetInt64(), null, data.InputNullableString("icon"));
        if (data.ExpectedString("outcome") != "Success")
        {
            await SavingGoalReportSetup.AssertErrorAsync(() => handler.HandleAsync(command), data);
            setup.Goals.Verify(g => g.UpdateAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>()), Times.Never);
            goal.Name.Should().Be("Original goal"); goal.UpdatedAt.Should().Be(DateTimeOffset.UnixEpoch);
            return;
        }
        DateTimeOffset before = DateTimeOffset.UtcNow;
        var result = await handler.HandleAsync(command);
        goal.Name.Should().Be(command.Name); goal.TargetCents.Should().Be(command.TargetCents);
        goal.Status.Should().Be(Enum.Parse<SavingGoalStatus>(data.ExpectedString("status")));
        goal.Icon.Should().Be(data.InputNullableString("icon") is null ? "old-icon" : data.InputString("icon").Trim() is "" ? null : data.InputString("icon").Trim());
        goal.UpdatedAt.Should().BeOnOrAfter(before);
        if (goal.Status == SavingGoalStatus.Completed) goal.CompletedAt.Should().NotBeNull();
        else goal.CompletedAt.Should().BeNull();
        result.Id.Should().Be(goal.Id); setup.Goals.Verify(g => g.UpdateAsync(goal, It.IsAny<CancellationToken>()), Times.Once);
    }
}
