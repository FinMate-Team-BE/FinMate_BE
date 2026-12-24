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

public class GroupBillCreateReportTests(ITestOutputHelper output)
{
    private static readonly Guid GhostId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function300", typeof(GroupBillCreateReportTests).FullName!);

    private static Guid Who(string name) => name switch { "me" => UserId, "other" => OtherId, _ => GhostId };

    [Theory, MemberData(nameof(Cases))]
    public async Task CreateWithIdAsync_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.ShareTransactions, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Member }, GroupPermissions.All));
        c.M<IGroupRepository>().Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([
            new GroupMemberView(new GroupMember { UserId = UserId, GroupId = EntityId, Role = GroupRole.Member }, "Tôi", true),
            new GroupMemberView(new GroupMember { UserId = OtherId, GroupId = EntityId, Role = GroupRole.Member }, "Bạn", true)]);
        c.M<IGroupLedger>().Setup(r => r.RecomputeAsync(It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<GroupFundEntry>>(),
            It.IsAny<IReadOnlyCollection<GroupBill>>(), It.IsAny<IReadOnlyCollection<GroupScopeTouch>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var names = d.InputString("participants").Split('|');
        var shares = d.InputString("shares").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(long.Parse).ToArray();
        var splits = names.Select((n, i) => new GroupBillSplitInput(Who(n), shares.Length > i ? shares[i] : 0)).ToList();
        var command = new CreateGroupBillCommand(UserId, EntityId, d.InputString("title"), d.Input.GetProperty("amountCents").GetInt64(), Who(d.InputString("paidBy")), Now,
            Enum.Parse<GroupBillSplitMode>(d.InputString("splitMode")), splits, null, null, null);
        var billId = Guid.NewGuid();

        var act = () => c.Create<GroupBillService>().CreateWithIdAsync(command, billId);

        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupBillRepository>().Verify(r => r.AddBill(It.IsAny<GroupBill>()), Times.Never);
            return;
        }

        var result = await act();
        result.Id.Should().Be(billId);
        c.M<IGroupBillRepository>().Verify(r => r.AddBill(It.Is<GroupBill>(b => b.Id == billId
            && string.Join("|", b.Splits.Select(s => s.ShareCents)) == d.ExpectedString("splitShares")
            && b.Title == d.ExpectedString("title"))), Times.Once);
        c.M<IGroupBillRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
