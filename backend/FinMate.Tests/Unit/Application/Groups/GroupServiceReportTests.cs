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

public class GroupServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function327", typeof(GroupServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function328", typeof(GroupServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function329", typeof(GroupServiceReportTests).FullName!);

    private static string? Opt(string s) => s is "keep" or "null" ? null : s;

    private static string? Text(UnitReportCaseData d, string key, string lengthKey)
        => d.Input.TryGetProperty(lengthKey, out var n) ? new string('q', n.GetInt32()) : Opt(d.InputString(key));

    private static GroupService Service(ReportServiceMocks c)
        => new(c.M<IGroupRepository>().Object, c.M<IGroupAccessService>().Object, c.M<ISystemConfigProvider>().Object, c.M<IAuditLogService>().Object,
            new CreateGroupCommandValidator(), new UpdateGroupCommandValidator(), c.M<IGroupFundRepository>().Object);

    private static GroupProfile Profile(UnitReportCaseData d)
    {
        var day = d.Input.GetProperty("closingDay");
        return new GroupProfile(Text(d, "icon", "iconLength"), Text(d, "description", "descriptionLength"), Opt(d.InputString("currency")),
            Opt(d.InputString("settlementModel")) is { } s ? Enum.Parse<GroupSettlementModel>(s) : null,
            day.ValueKind == System.Text.Json.JsonValueKind.Number ? day.GetInt32() : null);
    }

    private static void SetupOwner(ReportServiceMocks c, UnitReportCaseData d, Group group)
    {
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireOwnerAsync(EntityId, UserId, It.IsAny<CancellationToken>()));
        var owner = new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Owner };
        if (d.InputBool("isOwner")) setup.ReturnsAsync(new GroupAccess(group, owner, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));
        c.M<IGroupRepository>().Setup(r => r.GetActiveMemberFreshAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.Input.TryGetProperty("stillOwner", out var s) && !s.GetBoolean() ? new GroupMember { UserId = UserId, Role = GroupRole.Manager } : owner);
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
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        c.M<IGroupRepository>().Setup(r => r.CountGroupsForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.Input.GetProperty("existingGroups").GetInt32());
        var cmd = new CreateGroupCommand(UserId, Text(d, "name", "nameLength")!, Enum.Parse<GroupType>(d.InputString("type")), Profile(d));
        var act = () => Service(c).CreateAsync(cmd);
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name"));
        dto.MyRole.Should().Be(GroupRole.Owner);
        dto.MemberCount.Should().Be(1);
        (dto.Description ?? "null").Should().Be(d.ExpectedString("description"));
        dto.SettlementModel.ToString().Should().Be(d.ExpectedString("settlementModel"));
        c.M<IGroupRepository>().Verify(r => r.AddMember(It.Is<GroupMember>(m => m.UserId == UserId && m.Role == GroupRole.Owner)), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, Name = "Nhà", Description = "Mô tả cũ", ClosingDay = 5, TransactionVisibility = GroupTransactionVisibility.Full };
        SetupOwner(c, d, group);
        var visibility = Opt(d.InputString("visibility")) is { } v ? Enum.Parse<GroupTransactionVisibility>(v) : (GroupTransactionVisibility?)null;
        var cmd = new UpdateGroupCommand(UserId, EntityId, Text(d, "name", "nameLength"), visibility, Profile(d));
        var act = () => Service(c).UpdateAsync(cmd);
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name"));
        dto.TransactionVisibility.ToString().Should().Be(d.ExpectedString("visibility"));
        (dto.Description ?? "null").Should().Be(d.ExpectedString("description"));
        dto.ClosingDay.Should().Be(d.Expected.GetProperty("closingDay").GetInt32());
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task Delete_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, Name = "Nhà" };
        SetupOwner(c, d, group);
        c.M<IGroupFundRepository>().Setup(r => r.CountActiveAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.Input.GetProperty("activeFunds").GetInt32());
        var act = () => Service(c).DeleteAsync(EntityId, UserId);
        if (await ErrorAsync(act, d, c)) { group.DeletedAt.Should().BeNull(); return; }
        await act();
        group.DeletedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
