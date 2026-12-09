using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupReportServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid GroupCategoryId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function326", typeof(GroupReportServiceReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    private static GroupReportRow Row(UnitReportCaseData d, TransactionType type, long amount, TransactionRelation? relation = null)
        => d.InputString("category") switch
        {
            "group" => new(UserId, "An", true, type, amount, GroupCategoryId, "Điện nước", CategoryId, "Ăn uống", true, relation),
            "personal" => new(UserId, "An", true, type, amount, null, null, CategoryId, "Riêng tôi", false, relation),
            _ => new(UserId, "An", true, type, amount, null, null, CategoryId, "Ăn uống", true, relation),
        };

    [Theory, MemberData(nameof(Cases))]
    public async Task GetMonthly_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.ViewOverview, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));

        var shared = new List<GroupReportRow>();
        if (L(d, "sharedSpendCents") > 0) shared.Add(Row(d, TransactionType.Debit, L(d, "sharedSpendCents")));
        if (L(d, "sharedIncomeCents") > 0) shared.Add(Row(d, TransactionType.Credit, L(d, "sharedIncomeCents")));
        if (L(d, "refundCents") > 0) shared.Add(Row(d, TransactionType.Credit, L(d, "refundCents"), TransactionRelation.Refund));
        var fund = new List<GroupFundExpenseRow>();
        if (L(d, "fundSpendCents") > 0) fund.Add(new(OtherId, "Bình", true, L(d, "fundSpendCents"), null, null, CategoryId, "Ăn uống"));
        if (L(d, "formerFundCents") > 0) fund.Add(new(null, null, false, L(d, "formerFundCents"), null, null, CategoryId, "Ăn uống"));
        var bills = new List<GroupFundExpenseRow>();
        if (L(d, "billSpendCents") > 0) bills.Add(new(UserId, "An", true, L(d, "billSpendCents"), null, null, CategoryId, "Ăn uống"));
        c.M<IGroupFinanceRepository>().Setup(r => r.ListReportRowsAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(shared);
        c.M<IGroupFundRepository>().Setup(r => r.ListExpenseRowsAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(fund);
        c.M<IGroupBillRepository>().Setup(r => r.ListExpenseRowsAsync(EntityId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(bills);

        var service = new GroupReportService(c.M<IGroupFinanceRepository>().Object, c.M<IGroupAccessService>().Object, c.M<IGroupFundRepository>().Object, c.M<IGroupBillRepository>().Object);
        var act = () => service.GetMonthlyAsync(EntityId, UserId, (int)L(d, "year"), (int)L(d, "month"));
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var report = await act();
        long E(string k) => d.Expected.GetProperty(k).GetInt64();
        report.TotalSpentCents.Should().Be(E("totalSpentCents"));
        report.TotalIncomeCents.Should().Be(E("totalIncomeCents"));
        report.RefundedCents.Should().Be(E("refundedCents"));
        report.FundSpentCents.Should().Be(E("fundSpentCents"));
        report.ByMember.Should().HaveCount((int)E("memberCount"));
        (report.ByCategory.FirstOrDefault()?.CategoryName ?? "none").Should().Be(d.ExpectedString("topCategory"));
        (report.FormerMembers?.TotalSpentCents ?? 0).Should().Be(E("formerSpentCents"));
    }
}
