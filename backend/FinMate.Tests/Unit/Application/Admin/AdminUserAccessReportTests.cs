using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class AdminUserAccessReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> LockCases => UnitReportCaseData.Ids("Function396", typeof(AdminUserAccessReportTests).FullName!);
    public static IEnumerable<object[]> RoleCases => UnitReportCaseData.Ids("Function397", typeof(AdminUserAccessReportTests).FullName!);

    private static string? Reason(UnitReportCaseData d) => d.Input.TryGetProperty("reasonLength", out var len) ? new string('r', len.GetInt32()) : "  policy  ";

    [Theory, MemberData(nameof(LockCases))]
    public async Task SetLock_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var target = d.InputBool("self") ? UserId : OtherId;
        var user = new User { Id = target, IsLocked = d.InputBool("currentlyLocked") };
        user.Role = Enum.Parse<UserRole>(d.InputString("targetRole"));
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(target, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("exists") ? user : null);
        var handler = new SetUserLockCommandHandler(c.M<IUserRepository>().Object, c.M<IRefreshTokenRepository>().Object, c.M<IAuditLogService>().Object,
            new SetUserLockCommandValidator(), c.M<ISupportRepository>().Object, c.M<IAccessTokenRevocationStore>().Object, c.M<IOpsNotificationService>().Object);
        var locking = d.InputBool("isLocked");

        var act = () => handler.HandleAsync(new SetUserLockCommand(UserId, target, locking, Reason(d), null));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            user.IsLocked.Should().Be(locking);
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            var revoked = d.Expected.GetProperty("sessionsRevoked").GetBoolean();
            c.M<IUserRepository>().Verify(r => r.UpdateAsync(user, It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            c.M<IRefreshTokenRepository>().Verify(r => r.RevokeAllForUserAsync(target, It.IsAny<CancellationToken>()), revoked ? Times.Once() : Times.Never());
            c.M<IAccessTokenRevocationStore>().Verify(r => r.RevokeAllAsync(target, It.IsAny<CancellationToken>()), revoked ? Times.Once() : Times.Never());
            c.M<ISupportRepository>().Verify(r => r.EndGrantsForRequesterAsync(target, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), revoked ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(locking ? AuditEvents.AdminUserLocked : AuditEvents.AdminUserUnlocked, UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            c.M<IOpsNotificationService>().Verify(n => n.NotifyCapabilityAsync(It.IsAny<OpsNotificationType>(), OpsCapability.ManageSystem, It.IsAny<string>(), It.IsAny<string>(), "User", target, It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("staffBell").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IUserRepository>().Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(RoleCases))]
    public async Task SetRole_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var access = c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ManageSystem, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId, Role = UserRole.Admin });
        else access.ThrowsAsync(new ForbiddenException("no"));
        var target = d.InputBool("self") ? UserId : OtherId;
        var user = new User { Id = target, DeletedAt = d.InputBool("pendingDeletion") ? Now : null };
        user.Role = Enum.Parse<UserRole>(d.InputString("currentRole"));
        var users = c.M<IUserRepository>();
        users.Setup(r => r.GetByIdAsync(target, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("exists") ? user : null);
        users.Setup(r => r.CountActiveAdminsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("activeAdmins").GetInt64());
        users.Setup(r => r.RunWithAdminRoleLockAsync(It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>())).Returns<Func<Task>, CancellationToken>((work, _) => work());
        var handler = new SetUserRoleCommandHandler(users.Object, c.M<IRefreshTokenRepository>().Object, c.M<IAuditLogService>().Object,
            new SetUserRoleCommandValidator(), c.M<IOpsAccessService>().Object, c.M<IAccessTokenRevocationStore>().Object);
        var role = (UserRole)d.Input.GetProperty("newRole").GetInt32();

        var act = () => handler.HandleAsync(new SetUserRoleCommand(UserId, target, role, Reason(d), null));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            user.Role.Should().Be(role);
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            var revoked = d.Expected.GetProperty("sessionsRevoked").GetBoolean();
            users.Verify(r => r.UpdateAsync(user, It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            c.M<IRefreshTokenRepository>().Verify(r => r.RevokeAllForUserAsync(target, It.IsAny<CancellationToken>()), revoked ? Times.Once() : Times.Never());
            c.M<IAccessTokenRevocationStore>().Verify(r => r.RevokeAllAsync(target, It.IsAny<CancellationToken>()), revoked ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.AdminUserRoleChanged, UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            users.Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
