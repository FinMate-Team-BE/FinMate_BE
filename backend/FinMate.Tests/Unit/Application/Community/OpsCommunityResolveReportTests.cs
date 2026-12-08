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

public class OpsCommunityResolveReportTests(ITestOutputHelper output)
{
    private static readonly Guid TargetId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function375", typeof(OpsCommunityResolveReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task ResolveReport_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var access = c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ModerateCommunity, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId, Role = UserRole.Staff });
        else access.ThrowsAsync(new ForbiddenException("no"));
        var target = d.InputString("target");
        var repo = c.M<ICommunityRepository>();
        repo.Setup(r => r.GetReportAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(target == "missing" ? null : new CommunityReport
        {
            Id = EntityId, PostId = target == "post" ? TargetId : null, CommentId = target == "comment" ? TargetId : null,
            Status = Enum.Parse<CommunityReportStatus>(d.InputString("status")),
        });
        var decision = d.InputString("decision");

        var act = () => c.Create<OpsCommunityService>().ResolveReportAsync(UserId, EntityId, new OpsResolveReportInput(decision == "null" ? null : decision), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            var status = Enum.Parse<CommunityContentStatus>(d.ExpectedString("contentStatus"));
            var outcome = Enum.Parse<CommunityReportStatus>(d.ExpectedString("reportStatus"));
            if (target == "post")
            {
                repo.Verify(r => r.SetPostStatusAsync(TargetId, status, It.IsAny<CancellationToken>()), Times.Once);
                repo.Verify(r => r.ResolveReportsOfPostAsync(TargetId, outcome, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
            }
            else
            {
                repo.Verify(r => r.SetCommentStatusAsync(TargetId, status, It.IsAny<CancellationToken>()), Times.Once);
                repo.Verify(r => r.ResolveReportsOfCommentAsync(TargetId, outcome, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
            }

            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.SetPostStatusAsync(It.IsAny<Guid>(), It.IsAny<CommunityContentStatus>(), It.IsAny<CancellationToken>()), Times.Never);
            repo.Verify(r => r.SetCommentStatusAsync(It.IsAny<Guid>(), It.IsAny<CommunityContentStatus>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
