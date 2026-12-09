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

public class GroupInvitationServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid InvitationId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function320", typeof(GroupInvitationServiceReportTests).FullName!);
    public static IEnumerable<object[]> RevokeCases => UnitReportCaseData.Ids("Function321", typeof(GroupInvitationServiceReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.InviteMembers, It.IsAny<CancellationToken>()));
        var role = d.Input.TryGetProperty("actorRole", out var r) ? Enum.Parse<GroupRole>(r.GetString()!) : GroupRole.Owner;
        if (d.InputBool("allowed")) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId, Name = "Nhà" }, new GroupMember { UserId = UserId, Role = role }, GroupPermissions.All));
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
        c.M<IGroupRepository>().Setup(r => r.CountPendingInvitationsAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.Input.GetProperty("pendingInvitations").GetInt32());
        c.M<IEmailSender>().Setup(r => r.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("providerAccepts"));
        var message = d.Input.TryGetProperty("messageLength", out var ml) ? new string('m', ml.GetInt32()) : Opt(d.InputString("message"));
        var cmd = new CreateGroupInvitationCommand(UserId, EntityId, Opt(d.InputString("email")), Enum.Parse<GroupRole>(d.InputString("role")), message);
        var act = () => c.Create<GroupInvitationService>().CreateAsync(cmd);
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        (dto.Email ?? "null").Should().Be(d.ExpectedString("email"));
        (dto.Message ?? "null").Should().Be(d.ExpectedString("message"));
        (dto.JoinUrl is not null).Should().Be(d.Expected.GetProperty("hasJoinUrl").GetBoolean());
        (dto.EmailSent?.ToString() ?? "null").Should().Be(d.ExpectedString("emailSent"));
        dto.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));
        c.M<IGroupRepository>().Verify(r => r.AddInvitation(It.IsAny<GroupInvitation>()), Times.Once);
    }

    [Theory, MemberData(nameof(RevokeCases))]
    public async Task Revoke_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        var now = DateTimeOffset.UtcNow;
        var invitation = new GroupInvitation { Id = InvitationId, GroupId = EntityId, ExpiresAt = now.AddDays(3) };
        var state = d.InputString("state");
        if (state == "expired") invitation.ExpiresAt = now.AddDays(-1);
        if (state == "accepted") invitation.AcceptedAt = now.AddDays(-1);
        if (state == "revoked") invitation.RevokedAt = now.AddDays(-1);
        if (state == "declined") invitation.DeclinedAt = now.AddDays(-1);
        var before = invitation.RevokedAt;
        c.M<IGroupRepository>().Setup(r => r.GetInvitationAsync(EntityId, InvitationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state == "missing" ? null : invitation);
        var act = () => c.Create<GroupInvitationService>().RevokeAsync(EntityId, UserId, InvitationId);
        if (await ErrorAsync(act, d, c)) return;
        await act();
        var saved = d.Expected.GetProperty("saved").GetBoolean();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), saved ? Times.Once() : Times.Never());
        if (saved) invitation.RevokedAt.Should().NotBeNull(); else invitation.RevokedAt.Should().Be(before);
    }

    // Restored report cases (overwritten by a later report file of the same name).
    public static IEnumerable<object[]> AcceptCases => UnitReportCaseData.Ids("Function103", typeof(GroupInvitationServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeclineCases => UnitReportCaseData.Ids("Function104", typeof(GroupInvitationServiceReportTests).FullName!);

    private static (ReportServiceMocks C, GroupInvitation Invitation) ArrangeInvitation(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var invitation = new GroupInvitation { Id = EntityId, GroupId = EntityId, Email = "member@example.com", Role = GroupRole.Member,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(d.InputBool("expired") ? -1 : 1) };
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId,
            Email = d.InputBool("emailMatches") ? "member@example.com" : "other@example.com", EmailVerifiedAt = Now });
        c.M<IGroupRepository>().Setup(r => r.GetInvitationByTokenHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("invitationExists") ? invitation : null);
        c.M<IGroupRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new Group { Id = EntityId });
        return (c, invitation);
    }

    [Theory, MemberData(nameof(AcceptCases))]
    public async Task Accept_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, invitation) = ArrangeInvitation(d);
        c.M<IGroupRepository>().Setup(r => r.GetMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("alreadyMember") ? new GroupMember { UserId = UserId } : null);
        var service = c.Create<GroupInvitationService>();
        var act = () => service.AcceptAsync(UserId, "unit-token");
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        (await act()).Should().Be(EntityId);
        invitation.AcceptedByUserId.Should().Be(UserId);
        invitation.AcceptedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.AddMember(It.Is<GroupMember>(m => m.UserId == UserId && m.Role == GroupRole.Member)), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeclineCases))]
    public async Task Decline_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var (c, invitation) = ArrangeInvitation(d);
        var act = () => c.Create<GroupInvitationService>().DeclineAsync(UserId, "unit-token");
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        (await act()).GroupId.Should().Be(EntityId);
        invitation.DeclinedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
