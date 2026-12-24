using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Legal;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Legal;

public class LegalPublishReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function455", typeof(LegalPublishReportTests).FullName!);

    private static List<LegalSection> S(string body) => [new LegalSection("Điều 1", body)];

    [Theory, MemberData(nameof(Cases))]
    public async Task Publish_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ManageSystem, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("admin") ? new User { Id = UserId, Role = UserRole.Admin } : throw new ForbiddenException("no"));
        var draft = d.InputBool("hasDraft")
            ? new LegalVersion { Id = EntityId, Status = LegalVersionStatus.Draft, TermsSections = S(d.InputString("draftTerms")), PrivacySections = S(d.InputString("draftPrivacy")) }
            : null;
        c.M<ILegalRepository>().Setup(r => r.GetDraftAsync(It.IsAny<CancellationToken>())).ReturnsAsync(draft);
        var currentVersion = d.Input.GetProperty("currentVersion").GetInt64();
        c.M<ILegalRepository>().Setup(r => r.GetCurrentPublishedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(currentVersion == 0 ? null
            : new LegalVersion { Version = (int)currentVersion, Status = LegalVersionStatus.Published, TermsSections = S("terms"), PrivacySections = S("privacy") });

        var act = () => c.Create<LegalAdminService>().PublishAsync(UserId, null, "127.0.0.1");

        if (d.ExpectedString("outcome") == "Success")
        {
            var r = await act();
            r.Version.Should().Be((int)d.Expected.GetProperty("version").GetInt64());
            draft!.Status.Should().Be(LegalVersionStatus.Published);
            draft.PublishedBy.Should().Be(UserId);
            draft.UpdatedAt.Should().Be(draft.PublishedAt!.Value);
            (draft.UpdatedAt.Ticks % 10).Should().Be(0);
            c.M<ILegalRepository>().Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.LegalVersionPublished, UserId, "127.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ILegalRepository>().Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
