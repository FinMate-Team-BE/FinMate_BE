using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Community;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Community;

public class CommunityPolicyReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> AllowedCases => UnitReportCaseData.Ids("Function365", typeof(CommunityPolicyReportTests).FullName!);
    public static IEnumerable<object[]> CanPostCases => UnitReportCaseData.Ids("Function369", typeof(CommunityPolicyReportTests).FullName!);

    [Theory, MemberData(nameof(AllowedCases))]
    public void IsAllowed_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var text = d.Input.TryGetProperty("digitCount", out var n) ? "STK " + new string('1', n.GetInt32()) : d.InputString("text");

        var result = CommunityContentPolicy.IsAllowed(text == "null" ? null : text, new CommunitySettings().BannedWords);

        result.Should().Be(d.Expected.GetProperty("allowed").GetBoolean());
    }

    [Theory, MemberData(nameof(CanPostCases))]
    public async Task EnsureCanPost_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var user = CommunityCommentReportTests.UserFor(d.InputString("user"))!;

        var act = () => { CommunityRules.EnsureCanPost(user); return Task.CompletedTask; };

        if (d.ExpectedString("outcome") == "Success") await act.Should().NotThrowAsync();
        else await AssertErrorAsync(act, d);
    }
}
