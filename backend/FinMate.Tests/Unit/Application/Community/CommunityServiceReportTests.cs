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

public class CommunityServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid PostId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid PlaceId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function370", typeof(CommunityServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function371", typeof(CommunityServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function372", typeof(CommunityServiceReportTests).FullName!);
    public static IEnumerable<object[]> VoteCases => UnitReportCaseData.Ids("Function373", typeof(CommunityServiceReportTests).FullName!);
    public static IEnumerable<object[]> ProfileCases => UnitReportCaseData.Ids("Function374", typeof(CommunityServiceReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;
    private static long? Price(string s) => s == "null" ? null : long.Parse(s);
    private static IReadOnlyList<string>? Tags(string s) => s == "null" ? null : s.Length == 0 ? [] : s.Split(',');
    private static string? Text(UnitReportCaseData d, string key)
        => d.Input.TryGetProperty(key + "Length", out var len) ? new string('a', len.GetInt32()) : Opt(d.InputString(key));

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(CommunityCommentReportTests.UserFor(d.InputString("user")));
        return c;
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task CreatePost_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d);
        var repo = c.M<ICommunityRepository>();
        var place = d.InputString("place");
        var known = new CommunityPlace { Id = PlaceId, Name = "Bún chả Hương", NameKey = "bun cha huong", ProvinceCode = "ha-noi", HiddenAt = place == "hiddenFound" ? Now : null };
        repo.Setup(r => r.GetPlaceAsync(PlaceId, It.IsAny<CancellationToken>())).ReturnsAsync(place == "byId" ? known : null);
        repo.Setup(r => r.FindPlaceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(place is "found" or "hiddenFound" ? known : null);
        repo.Setup(r => r.CountPostsSinceAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("postsToday").GetInt64());
        var own = new CommunityPost { Id = PostId, AuthorId = UserId, Topic = "places", Title = "Cũ", Body = "Bài cũ", PlaceId = PlaceId, PriceCents = 30000 };
        repo.Setup(r => r.GetOwnPostForPlaceAsync(UserId, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("ownPostForPlace") ? own : null);
        var save = d.InputString("saves");
        var seq = repo.SetupSequence(r => r.TrySaveChangesAsync(It.IsAny<CancellationToken>()));
        foreach (var ok in save.Split(',')) seq = seq.ReturnsAsync(bool.Parse(ok));
        c.M<ISpentHereVerifier>().Setup(v => v.IsVerifiedAsync(UserId, It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("spentHere"));
        CommunityPost? added = null;
        repo.Setup(r => r.AddPost(It.IsAny<CommunityPost>())).Callback<CommunityPost>(p => added = p);
        var anon = d.InputString("isAnonymous");
        var input = new CreateCommunityPostInput(Opt(d.InputString("topic")), Text(d, "title"), Text(d, "body"), anon == "null" ? null : bool.Parse(anon), Tags(d.InputString("tags")),
            place == "byId" || place == "missingId" ? PlaceId : null, Opt(d.InputString("placeName")), Opt(d.InputString("province")), Opt(d.InputString("area")), null, Price(d.InputString("price")), null);

        var act = () => c.Create<CommunityService>().CreatePostAsync(UserId, input);

        if (d.ExpectedString("outcome") == "Success")
        {
            var result = await act();
            result.Created.Should().Be(d.Expected.GetProperty("created").GetBoolean());
            var post = result.Created ? added! : own;
            post.IsAnonymous.Should().Be(d.Expected.GetProperty("anonymous").GetBoolean());
            post.PriceCents.Should().Be(Price(d.ExpectedString("price")));
            post.SpentHereVerified.Should().Be(d.Expected.GetProperty("spentHere").GetBoolean());
            repo.Verify(r => r.AddPlace(It.IsAny<CommunityPlace>()), d.Expected.GetProperty("placeAdded").GetBoolean() ? Times.AtLeastOnce() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
        }
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task UpdatePost_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d);
        var repo = c.M<ICommunityRepository>();
        var state = d.InputString("post");
        var post = new CommunityPost
        {
            Id = PostId, AuthorId = UserId, Topic = state == "place" ? "places" : "experience", Title = "Tiêu đề", Body = "Nội dung", Tags = [],
            PlaceId = state == "place" ? PlaceId : null, PriceCents = state == "place" ? 30000 : null, IsAnonymous = true,
            Status = state == "hidden" ? CommunityContentStatus.AutoHidden : CommunityContentStatus.Visible,
        };
        repo.Setup(r => r.GetOwnPostAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(state == "missing" ? null : post);
        var anon = d.InputString("isAnonymous");
        var input = new UpdateCommunityPostInput(Text(d, "title"), Text(d, "body"), anon == "null" ? null : bool.Parse(anon), Tags(d.InputString("tags")), Price(d.InputString("price")));

        var act = () => c.Create<CommunityService>().UpdatePostAsync(UserId, PostId, input);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            post.Body.Should().Be(d.ExpectedString("body"));
            post.PriceCents.Should().Be(Price(d.ExpectedString("price")));
            post.IsAnonymous.Should().Be(d.Expected.GetProperty("anonymous").GetBoolean());
            post.EditedAt.Should().NotBeNull();
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task DeletePost_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        var state = d.InputString("post");
        repo.Setup(r => r.GetOwnPostAsync(PostId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(state is "own" or "hidden"
            ? new CommunityPost { Id = PostId, AuthorId = UserId, Status = state == "hidden" ? CommunityContentStatus.AutoHidden : CommunityContentStatus.Visible }
            : null);

        var act = () => c.Create<CommunityService>().DeletePostAsync(UserId, PostId);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            repo.Verify(r => r.DeletePostContentAsync(PostId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.DeletePostContentAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(VoteCases))]
    public async Task Vote_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var repo = c.M<ICommunityRepository>();
        var state = d.InputString("post");
        var post = new CommunityPost { Id = PostId, AuthorId = state == "own" ? UserId : OtherId };
        var voted = d.InputBool("alreadyVoted");
        repo.SetupSequence(r => r.GetPostRowAsync(PostId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(state == "missing" ? null : new CommunityPostRow(post, null, "B", 4, 0, voted))
            .ReturnsAsync(new CommunityPostRow(post, null, "B", 5, 0, true));
        repo.Setup(r => r.CountVotesSinceAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync((int)d.Input.GetProperty("votesLastHour").GetInt64());

        var act = () => c.Create<CommunityService>().VoteAsync(UserId, PostId);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.VoteCount.Should().Be(d.Expected.GetProperty("voteCount").GetInt32());
            dto.VotedByMe.Should().BeTrue();
            repo.Verify(r => r.AddVoteAsync(PostId, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), d.Expected.GetProperty("voteAdded").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.AddVoteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(ProfileCases))]
    public async Task UpdateProfile_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var user = d.InputBool("userExists")
            ? new User { Id = UserId, CommunityProvinceCode = Opt(d.InputString("currentProvince")), CommunityAreaCode = Opt(d.InputString("currentArea")), CommunityPromptsEnabled = true }
            : null;
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var prompts = d.InputString("promptsEnabled");
        var input = new UpdateCommunityProfileInput(Opt(d.InputString("province")), Opt(d.InputString("area")), prompts == "null" ? null : bool.Parse(prompts));

        var act = () => c.Create<CommunityService>().UpdateProfileAsync(UserId, input);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.ProvinceCode.Should().Be(Opt(d.ExpectedString("province")));
            dto.AreaCode.Should().Be(Opt(d.ExpectedString("area")));
            dto.PromptsEnabled.Should().Be(d.Expected.GetProperty("promptsEnabled").GetBoolean());
            c.M<IUserRepository>().Verify(r => r.UpdateAsync(user!, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IUserRepository>().Verify(r => r.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
