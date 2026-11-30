using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.NetWorth;
using FinMate.Application.NetWorth.Queries;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.NetWorth;

/// <summary>Tài sản ròng: BR-19 (tổng tài sản), BR-20 (tổng nợ), BR-21 (ròng) và việc không đếm một khoản nợ hai lần.</summary>
public class GetNetWorthQueryHandlerTests
{
    private const string Duplicate = "possible_duplicate_debt";
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateOnly NextDue = new(2026, 11, 25);
    private static readonly DateOnly OutsideWindow = new(2027, 6, 1);

    private readonly List<FinancialAccount> _wallets = [];
    private readonly List<Loan> _loans = [];
    private readonly List<RecurringItem> _items = [];

    private static FinancialAccount Wallet(long balance, bool inForecast = true) => new()
    {
        Id = Guid.NewGuid(), UserId = UserId, AccountName = "Ví", AccountType = AccountType.Cash, BalanceCents = balance,
        IncludeInForecast = inForecast,
    };

    private static Loan Loan(
        long principal, LoanDirection direction = LoanDirection.Borrow, DateOnly? due = null, long repaid = 0,
        LoanStatus status = LoanStatus.Open) => new()
    {
        Id = Guid.NewGuid(), UserId = UserId, Direction = direction, Title = "Khoản vay", Counterparty = "Người quen",
        PrincipalCents = principal, RepaidCents = repaid, DueDate = due, Status = status,
    };

    // Số kỳ còn lại = total - paid.
    private static RecurringItem Installment(
        long amount, int? total = 10, int paid = 0, RecurringStatus status = RecurringStatus.Active,
        RecurringDirection direction = RecurringDirection.Outflow, DateOnly? end = null) => new()
    {
        Id = Guid.NewGuid(), UserId = UserId, Name = "Trả góp", AmountCents = amount, Cadence = RecurringCadence.Monthly,
        NextDueDate = NextDue, AnchorDay = NextDue.Day, TotalOccurrences = total, PrepaidOccurrences = paid, Status = status,
        Direction = direction, EndDate = end,
    };

    private async Task<NetWorthDto> GetAsync()
    {
        // Mock nghiêm ngặt: chỉ trả lời đúng userId của người hỏi.
        var accounts = new Mock<IFinancialAccountRepository>(MockBehavior.Strict);
        accounts.Setup(r => r.GetListByUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_wallets);
        var loans = new Mock<ILoanRepository>(MockBehavior.Strict);
        loans.Setup(r => r.ListOpenAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_loans);
        var items = new Mock<IRecurringItemRepository>(MockBehavior.Strict);
        items.Setup(r => r.ListAsync(UserId, null, It.IsAny<CancellationToken>())).ReturnsAsync(_items);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));

        var handler = new GetNetWorthQueryHandler(accounts.Object, loans.Object, items.Object, config.Object);
        return await handler.HandleAsync(new GetNetWorthQuery(UserId));
    }

    [Fact]
    public async Task EveryWalletCountsAsItIs_IncludingHiddenFromForecastAndNegative()
    {
        _wallets.AddRange([Wallet(5_000_000), Wallet(20_000_000, inForecast: false), Wallet(-1_000_000)]);

        var result = await GetAsync();

        (result.WalletsCents, result.TotalAssetsCents, result.NetWorthCents).Should().Be((24_000_000L, 24_000_000L, 24_000_000L));
        result.Wallets.Should().HaveCount(3);
    }

    [Fact]
    public async Task MoneyLentIsAnAsset_AndMoneyBorrowedIsADebt_EvenWithoutADueDate()
    {
        _loans.AddRange(
        [
            Loan(3_000_000, LoanDirection.Lend, repaid: 1_000_000),
            Loan(7_000_000, repaid: 2_000_000),
            Loan(400_000, due: new DateOnly(2030, 1, 1)),
            Loan(900_000, repaid: 900_000),
            Loan(800_000, status: LoanStatus.WrittenOff),
        ]);

        var result = await GetAsync();

        (result.ReceivablesCents, result.LoanDebtCents).Should().Be((2_000_000L, 5_400_000L));
        (result.TotalAssetsCents, result.TotalLiabilitiesCents, result.NetWorthCents).Should().Be((2_000_000L, 5_400_000L, -3_400_000L));
        result.Receivables.Should().ContainSingle().Which.RemainingCents.Should().Be(2_000_000);
        result.LoanDebts.Should().HaveCount(2).And.OnlyContain(l => l.Counted);
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task InstallmentDebtIsRemainingPeriodsTimesAmount_ForActiveAndPausedOutflowsWithATotal()
    {
        _items.AddRange(
        [
            Installment(1_000_000, total: 12, paid: 2),
            Installment(500_000, total: 4, status: RecurringStatus.Paused),
            Installment(900_000, total: 3, paid: 3),
            Installment(900_000, status: RecurringStatus.Completed),
            Installment(900_000, status: RecurringStatus.Suggested),
            Installment(900_000, direction: RecurringDirection.Inflow),
            Installment(900_000, total: null, end: new DateOnly(2027, 1, 1)),
            Installment(900_000, total: null),
        ]);

        var result = await GetAsync();

        result.InstallmentDebtCents.Should().Be(12_000_000);
        result.InstallmentDebts.Select(i => (i.RemainingPeriods, i.RemainingCents))
            .Should().BeEquivalentTo(new[] { (10, 10_000_000L), (4, 2_000_000L) });
    }

    [Fact]
    public async Task ALoanEqualToOnePeriodDueInItsPaymentWindowIsCountedOnce()
    {
        var installment = Installment(2_000_000, total: 5);
        var loan = Loan(2_000_000, due: NextDue.AddDays(1));
        _items.Add(installment);
        _loans.Add(loan);

        var result = await GetAsync();

        (result.LoanDebtCents, result.InstallmentDebtCents, result.TotalLiabilitiesCents).Should().Be((0L, 10_000_000L, 10_000_000L));
        result.LoanDebts.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { LoanId = loan.Id, Counted = false, DuplicateOfRecurringItemId = (Guid?)installment.Id });
        result.Warnings.Should().Equal(Duplicate);
    }

    [Fact]
    public async Task ALoanEqualToTheWholeRemainingAmountIsCountedOnce_WhateverItsDueDate()
    {
        _items.Add(Installment(2_000_000, total: 5, paid: 1));
        _loans.Add(Loan(9_000_000, repaid: 1_000_000));

        var result = await GetAsync();

        (result.LoanDebtCents, result.TotalLiabilitiesCents).Should().Be((0L, 8_000_000L));
        result.Warnings.Should().Equal(Duplicate);
    }

    [Theory]
    [InlineData(2_000_000, false)]   // đúng một kỳ nhưng hạn ngoài cửa sổ trả
    [InlineData(2_000_000, true)]    // đúng một kỳ nhưng không có hạn
    [InlineData(4_000_000, false)]   // hai kỳ: không đoán
    [InlineData(10_000_001, false)]
    public async Task NoOtherMatchingIsGuessed(long remaining, bool undated)
    {
        _items.Add(Installment(2_000_000, total: 5));
        _loans.Add(Loan(remaining, due: undated ? null : OutsideWindow));

        var result = await GetAsync();

        result.TotalLiabilitiesCents.Should().Be(10_000_000 + remaining);
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task MoneyLentIsNeverMatchedWithAnInstallment()
    {
        _items.Add(Installment(2_000_000, total: 5));
        _loans.Add(Loan(10_000_000, LoanDirection.Lend));

        var result = await GetAsync();

        (result.TotalAssetsCents, result.TotalLiabilitiesCents).Should().Be((10_000_000L, 10_000_000L));
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task OneInstallmentAbsorbsAtMostOneLoan_TheOnePeriodMatchFirst_SoDebtIsNotUnderstated()
    {
        _items.Add(Installment(2_000_000, total: 5));
        var whole = Loan(10_000_000);
        var onePeriod = Loan(2_000_000, due: NextDue);
        _loans.AddRange([whole, onePeriod]);

        var result = await GetAsync();

        result.LoanDebts.Single(l => !l.Counted).LoanId.Should().Be(onePeriod.Id);
        (result.LoanDebtCents, result.TotalLiabilitiesCents).Should().Be((10_000_000L, 20_000_000L));
    }

    [Fact]
    public async Task TwoInstallmentsCanEachAbsorbOneLoan()
    {
        _items.AddRange([Installment(2_000_000, total: 5), Installment(2_000_000, total: 5)]);
        _loans.AddRange([Loan(10_000_000), Loan(10_000_000), Loan(10_000_000)]);

        var result = await GetAsync();

        result.LoanDebts.Count(l => !l.Counted).Should().Be(2);
        result.TotalLiabilitiesCents.Should().Be(30_000_000);
    }

    [Fact]
    public async Task AUserWithNothingGetsZerosAndEmptyLists()
    {
        var result = await GetAsync();

        (result.TotalAssetsCents, result.TotalLiabilitiesCents, result.NetWorthCents).Should().Be((0L, 0L, 0L));
        result.Wallets.Should().BeEmpty();
        result.Receivables.Should().BeEmpty();
        result.LoanDebts.Should().BeEmpty();
        result.InstallmentDebts.Should().BeEmpty();
        result.Warnings.Should().BeEmpty();
    }
}
