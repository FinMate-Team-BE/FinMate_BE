using FinMate.Application.Common.Interfaces;
using FinMate.Application.SavingGoals.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.SavingGoals;

public class CreateSavingGoalCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function48", typeof(CreateSavingGoalCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        SavingGoalReportSetup setup = new(data);
        Mock<IFinanceMethodRepository> methods = new(); Mock<IUserMethodRepository> userMethods = new();
        UserMethod primary = new() { Id = Guid.NewGuid(), UserId = setup.UserId, Role = UserMethodRole.Primary };
        bool hasPrimary = data.InputBool("primaryMethodExists");
        userMethods.Setup(m => m.GetActiveAsync(setup.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(hasPrimary ? [primary] : []);
        string? templateCode = data.InputNullableString("templateCode");
        GoalTemplate template = new() { Id = Guid.NewGuid(), Code = "emergency", IsActive = data.InputBool("templateActive") };
        methods.Setup(m => m.GetTemplateByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(data.InputBool("templateExists") ? template : null);
        SavingGoal? saved = null;
        setup.Goals.Setup(g => g.AddAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>())).Callback<SavingGoal, CancellationToken>((g, _) => saved = g);
        CreateSavingGoalCommandHandler handler = new(setup.Goals.Object, new CreateSavingGoalCommandValidator(setup.Config.Object), methods.Object, userMethods.Object);
        CreateSavingGoalCommand command = new(setup.UserId, data.InputString("name"), data.Input.GetProperty("targetCents").GetInt64(), null,
            templateCode, data.InputNullableString("icon"), data.Input.GetProperty("initialSavedCents").GetInt64(), IsDraft: data.InputBool("isDraft"));
        if (data.ExpectedString("outcome") != "Success")
        {
            await SavingGoalReportSetup.AssertErrorAsync(() => handler.HandleAsync(command), data);
            setup.Goals.Verify(g => g.AddAsync(It.IsAny<SavingGoal>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        var result = await handler.HandleAsync(command);
        saved.Should().NotBeNull(); saved!.Name.Should().Be(command.Name); saved.TargetCents.Should().Be(command.TargetCents);
        saved.SavedCents.Should().Be(command.InitialSavedCents); saved.InitialSavedCents.Should().Be(command.InitialSavedCents);
        saved.Status.Should().Be(command.IsDraft ? SavingGoalStatus.Draft : SavingGoalStatus.Active);
        saved.Icon.Should().Be(data.ExpectedString("icon")); saved.GoalTemplateId.Should().Be(templateCode is null ? null : template.Id);
        saved.UserMethodId.Should().Be(hasPrimary ? primary.Id : null);
        result.Id.Should().Be(saved.Id); setup.Goals.Verify(g => g.AddAsync(saved, It.IsAny<CancellationToken>()), Times.Once);
    }
}
