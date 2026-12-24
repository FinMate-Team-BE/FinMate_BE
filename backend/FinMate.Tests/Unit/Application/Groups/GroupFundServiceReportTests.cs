using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Funds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupFundServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid FundId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function307", typeof(GroupFundServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function308", typeof(GroupFundServiceReportTests).FullName!);
    public static IEnumerable<object[]> SummaryCases => UnitReportCaseData.Ids("Function309", typeof(GroupFundServiceReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    private static string Name(UnitReportCaseData d)
        => d.Input.TryGetProperty("nameLength", out var n) ? new string('q', (int)n.GetInt64()) : d.InputString("name");

    private static string? Opt(string value) => value == "null" ? null : value;

    private static ReportServiceMocks Arrange(UnitReportCaseData d, GroupPermission needed)
    {
        var c = new ReportServiceMocks();
        var allowed = d.InputBool("canManage") || needed == GroupPermission.ViewOverview;
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, needed, It.IsAny<CancellationToken>()));
        if (allowed) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private static async Task<bool> ErrorAsync(Func<Task> act, UnitReportCaseData d, ReportServiceMocks c)
    {
        if (d.ExpectedString("outcome") == "Success") return false;
        await AssertErrorAsync(act, d);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        return true;
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ManageFunds);
        c.M<IGroupFundRepository>().Setup(r => r.CountActiveAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync((int)L(d, "activeFunds"));
        var act = () => c.Create<GroupFundService>().CreateAsync(new CreateGroupFundCommand(UserId, EntityId, Name(d), Opt(d.InputString("note"))));
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name")); dto.Note.Should().Be(Opt(d.ExpectedString("note"))); dto.BalanceCents.Should().Be(0);
        c.M<IGroupFundRepository>().Verify(r => r.Add(It.IsAny<GroupFund>()), Times.Once);
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ManageFunds);
        var fund = new GroupFund { Id = FundId, GroupId = EntityId, Name = "Quỹ cũ", Note = "Ghi chú cũ" };
        c.M<IGroupFundRepository>().Setup(r => r.GetAsync(EntityId, FundId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("fundExists") ? fund : null);
        var act = () => c.Create<GroupFundService>().UpdateAsync(new UpdateGroupFundCommand(UserId, EntityId, FundId, Opt(Name(d)), Opt(d.InputString("note"))));
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name")); dto.Note.Should().Be(Opt(d.ExpectedString("note")));
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(SummaryCases))]
    public async Task Summary_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ViewOverview);
        c.M<IGroupFundRepository>().Setup(r => r.GetAsync(EntityId, FundId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("fundExists") ? new GroupFund { Id = FundId } : null);
        c.M<IGroupFundRepository>().Setup(r => r.SumBeforeAsync(FundId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(L(d, "openingCents"));
        GroupFundEntryView Line(GroupFundEntryKind kind, long amount, Guid member) => new(new GroupFundEntry { Kind = kind, AmountCents = amount, MemberUserId = member }, "Tên", true, null, false);
        var lines = new List<GroupFundEntryView>();
        foreach (var (key, kind) in new[] { ("contributedCents", GroupFundEntryKind.Contribution), ("spentCents", GroupFundEntryKind.Expense), ("withdrawnCents", GroupFundEntryKind.Withdrawal), ("adjustmentCents", GroupFundEntryKind.Adjustment) })
        {
            if (L(d, key) != 0) { lines.Add(Line(kind, L(d, key), UserId)); }
        }
        if (d.InputBool("secondContributor")) lines.Add(Line(GroupFundEntryKind.Contribution, 10_000, OtherId));
        c.M<IGroupFundRepository>().Setup(r => r.ListEntriesInRangeAsync(FundId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(lines);
        var act = () => c.Create<GroupFundSummaryService>().GetAsync(EntityId, UserId, FundId, (int)L(d, "year"), (int)L(d, "month"));
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var dto = await act();
        dto.ClosingCents.Should().Be(d.Expected.GetProperty("closingCents").GetInt64());
        dto.ContributionsByMember.Count.Should().Be((int)d.Expected.GetProperty("contributorCount").GetInt64());
    }
}
