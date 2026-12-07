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

public class GroupTransactionServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ShareCases => UnitReportCaseData.Ids("Function108", typeof(GroupTransactionServiceReportTests).FullName!);
    public static IEnumerable<object[]> UnshareCases => UnitReportCaseData.Ids("Function109", typeof(GroupTransactionServiceReportTests).FullName!);

    private static (ReportServiceMocks C, Transaction Row) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var row = new Transaction { Id = EntityId, UserId = UserId, TransactionType = TransactionType.Debit, Status = TransactionStatus.Confirmed,
            GroupId = d.InputBool("shared") ? OtherId : null, Relation = d.InputBool("isRefund") ? TransactionRelation.Refund : null,
            GroupFundEntryId = d.InputBool("fundLinked") ? OtherId : null };
        c.M<ITransactionRepository>().Setup(r => r.GetByIdAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("transactionExists") ? row : null);
        c.M<ITransactionRepository>().Setup(r => r.ListRelatedAsync(UserId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<IGroupLedger>().Setup(r => r.ResolveAsync(UserId, OtherId, null, row, null, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupShareTarget(OtherId, null));
        c.M<IGroupLedger>().Setup(r => r.ApplyAsync(row, null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return (c, row);
    }

    [Theory, MemberData(nameof(ShareCases))]
    public async Task Share_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, row) = Arrange(d);
        var act = () => c.Create<GroupTransactionService>().ShareAsync(UserId, EntityId, OtherId, null);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act();
        c.M<IGroupLedger>().Verify(r => r.MarkShared(row, It.IsAny<GroupShareTarget>(), UserId, It.IsAny<DateTimeOffset>()), Times.Once);
        c.M<IGroupLedger>().Verify(r => r.ApplyAsync(row, null, -1, It.IsAny<CancellationToken>()), Times.Once);
        c.M<IGroupLedger>().Verify(r => r.ApplyAsync(row, null, 1, It.IsAny<CancellationToken>()), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(UnshareCases))]
    public async Task Unshare_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, row) = Arrange(d);
        var act = () => c.Create<GroupTransactionService>().UnshareAsync(UserId, EntityId);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); row.GroupId.Should().BeNull(); row.GroupCategoryId.Should().BeNull(); row.SharedAt.Should().BeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(d.InputBool("shared") ? 1 : 0));
    }
}
