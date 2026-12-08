using FinMate.Application.Common.Exceptions;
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
    private static readonly Guid GoalId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly DateTimeOffset OldDeadline = new(2027, 6, 30, 0, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function318", typeof(GroupGoalServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function319", typeof(GroupGoalServiceReportTests).FullName!);

    private static string? Name(UnitReportCaseData d)
        => d.Input.TryGetProperty("nameLength", out var n) ? new string('q', n.GetInt32()) : d.InputString("name") is var s && s == "keep" ? null : s;

    private static long? Target(UnitReportCaseData d)
        => d.Input.GetProperty("targetCents") is { ValueKind: System.Text.Json.JsonValueKind.Number } v ? v.GetInt64() : null;

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.ManageGoals, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private static async Task<bool> ErrorAsync(Func<Task> act, UnitReportCaseData d, ReportServiceMocks c)
    {
        if (d.ExpectedString("outcome") == "Success") return false;
        await AssertErrorAsync(act, d);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        return true;
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        DateTimeOffset? deadline = d.InputBool("withDeadline") ? OldDeadline : null;
        var act = () => c.Create<GroupGoalService>().CreateAsync(new CreateGroupGoalCommand(UserId, EntityId, Name(d)!, Target(d)!.Value, deadline));
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name"));
        dto.TargetCents.Should().Be(d.Expected.GetProperty("targetCents").GetInt64());
        dto.SavedCents.Should().Be(0);
        dto.Deadline.Should().Be(deadline);
        c.M<IGroupFinanceRepository>().Verify(r => r.AddGoal(It.Is<SavingGoal>(g => g.GroupId == EntityId && g.CreatedByUserId == UserId)), Times.Once);
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        var goal = new SavingGoal
        {
            Id = GoalId, GroupId = EntityId, Name = "Du lịch", TargetCents = 10_000_000, Deadline = OldDeadline,
            DeadlineNotifiedAt = Now, Status = Enum.Parse<SavingGoalStatus>(d.InputString("status")),
        };
        c.M<IGroupFinanceRepository>().Setup(r => r.GetGoalAsync(EntityId, GoalId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("goalExists") ? goal : null);
        DateTimeOffset? deadline = d.InputString("deadline") switch { "same" => OldDeadline, "new" => OldDeadline.AddMonths(3), _ => null };
        var act = () => c.Create<GroupGoalService>().UpdateAsync(new UpdateGroupGoalCommand(UserId, EntityId, GoalId, Name(d), Target(d), deadline));
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name"));
        dto.TargetCents.Should().Be(d.Expected.GetProperty("targetCents").GetInt64());
        (goal.DeadlineNotifiedAt is null).Should().Be(d.Expected.GetProperty("reminderReset").GetBoolean());
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Restored report cases (overwritten by a later report file of the same name).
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
