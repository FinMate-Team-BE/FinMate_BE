using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Bills;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupDebtQueryReportTests(ITestOutputHelper output)
{
    private static readonly Guid FormerId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static IEnumerable<object[]> BalanceCases => UnitReportCaseData.Ids("Function301", typeof(GroupDebtQueryReportTests).FullName!);
    public static IEnumerable<object[]> RemindCases => UnitReportCaseData.Ids("Function302", typeof(GroupDebtQueryReportTests).FullName!);
    public static IEnumerable<object[]> SummaryCases => UnitReportCaseData.Ids("Function303", typeof(GroupDebtQueryReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    /// <summary>me = UserId, other = OtherId. A bill paid by <paramref name="payer"/> where <paramref name="debtor"/> owes the whole amount.</summary>
    private static GroupBill Bill(Guid payer, Guid debtor, long amount)
        => new() { PaidByUserId = payer, AmountCents = amount, Splits = [new GroupBillSplit { UserId = debtor, ShareCents = amount }] };

    private static ReportServiceMocks Arrange(UnitReportCaseData d, GroupPermission permissions, DebtSettlementMethod method = DebtSettlementMethod.Manual)
    {
        var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, DebtSettlementMethod = method };
        var me = new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Member };
        var access = new GroupAccess(group, me, permissions);
        c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, It.IsAny<GroupPermission>(), It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupAccessService>().Setup(r => r.RequireMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupRepository>().Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([
            new GroupMemberView(me, "Tôi", true), new GroupMemberView(new GroupMember { GroupId = EntityId, UserId = OtherId }, "Bạn", true)]);
        return c;
    }

    [Theory, MemberData(nameof(BalanceCases))]
    public async Task GetBalances_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d, GroupPermissions.All, Enum.Parse<DebtSettlementMethod>(d.InputString("method")));
        var bills = new List<GroupBill>();
        if (L(d, "iOweOtherCents") > 0) bills.Add(Bill(OtherId, UserId, L(d, "iOweOtherCents")));
        if (L(d, "formerOwesMeCents") > 0) bills.Add(Bill(UserId, FormerId, L(d, "formerOwesMeCents")));
        c.M<IGroupBillRepository>().Setup(r => r.LoadDebtRowsAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupDebtRows(bills, []));
        c.M<IUserRepository>().Setup(r => r.GetByIdIncludingDeletedAsync(FormerId, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = FormerId, DisplayName = "Cũ" });

        var result = await c.Create<GroupDebtService>().GetBalancesAsync(EntityId, UserId);

        result.Members.Single(m => m.UserId == UserId).NetCents.Should().Be(d.Expected.GetProperty("myNetCents").GetInt64());
        result.Members.Count.Should().Be((int)d.Expected.GetProperty("rowCount").GetInt64());
        (result.Transfers?.Count ?? -1).Should().Be((int)d.Expected.GetProperty("transferCount").GetInt64());
    }

    [Theory, MemberData(nameof(RemindCases))]
    public async Task Remind_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = Arrange(d, d.InputBool("canManage") ? GroupPermissions.All : GroupPermission.ViewOverview);
        var bills = new List<GroupBill>();
        if (L(d, "otherOwesMeCents") > 0) bills.Add(Bill(UserId, OtherId, L(d, "otherOwesMeCents")));
        if (L(d, "iOweOtherCents") > 0) bills.Add(Bill(OtherId, UserId, L(d, "iOweOtherCents")));
        c.M<IGroupBillRepository>().Setup(r => r.LoadDebtRowsAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupDebtRows(bills, []));
        var hoursAgo = L(d, "lastReminderHoursAgo");
        c.M<IGroupBillRepository>().Setup(r => r.LastReminderAtAsync(EntityId, OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(hoursAgo < 0 ? null : DateTimeOffset.UtcNow.AddHours(-hoursAgo));
        var target = d.InputString("debtor") == "other" ? OtherId : FormerId;

        var act = () => c.Create<GroupDebtService>().RemindAsync(EntityId, UserId, target);

        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); c.M<IGroupBillRepository>().Verify(r => r.AddReminder(It.IsAny<GroupDebtReminder>()), Times.Never); return; }
        (await act()).Sent.Should().Equal(OtherId);
        c.M<IGroupBillRepository>().Verify(r => r.AddReminder(It.Is<GroupDebtReminder>(x => x.DebtorUserId == OtherId && x.SentByUserId == UserId)), Times.Once);
    }

    [Theory, MemberData(nameof(SummaryCases))]
    public async Task Summary_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var groups = new Mock<IGroupRepository>();
        var count = (int)L(d, "groupCount");
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        groups.Setup(g => g.ListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(ids.Select(id =>
            new GroupWithMembership(new Group { Id = id, Name = "N", ClosingDay = 31 }, new GroupMember { GroupId = id, UserId = UserId, Role = GroupRole.Owner }, 2)).ToList());
        var bills = new Mock<IGroupBillRepository>();
        bills.Setup(b => b.SumUserShareAsync(It.IsAny<Guid>(), UserId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(L(d, "sharePerGroupCents"));
        var owe = L(d, "iOwePerGroupCents");
        bills.Setup(b => b.LoadDebtRowsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(
            d.InputBool("hasDebtRows") ? new GroupDebtRows([Bill(OtherId, UserId, Math.Max(owe, 1))], owe == 0 ? [new GroupSettlement { FromUserId = UserId, ToUserId = OtherId, AmountCents = 1 }] : []) : new GroupDebtRows([], []));
        var reports = new Mock<IGroupReportService>();
        reports.Setup(r => r.GetMonthlyAsync(It.IsAny<Guid>(), UserId, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GroupMonthlyReportDto(2026, 12, L(d, "spentPerGroupCents"), 0, [], []));

        var result = await new GroupSummaryService(groups.Object, bills.Object, reports.Object).GetAsync(UserId, 2026, 12);

        result.ActiveGroupCount.Should().Be(count);
        result.TotalSpentCents.Should().Be(d.Expected.GetProperty("totalSpentCents").GetInt64());
        result.MyShareDueCents.Should().Be(d.Expected.GetProperty("shareDueCents").GetInt64());
        var payable = d.Expected.GetProperty("payableCents").GetInt64();
        result.MyPayableCents.Should().Be(payable < 0 ? null : payable);
        (result.ClosingDate is null).Should().Be(count == 0);
    }
}
