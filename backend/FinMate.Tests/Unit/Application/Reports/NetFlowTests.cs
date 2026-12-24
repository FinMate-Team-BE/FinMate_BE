using FinMate.Application.Reports;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Reports;

public class NetFlowTests
{
    [Theory]
    [InlineData(TransactionType.Debit, null, false, 100_000, 0, 0, true)]
    [InlineData(TransactionType.Debit, null, true, 0, 0, 0, false)]
    [InlineData(TransactionType.Credit, TransactionRelation.Reversal, false, 0, 0, 0, false)]
    [InlineData(TransactionType.Credit, TransactionRelation.Refund, false, -100_000, 0, 100_000, true)]
    [InlineData(TransactionType.Credit, null, false, 0, 100_000, 0, true)]
    [InlineData(TransactionType.Transfer, null, false, 0, 0, 0, true)]
    public void Of_ClassifiesEachFlowBranch(TransactionType type, TransactionRelation? relation, bool reversed,
        long spent, long income, long refunded, bool counted)
        => NetFlow.Of(type, relation, reversed, 100_000).Should().Be(new FlowParts(spent, income, refunded, counted));
}
