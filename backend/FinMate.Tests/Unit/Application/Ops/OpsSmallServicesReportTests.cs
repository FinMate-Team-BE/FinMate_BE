using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Ops;

public class OpsSmallServicesReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CannedCases => UnitReportCaseData.Ids("Function412", typeof(OpsSmallServicesReportTests).FullName!);
    public static IEnumerable<object[]> NotifyCases => UnitReportCaseData.Ids("Function413", typeof(OpsSmallServicesReportTests).FullName!);
    public static IEnumerable<object[]> VerifiedCases => UnitReportCaseData.Ids("Function414", typeof(OpsSmallServicesReportTests).FullName!);

    private static string? Text(UnitReportCaseData d, string key)
    {
        var len = (int)d.Input.GetProperty(key + "Length").GetInt64();
        return len < 0 ? null : " " + new string('x', len) + " ";
    }

    [Theory, MemberData(nameof(CannedCases))]
    public async Task CreateCannedReply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ManageCannedReplies, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.OpsManager } : throw new FinMate.Application.Common.Exceptions.ForbiddenException("no"));
        CannedReply? added = null;
        c.M<IOpsRepository>().Setup(r => r.AddCannedReply(It.IsAny<CannedReply>())).Callback<CannedReply>(r => added = r);

        var act = () => c.Create<OpsManagerService>().CreateCannedReplyAsync(UserId, Text(d, "title"), Text(d, "body"), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added.Should().NotBeNull();
            added!.IsActive.Should().BeTrue();
            added.Title.Length.Should().Be((int)d.Input.GetProperty("titleLength").GetInt64());
            c.M<IOpsRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsCannedReplyChanged, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }

    [Theory, MemberData(nameof(NotifyCases))]
    public async Task NotifyUser_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<IOpsNotificationRepository>();
        var config = new Mock<ISystemConfigProvider>();
        var disabled = d.InputBool("typeDisabled") ? new List<string> { "approval_decided" } : new List<string>();
        config.Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument { OpsNotifications = new OpsNotificationSettings { Enabled = d.InputBool("enabled"), DisabledTypes = disabled } }, null));
        var recipient = d.InputString("recipient");
        repo.Setup(r => r.ListActiveUserIdsByRolesAsync(It.IsAny<IReadOnlyCollection<UserRole>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(recipient == "internal" ? [OtherId] : [EntityId]);
        repo.Setup(r => r.ListUsersWithUnreadAsync(It.IsAny<OpsNotificationType>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("alreadyUnread") ? new HashSet<Guid> { OtherId } : new HashSet<Guid>());
        var added = new List<OpsNotification>();
        var fail = d.InputBool("repositoryFails");
        repo.Setup(r => r.AddRangeAsync(It.IsAny<IReadOnlyList<OpsNotification>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<OpsNotification>, CancellationToken>((rows, _) => { if (fail) { throw new InvalidOperationException("db"); } added.AddRange(rows); })
            .Returns(Task.CompletedTask);
        var service = new OpsNotificationService(repo.Object, Mock.Of<IOpsAccessService>(), config.Object, NullLogger<OpsNotificationService>.Instance);

        var act = () => service.NotifyUserAsync(OpsNotificationType.ApprovalDecided, OtherId, "Title", "Body", "OpsApproval", EntityId);

        await act.Should().NotThrowAsync();
        added.Should().HaveCount((int)d.Expected.GetProperty("added").GetInt64());
        repo.Verify(r => r.DiscardUnsaved(), fail ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(VerifiedCases))]
    public void IsStillVerified_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var minutes = NLong(d, "verifiedMinutesAgo");
        DateTimeOffset? verifiedAt = minutes is { } m ? Now.AddMinutes(-m) : null;

        OpsTwoFactorRules.IsStillVerified(verifiedAt, Now).Should().Be(d.Expected.GetProperty("verified").GetBoolean());
    }

    private static long? NLong(UnitReportCaseData d, string k)
    {
        var e = d.Input.GetProperty(k);
        return e.ValueKind == System.Text.Json.JsonValueKind.Number ? e.GetInt64() : null;
    }
}
