using FinMate.Application.SafeSpend;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.SavingGoals.Queries;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class GetGoalProgressReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function211", typeof(GetGoalProgressReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Guid goalId = Guid.Parse(d.InputString("goalId"));
        Mock<ISavingGoalRepository> goals = new();
        goals.Setup(r => r.GetByIdAsync(goalId, userId, It.IsAny<CancellationToken>())).ReturnsAsync((SavingGoal?)null);
        GetGoalProgressQueryHandler handler = new(goals.Object, new Mock<IUserRepository>().Object, new Mock<IBudgetRepository>().Object, Mock.Of<ISafeSpendService>());
        Func<Task> act = () => handler.HandleAsync(new GetGoalProgressQuery(userId, goalId));
        await act.Should().ThrowAsync<NotFoundException>();
        goals.Verify(r => r.GetContributionsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
