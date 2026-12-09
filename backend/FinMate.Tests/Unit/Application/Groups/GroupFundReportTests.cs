using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups.Funds;
using FinMate.Application.Transactions;
using FinMate.Application.Transactions.Transfers;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupFundReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ApplyCases => UnitReportCaseData.Ids("Function116", typeof(GroupFundReportTests).FullName!);
    public static IEnumerable<object[]> ConvertCases => UnitReportCaseData.Ids("Function117", typeof(GroupFundReportTests).FullName!);
    public static IEnumerable<object[]> RestoreCases => UnitReportCaseData.Ids("Function118", typeof(GroupFundReportTests).FullName!);

    [Theory, MemberData(nameof(ApplyCases))]
    public void Apply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var fund = new GroupFund { BalanceCents = d.Input.GetProperty("balanceCents").GetInt64(), NegativeEpisode = 2 };
        var crossed = GroupFundMath.Apply(fund, d.Input.GetProperty("deltaCents").GetInt64(), Now);
        crossed.Should().Be(d.Expected.GetProperty("crossed").GetBoolean());
        fund.BalanceCents.Should().Be(d.Expected.GetProperty("balanceCents").GetInt64());
        fund.NegativeEpisode.Should().Be(d.Expected.GetProperty("episode").GetInt32()); fund.UpdatedAt.Should().Be(Now);
    }

    private static (ReportServiceMocks C, Transaction Row, GroupFundEntry Entry) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var row = new Transaction { Id = EntityId, UserId = UserId, FinancialAccountId = OtherId, AmountCents = 100_000, TransactedAt = Now,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("type")), Status = Enum.Parse<TransactionStatus>(d.InputString("status")),
            GroupId = d.InputBool("groupShared") ? OtherId : null, CategoryId = OtherId };
        c.M<ITransactionRepository>().Setup(r => r.ListRelatedAsync(UserId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<ITransactionRepository>().Setup(r => r.ListDuplicateLinksToAsync(UserId, EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<IRefundLedger>().Setup(r => r.RecomputeAsync(UserId, It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<RefundScopeSnapshot>>(), It.IsAny<CancellationToken>())).ReturnsAsync(RefundEffects.None);
        return (c, row, new GroupFundEntry { Id = OtherId, OriginCategoryId = OtherId });
    }

    [Theory, MemberData(nameof(ConvertCases))]
    public async Task Convert_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, row, entry) = Arrange(d);
        var act = () => c.Create<GroupFundSourceConverter>().ConvertAsync(UserId, row, entry, Now);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        (await act()).Should().BeSameAs(RefundEffects.None);
        row.TransactionType.Should().Be(TransactionType.Transfer); row.CategoryId.Should().BeNull();
        row.GroupFundEntryId.Should().Be(entry.Id); row.GroupFundDirection.Should().Be(GroupFundDirection.Out);
        c.M<IMergeSnapshotRepository>().Verify(r => r.Add(It.IsAny<TransactionMergeSnapshot>()), Times.Once);
    }

    [Theory, MemberData(nameof(RestoreCases))]
    public async Task Restore_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, row, entry) = Arrange(d);
        row.GroupFundEntryId = entry.Id; row.GroupFundDirection = GroupFundDirection.Out;
        entry.OriginCategoryId = d.InputBool("originalCategoryExists") ? OtherId : null;
        (await c.Create<GroupFundSourceConverter>().RestoreAsync(UserId, row, entry)).Should().BeSameAs(RefundEffects.None);
        row.TransactionType.Should().Be(TransactionType.Debit); row.CategoryId.Should().Be(entry.OriginCategoryId);
        row.GroupFundEntryId.Should().BeNull(); row.GroupFundDirection.Should().BeNull();
    }
}
