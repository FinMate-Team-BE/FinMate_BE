using FinMate.Application.Reports;
using FinMate.Application.Transactions;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Reports;

public class CashFlowDayTests
{
    [Fact]
    public void ByDay_UsesVietnamMidnight_AndSortsDates()
    {
        var account = Guid.NewGuid();
        CashFlowRow Row(int hour, int minute, long amount) => new(new(2026, 11, 1, hour, minute, 0, TimeSpan.Zero),
            TransactionType.Debit, amount, false, null, false, account, false, TransferLegs.Of(TransactionType.Debit, account, null, amount));
        var days = CashFlowCalculator.ByDay([Row(17, 0, 200_000), Row(16, 59, 100_000)], null);
        days.Select(d => d.Date).Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 2));
        days.Select(d => d.SpentCents).Should().Equal(100_000, 200_000);
    }

    [Fact]
    public void ByDay_CashFlowOnlyDays_CanBeExcluded()
    {
        var account = Guid.NewGuid();
        var row = new CashFlowRow(DateTimeOffset.UnixEpoch, TransactionType.Debit, 100_000, true, null, false,
            account, false, TransferLegs.Of(TransactionType.Debit, account, null, 100_000));
        CashFlowCalculator.ByDay([row], null, includeCashFlowOnlyDays: false).Should().BeEmpty();
    }

    [Fact]
    public void Period_EmptyDays_ReturnsZeroTotals()
    {
        var result = CashFlowCalculator.Period([]);
        (result.SpentCents, result.IncomeCents, result.Count, result.RefundedCents).Should().Be((0L, 0L, 0, 0L));
        (result.CashFlow.NetCents, result.CashFlow.TotalInflowCents, result.CashFlow.TotalOutflowCents).Should().Be((0L, 0L, 0L));
    }
}
