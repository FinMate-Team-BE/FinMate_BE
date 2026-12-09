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

public class GroupDebtServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function115", typeof(GroupDebtServiceReportTests).FullName!);
    [Theory, MemberData(nameof(Cases))]
    public async Task Settle_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = new ReportServiceMocks();
        var actor = new GroupMember { UserId = UserId, Role = GroupRole.Member };
        c.M<IGroupAccessService>().Setup(r => r.RequireMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, actor, GroupPermissions.All));
        c.M<IGroupRepository>().Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([
            new(actor, "Debtor", true), new(new GroupMember { UserId = OtherId }, "Creditor", true)]);
        var bill = new GroupBill { PaidByUserId = OtherId, AmountCents = 100_000, Splits = [new GroupBillSplit { UserId = UserId, ShareCents = 100_000 }] };
        c.M<IGroupBillRepository>().Setup(r => r.LoadDebtRowsAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupDebtRows([bill], []));
        var command = new CreateGroupSettlementCommand(UserId, EntityId, UserId, d.InputBool("samePerson") ? UserId : OtherId,
            d.Input.GetProperty("amountCents").GetInt64(), " paid ");
        var act = () => c.Create<GroupDebtService>().SettleAsync(command);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var result = await act(); result.AlreadyExisted.Should().BeFalse(); result.Settlement.AmountCents.Should().Be(command.AmountCents);
        c.M<IGroupBillRepository>().Verify(r => r.AddSettlement(It.Is<GroupSettlement>(s => s.FromUserId == UserId && s.ToUserId == OtherId && s.Note == "paid")), Times.Once);
        c.M<IGroupBillRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
