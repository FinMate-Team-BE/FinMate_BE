using System.Text.Json;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Approvals;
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

public class GroupApprovalServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function110", typeof(GroupApprovalServiceReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function111", typeof(GroupApprovalServiceReportTests).FullName!);

    private static (ReportServiceMocks C, GroupApproval Approval) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var command = new CreateGroupBillCommand(OtherId, EntityId, "Lunch", 100_000, OtherId, Now,
            GroupBillSplitMode.Equal, [new(OtherId, 0)], null, null, null);
        var approval = new GroupApproval { Id = EntityId, GroupId = EntityId, RequestedByUserId = OtherId, Kind = GroupApprovalKind.Bill,
            Status = Enum.Parse<GroupApprovalStatus>(d.InputString("status")), PayloadJson = JsonSerializer.Serialize(command, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        c.M<IGroupApprovalRepository>().Setup(r => r.GetAsync(EntityId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("approvalExists") ? approval : null);
        c.M<IGroupRepository>().Setup(r => r.ListActiveMembersAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([
            new GroupMemberView(new GroupMember { UserId = OtherId, GroupId = EntityId, Role = GroupRole.Member }, "Member", true)]);
        c.M<IGroupLedger>().Setup(r => r.RecomputeAsync(It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<GroupFundEntry>>(),
            It.IsAny<IReadOnlyCollection<GroupBill>>(), It.IsAny<IReadOnlyCollection<GroupScopeTouch>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return (c, approval);
    }

    [Theory, MemberData(nameof(ApproveCases))]
    public async Task Approve_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, approval) = Arrange(d);
        var act = () => c.Create<GroupApprovalService>().ApproveAsync(EntityId, UserId, EntityId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var result = await act(); result.Status.Should().Be(GroupApprovalStatus.Approved);
        approval.DecidedByUserId.Should().Be(UserId); approval.DecidedAt.Should().NotBeNull(); approval.ResultId.Should().NotBeNull();
        c.M<IGroupBillRepository>().Verify(r => r.AddBill(It.Is<GroupBill>(b => b.Id == approval.ResultId && b.AmountCents == 100_000)), Times.Once);
        c.M<IGroupBillRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(RejectCases))]
    public async Task Reject_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, approval) = Arrange(d);
        var act = () => c.Create<GroupApprovalService>().RejectAsync(EntityId, UserId, EntityId, d.InputNullableString("reason"));
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        var result = await act(); result.Status.Should().Be(GroupApprovalStatus.Rejected);
        approval.DecisionReason.Should().Be(d.Expected.GetProperty("reason").GetString());
        approval.DecidedByUserId.Should().Be(UserId);
        c.M<IGroupApprovalRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
