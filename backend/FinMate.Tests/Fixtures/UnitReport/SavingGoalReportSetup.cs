using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation;
using Moq;

namespace FinMate.Tests.Fixtures.UnitReport;

internal sealed class SavingGoalReportSetup(UnitReportCaseData data)
{
    public Guid UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public Mock<ISavingGoalRepository> Goals { get; } = new();
    public Mock<ISystemConfigProvider> Config { get; } = new();

    public DateTimeOffset? Deadline(string field)
        => data.InputString(field) switch { "future" => DateTimeOffset.UtcNow.AddDays(1), "past" => DateTimeOffset.UtcNow.AddDays(-1), _ => null };

    public SavingGoal Stored()
    {
        SavingGoal goal = new() { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), UserId = UserId,
            Name = "Original goal", TargetCents = 1_000_000, SavedCents = data.Input.GetProperty("savedCents").GetInt64(), Icon = "old-icon",
            Status = Enum.Parse<SavingGoalStatus>(data.InputString("status")), UpdatedAt = DateTimeOffset.UnixEpoch };
        Goals.Setup(r => r.GetByIdAsync(goal.Id, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(data.InputBool("goalExists") ? goal : null);
        return goal;
    }

    public static async Task AssertErrorAsync(Func<Task> act, UnitReportCaseData data)
    {
        if (data.ExpectedString("outcome") == "ValidationException")
        {
            var error = await act.Should().ThrowAsync<ValidationException>();
            error.Which.Errors.Should().Contain(e => e.PropertyName == data.ExpectedString("validationField"));
        }
        else if (data.ExpectedString("outcome") == "NotFoundException") await act.Should().ThrowAsync<NotFoundException>();
        else (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(data.ExpectedString("errorCode"));
    }
}
