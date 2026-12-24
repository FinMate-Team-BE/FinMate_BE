using System.Text.Json;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Approvals;
using FinMate.Application.Groups.Bills;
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

public class GroupApprovalServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ApproveCases => UnitReportCaseData.Ids("Function110", typeof(GroupApprovalServiceReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function111", typeof(GroupApprovalServiceReportTests).FullName!);
    public static IEnumerable<object[]> SubmitBillCases => UnitReportCaseData.Ids("Function298", typeof(GroupApprovalServiceReportTests).FullName!);
    public static IEnumerable<object[]> SubmitFundCases => UnitReportCaseData.Ids("Function299", typeof(GroupApprovalServiceReportTests).FullName!);

    private static ReportServiceMocks ArrangeSubmit(UnitReportCaseData d, GroupPermission permission)
    {
        var c = new ReportServiceMocks();
        var threshold = d.Input.GetProperty("thresholdCents").GetInt64();
        var group = new Group { Id = EntityId, RequireApprovalAboveCents = threshold == 0 ? null : threshold };
        var member = new GroupMember { GroupId = EntityId, UserId = OtherId, Role = Enum.Parse<GroupRole>(d.InputString("role")) };
        c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, OtherId, permission, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GroupAccess(group, member, GroupPermissions.All));
        c.M<IGroupApprovalRepository>().Setup(r => r.GetDisplayNameAsync(OtherId, It.IsAny<CancellationToken>())).ReturnsAsync("Member");
        return c;
    }

    private static void AssertSubmitted(ReportServiceMocks c, UnitReportCaseData d, GroupApprovalDto? result)
    {
        if (!d.Expected.GetProperty("submitted").GetBoolean())
        {
            result.Should().BeNull();
            c.M<IGroupApprovalRepository>().Verify(r => r.Add(It.IsAny<GroupApproval>()), Times.Never);
            return;
        }

        result!.Status.Should().Be(GroupApprovalStatus.Pending);
        result.AmountCents.Should().Be(d.Expected.GetProperty("amountCents").GetInt64());
        result.Title.Should().Be(d.ExpectedString("title"));
    }

    [Theory, MemberData(nameof(SubmitBillCases))]
    public async Task TrySubmitBill_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = ArrangeSubmit(d, GroupPermission.ShareTransactions);
        var command = new CreateGroupBillCommand(OtherId, EntityId, d.InputString("title"), d.Input.GetProperty("amountCents").GetInt64(), OtherId, Now,
            GroupBillSplitMode.Equal, [new(OtherId, 0)], null, null, null);

        var result = await c.Create<GroupApprovalService>().TrySubmitBillAsync(command);

        AssertSubmitted(c, d, result);
        if (result is not null)
        {
            c.M<IGroupApprovalRepository>().Verify(r => r.Add(It.Is<GroupApproval>(a => a.Kind == GroupApprovalKind.Bill)), Times.Once);
        }
    }

    [Theory, MemberData(nameof(SubmitFundCases))]
    public async Task TrySubmitFundEntry_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = ArrangeSubmit(d, GroupPermission.RecordFundEntries);
        var sourceAmount = d.Input.GetProperty("sourceTransactionCents").GetInt64();
        Guid? sourceId = sourceAmount < 0 ? null : Guid.NewGuid();
        if (sourceId is { } id)
        {
            c.M<ITransactionRepository>().Setup(r => r.GetByIdAsync(id, OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(new Transaction { Id = id, AmountCents = sourceAmount });
        }

        Guid? requestId = d.InputBool("repeatRequest") ? Guid.NewGuid() : null;
        if (requestId is { } rid)
        {
            c.M<IGroupApprovalRepository>().Setup(r => r.GetByClientRequestAsync(EntityId, OtherId, rid, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GroupApproval { Id = EntityId, GroupId = EntityId, RequestedByUserId = OtherId, Kind = GroupApprovalKind.FundEntry, AmountCents = d.Input.GetProperty("amountCents").GetInt64(), Title = "Đã gửi" });
        }

        var merchant = d.InputString("merchantName").Trim();
        var command = new CreateGroupFundEntryCommand(OtherId, EntityId, EntityId, Enum.Parse<GroupFundEntryKind>(d.InputString("kind")), d.Input.GetProperty("amountCents").GetInt64(), Now,
            MerchantName: merchant.Length == 0 ? null : merchant, FromTransactionId: sourceId, ClientRequestId: requestId);

        var result = await c.Create<GroupApprovalService>().TrySubmitFundEntryAsync(command);

        if (requestId is not null)
        {
            result!.Title.Should().Be("Đã gửi");
            c.M<IGroupApprovalRepository>().Verify(r => r.Add(It.IsAny<GroupApproval>()), Times.Never);
            return;
        }

        AssertSubmitted(c, d, result);
    }

    private static (ReportServiceMocks C, GroupApproval Approval) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var owner = new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Owner };
        c.M<IGroupAccessService>().Setup(r => r.RequireOwnerAsync(EntityId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, owner, GroupPermissions.All));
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
