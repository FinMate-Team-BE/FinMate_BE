using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Community;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Community;

public class CommunityModerationReportTests(ITestOutputHelper output)
{
    private static readonly Guid PostId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> UploadCases => UnitReportCaseData.Ids("Function366", typeof(CommunityModerationReportTests).FullName!);
    public static IEnumerable<object[]> ScoreCases => UnitReportCaseData.Ids("Function367", typeof(CommunityModerationReportTests).FullName!);
    public static IEnumerable<object[]> ReportCases => UnitReportCaseData.Ids("Function368", typeof(CommunityModerationReportTests).FullName!);

    private static int Int(UnitReportCaseData d, string key) => (int)d.Input.GetProperty(key).GetInt64();

    [Theory, MemberData(nameof(UploadCases))]
    public async Task Upload_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(CommunityCommentReportTests.UserFor(d.InputString("user")));
        var postState = d.InputString("post");
        repo.Setup(r => r.GetOwnPostAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(postState == "missing" ? null : new CommunityPost
        {
            Id = PostId, AuthorId = UserId, Body = "x", Status = postState == "hidden" ? CommunityContentStatus.AutoHidden : CommunityContentStatus.Visible,
        });
        var existing = Enumerable.Range(0, Int(d, "activeImages")).Select(i => new CommunityImageInfo(Guid.NewGuid(), PostId, 10, 10, i, CommunityImageStatus.Approved))
            .Concat(Enumerable.Range(0, Int(d, "rejectedImages")).Select(i => new CommunityImageInfo(Guid.NewGuid(), PostId, 10, 10, 5 + i, CommunityImageStatus.Rejected))).ToList();
        repo.Setup(r => r.ListImagesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        repo.Setup(r => r.CountImagesSinceAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(Int(d, "imagesToday"));
        repo.Setup(r => r.CountPendingImagesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Int(d, "pendingQueue"));
        c.M<ICommunityImageProcessor>().Setup(p => p.ProcessAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("readable") ? new CommunityProcessedImage([1, 2, 3], 800, 600) : null);
        var content = new byte[Int(d, "sizeBytes")];

        var act = () => c.Create<CommunityImageService>().UploadAsync(UserId, PostId, content);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Status.Should().Be("pending");
            repo.Verify(r => r.AddImage(It.Is<CommunityPostImage>(i => i.Position == d.Expected.GetProperty("position").GetInt32() && i.SizeBytes == 3)), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.AddImage(It.IsAny<CommunityPostImage>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(ScoreCases))]
    public async Task Score_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var verified = Int(d, "verifiedShares");
        var shares = Enumerable.Range(0, Int(d, "shares"))
            .Select(i => new CommunityPlaceShare(null, i < verified, Int(d, "votesEach"), Now.AddDays(-d.Input.GetProperty("ageDays").GetInt64()), [])).ToList();

        var act = () => Task.FromResult(CommunityPlaceRanker.Score(shares, Now));

        if (d.ExpectedString("outcome") == "Success") (await act()).Should().BeApproximately(d.Expected.GetProperty("score").GetDouble(), 0.0001);
        else await AssertErrorAsync(act, d);
    }

    [Theory, MemberData(nameof(ReportCases))]
    public async Task ReportPost_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        var postState = d.InputString("post");
        var post = new CommunityPost { Id = PostId, AuthorId = postState == "own" ? UserId : OtherId, Body = "x" };
        repo.Setup(r => r.GetPostRowAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(postState == "missing" ? null : new CommunityPostRow(post, null, "B", 0, 0, false));
        repo.Setup(r => r.HasReportedPostAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("alreadyReported"));
        repo.Setup(r => r.CountReportsSinceAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(Int(d, "reportsToday"));
        repo.Setup(r => r.TrySaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("saveWins"));
        repo.Setup(r => r.CountOpenHidingReportsOfPostAsync(PostId, It.IsAny<CancellationToken>())).ReturnsAsync(Int(d, "hidingReports"));
        var reason = d.InputString("reason");

        var act = () => c.Create<CommunityReportService>().ReportPostAsync(UserId, PostId, new CommunityReportInput(reason == "null" ? null : reason));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            var added = d.Expected.GetProperty("added").GetBoolean();
            var priority = d.ExpectedString("priority");
            repo.Verify(r => r.AddReport(It.Is<CommunityReport>(x => x.PostId == PostId && x.ReporterId == UserId && x.Priority.ToString() == priority)), added ? Times.Once() : Times.Never());
            repo.Verify(r => r.AutoHidePostAsync(PostId, It.IsAny<CancellationToken>()), d.Expected.GetProperty("autoHidden").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.AddReport(It.IsAny<CommunityReport>()), Times.Never);
        }
    }
}
