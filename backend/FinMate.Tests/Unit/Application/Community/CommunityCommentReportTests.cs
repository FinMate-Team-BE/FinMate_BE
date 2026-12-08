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

public class CommunityCommentReportTests(ITestOutputHelper output)
{
    private static readonly Guid PostId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function363", typeof(CommunityCommentReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function364", typeof(CommunityCommentReportTests).FullName!);

    internal static User? UserFor(string state, string displayName = "Lan") => state switch
    {
        "consented" => new User { Id = UserId, DisplayName = displayName, CommunityConsentVersion = ConsentVersions.Community },
        "noConsent" => new User { Id = UserId, DisplayName = displayName },
        "oldConsent" => new User { Id = UserId, DisplayName = displayName, CommunityConsentVersion = ConsentVersions.Community - 1 },
        "muted" => new User { Id = UserId, DisplayName = displayName, CommunityConsentVersion = ConsentVersions.Community, CommunityMutedUntil = DateTimeOffset.UtcNow.AddDays(1) },
        "muteEnded" => new User { Id = UserId, DisplayName = displayName, CommunityConsentVersion = ConsentVersions.Community, CommunityMutedUntil = DateTimeOffset.UtcNow.AddMinutes(-1) },
        _ => null,
    };

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(UserFor(d.InputString("user"), d.InputString("displayName")));
        var postState = d.InputString("post");
        var post = new CommunityPost
        {
            Id = PostId, AuthorId = OtherId, Topic = "general", Body = postState.StartsWith("empty") ? string.Empty : "Bài viết",
            Status = postState == "hidden" ? CommunityContentStatus.AutoHidden : CommunityContentStatus.Visible,
        };
        repo.Setup(r => r.GetPostRowAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(postState == "missing" ? null : new CommunityPostRow(post, null, "B", 0, 0, false));
        repo.Setup(r => r.ListImagesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(postState == "emptyWithImage" ? [new CommunityImageInfo(Guid.NewGuid(), PostId, 10, 10, 0, CommunityImageStatus.Approved)] : []);
        repo.Setup(r => r.CountCommentsSinceAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("commentsToday").GetInt64());
        var body = d.Input.TryGetProperty("bodyLength", out var len) ? new string('a', len.GetInt32()) : d.InputString("body");
        var anon = d.InputString("isAnonymous");
        var svc = c.Create<CommunityCommentService>();

        var act = () => svc.CreateAsync(UserId, PostId, new CreateCommunityCommentInput(body == "null" ? null : body, anon == "null" ? null : bool.Parse(anon)));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.IsMine.Should().BeTrue();
            dto.Body.Length.Should().Be((int)d.Expected.GetProperty("bodyLength").GetInt64());
            repo.Verify(r => r.AddComment(It.Is<CommunityComment>(x => x.IsAnonymous == d.Expected.GetProperty("anonymous").GetBoolean())), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.AddComment(It.IsAny<CommunityComment>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task Delete_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        var state = d.InputString("comment");
        var comment = new CommunityComment
        {
            Id = EntityId, PostId = PostId, AuthorId = UserId, Body = "x",
            Status = state == "hidden" ? CommunityContentStatus.AutoHidden : CommunityContentStatus.Visible,
        };
        repo.Setup(r => r.GetOwnCommentAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(state == "own" || state == "hidden" ? comment : null);

        var act = () => c.Create<CommunityCommentService>().DeleteAsync(UserId, EntityId);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            repo.Verify(r => r.DeleteCommentContentAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.DeleteCommentContentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
