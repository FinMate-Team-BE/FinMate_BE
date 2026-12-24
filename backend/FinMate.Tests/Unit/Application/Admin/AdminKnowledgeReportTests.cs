using System.Text.Json;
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

public class AdminKnowledgeReportTests(ITestOutputHelper output)
{
    private static readonly Guid DocId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> SubmitCases => UnitReportCaseData.Ids("Function384", typeof(AdminKnowledgeReportTests).FullName!);
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function385", typeof(AdminKnowledgeReportTests).FullName!);

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    private static bool IsRetire(AiRulesRequest r) => r.Path == $"documents/{DocId}/retire";

    [Theory, MemberData(nameof(SubmitCases))]
    public async Task Submit_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var client = c.M<IAiRulesAdminClient>();
        var ai = d.InputString("aiResult");
        var submit = client.Setup(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Method == HttpMethod.Post && r.Path == "documents"), It.IsAny<CancellationToken>()));
        if (ai == "unavailable") submit.ThrowsAsync(new AIServiceUnavailableException("down"));
        else submit.ReturnsAsync(ai == "withId" ? Json($"{{\"id\":\"{DocId}\",\"chunks\":3}}") : Json("{\"chunks\":3}"));
        var retire = client.Setup(x => x.SendAsync(It.Is<AiRulesRequest>(r => IsRetire(r)), It.IsAny<CancellationToken>()));
        if (d.InputBool("retireFails")) retire.ThrowsAsync(new AIServiceUnavailableException("down"));
        var reviews = c.M<IKnowledgeReviewRepository>();
        if (d.InputBool("recordFails")) reviews.Setup(r => r.AddAsync(It.IsAny<KnowledgeReview>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db"));
        var svc = new AdminKnowledgeService(client.Object, c.M<IAuditLogService>().Object, d.InputBool("reviewsEnabled") ? reviews.Object : null);

        var act = () => svc.SubmitAsync(UserId, Json("{\"title\":\"Quy tắc 50/30/20\"}"), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            reviews.Verify(r => r.AddAsync(It.Is<KnowledgeReview>(x => x.DocumentId == DocId && x.SubmittedBy == UserId && x.Status == KnowledgeReviewStatus.Draft), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("reviewAdded").GetBoolean() ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.AdminKnowledgeSubmitted, UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            client.Verify(x => x.SendAsync(It.Is<AiRulesRequest>(r => IsRetire(r)), It.IsAny<CancellationToken>()), d.Expected.GetProperty("retireTried").GetBoolean() ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(ApproveCases))]
    public async Task Approve_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var client = c.M<IAiRulesAdminClient>();
        var access = c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.ApproveAgentContent, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) access.ReturnsAsync(new User { Id = UserId });
        else access.ThrowsAsync(new ForbiddenException("no"));
        var state = d.InputString("review");
        var review = state switch
        {
            "other" => new KnowledgeReview { DocumentId = DocId, SubmittedBy = OtherId, Status = KnowledgeReviewStatus.Draft },
            "own" => new KnowledgeReview { DocumentId = DocId, SubmittedBy = UserId, Status = KnowledgeReviewStatus.Draft },
            "approved" => new KnowledgeReview { DocumentId = DocId, SubmittedBy = OtherId, Status = KnowledgeReviewStatus.Approved },
            _ => null,
        };
        var reviews = c.M<IKnowledgeReviewRepository>();
        reviews.Setup(r => r.GetAsync(DocId, It.IsAny<CancellationToken>())).ReturnsAsync(review);
        var cutover = new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
        reviews.Setup(r => r.GetTrackedSinceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(d.InputString("legacyCreated") == "noCutover" ? null : cutover);
        var created = d.InputString("legacyCreated") switch { "before" => "2026-11-01T00:00:00Z", "after" => "2026-11-28T00:00:00Z", _ => "2026-11-01T00:00:00Z" };
        client.Setup(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Method == HttpMethod.Get), It.IsAny<CancellationToken>())).ReturnsAsync(Json($"{{\"id\":\"{DocId}\",\"created_at\":\"{created}\"}}"));
        client.Setup(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Path == $"documents/{DocId}/approve"), It.IsAny<CancellationToken>())).ReturnsAsync(Json("{\"status\":\"approved\"}"));
        var svc = new AdminKnowledgeService(client.Object, c.M<IAuditLogService>().Object, d.InputBool("reviewsEnabled") ? reviews.Object : null, c.M<IOpsAccessService>().Object);

        var act = () => svc.ApproveAsync(UserId, DocId, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            client.Verify(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Path == $"documents/{DocId}/approve" && r.ActorId == UserId), It.IsAny<CancellationToken>()), Times.Once);
            if (review is not null)
            {
                review.Status.Should().Be(KnowledgeReviewStatus.Approved);
                review.DecidedBy.Should().Be(UserId);
            }

            reviews.Verify(r => r.AddAsync(It.Is<KnowledgeReview>(x => x.SubmittedBy == null && x.DecidedBy == UserId && x.Status == KnowledgeReviewStatus.Approved), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("legacyRowAdded").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            client.Verify(x => x.SendAsync(It.Is<AiRulesRequest>(r => r.Path.EndsWith("/approve")), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
