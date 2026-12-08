using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Community;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Community;

public class OpsCommunityImageAndMuteReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function376", typeof(OpsCommunityImageAndMuteReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function377", typeof(OpsCommunityImageAndMuteReportTests).FullName!);
    public static IEnumerable<object[]> MuteCases => UnitReportCaseData.Ids("Function378", typeof(OpsCommunityImageAndMuteReportTests).FullName!);

    private static ReportServiceMocks Arrange(UnitReportCaseData d, OpsCapability capability)
    {
        var c = new ReportServiceMocks();
        var access = c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, capability, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId, Role = UserRole.Staff });
        else access.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private async Task ReviewAsync(string caseId, bool approve)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d, OpsCapability.ModerateCommunity);
        c.M<ICommunityRepository>().Setup(r => r.ReviewImageAsync(EntityId, approve, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("reviewApplies"));
        var svc = c.Create<OpsCommunityService>();

        var act = () => approve ? svc.ApproveImageAsync(UserId, EntityId, "10.0.0.1") : svc.RejectImageAsync(UserId, EntityId, "10.0.0.1");

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            c.M<IAuditLogService>().Verify(a => a.LogAsync(d.ExpectedString("auditEvent"), UserId, "10.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(ApproveCases))]
    public Task ApproveImage_ReportCase(string caseId) => ReviewAsync(caseId, approve: true);

    [Theory, MemberData(nameof(RejectCases))]
    public Task RejectImage_ReportCase(string caseId) => ReviewAsync(caseId, approve: false);

    [Theory, MemberData(nameof(MuteCases))]
    public async Task MutePostAuthor_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d, OpsCapability.MuteCommunityAuthors);
        DateTimeOffset? until = null;
        c.M<ICommunityRepository>().Setup(r => r.MuteAuthorOfPostAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, DateTimeOffset, CancellationToken>((_, u, _) => until = u).ReturnsAsync(d.InputBool("postExists"));
        var days = (int)d.Input.GetProperty("days").GetInt64();

        var act = () => c.Create<OpsCommunityService>().MutePostAuthorAsync(UserId, EntityId, new OpsMuteAuthorInput(days), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            until.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(days), TimeSpan.FromMinutes(1));
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
