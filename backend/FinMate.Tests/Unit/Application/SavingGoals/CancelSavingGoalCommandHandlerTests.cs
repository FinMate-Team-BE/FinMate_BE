using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class CancelSavingGoalCommandHandlerTests
{
    [Theory]
    [InlineData(SavingGoalStatus.Active)]
    [InlineData(SavingGoalStatus.Draft)]
    public async Task Cancel_AllowedState_PreservesSavings(SavingGoalStatus status)
    {
        var goal = new SavingGoal { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Status = status, SavedCents = 300_000 };
        var repository = new Mock<ISavingGoalRepository>();
        repository.Setup(r => r.GetByIdAsync(goal.Id, goal.UserId!.Value, It.IsAny<CancellationToken>())).ReturnsAsync(goal);
        var before = DateTimeOffset.UtcNow;

        var result = await new CancelSavingGoalCommandHandler(repository.Object).HandleAsync(new(goal.UserId!.Value, goal.Id));

        result.Id.Should().Be(goal.Id);
        goal.Status.Should().Be(SavingGoalStatus.Cancelled);
        goal.SavedCents.Should().Be(300_000);
        goal.UpdatedAt.Should().BeOnOrAfter(before);
        repository.Verify(r => r.UpdateAsync(goal, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(SavingGoalStatus.Completed)]
    [InlineData(SavingGoalStatus.Cancelled)]
    public async Task Cancel_ClosedState_IsRejected(SavingGoalStatus status)
    {
        var goal = new SavingGoal { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Status = status, SavedCents = 300_000 };
        var repository = new Mock<ISavingGoalRepository>();
        repository.Setup(r => r.GetByIdAsync(goal.Id, goal.UserId!.Value, It.IsAny<CancellationToken>())).ReturnsAsync(goal);
        var act = () => new CancelSavingGoalCommandHandler(repository.Object).HandleAsync(new(goal.UserId!.Value, goal.Id));

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(SavingGoalErrorCodes.NotActive);
        goal.Status.Should().Be(status);
        goal.SavedCents.Should().Be(300_000);
        repository.Verify(r => r.UpdateAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Cancel_UnknownGoal_IsNotFound()
    {
        var repository = new Mock<ISavingGoalRepository>();
        var act = () => new CancelSavingGoalCommandHandler(repository.Object).HandleAsync(new(Guid.NewGuid(), Guid.NewGuid()));
        await act.Should().ThrowAsync<NotFoundException>();
        repository.Verify(r => r.UpdateAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
