using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.SafeSpend;

/// <summary>Các khoản trừ B, C, D, E, thu nhập A và chi đã ghi S của BR-SAFE.</summary>
public class SafeSpendComponentsTests
{
    private const int GraceDays = 5;
    private static readonly DateOnly Today = new(2026, 11, 20);
    private static readonly ForecastRules Rules = new(90, 30, 15, 25, 35, 6, 8, 3, 3, GraceDays);

    private static RecurringItem Item(
        long amount, RecurringCadence cadence = RecurringCadence.Monthly, RecurringStatus status = RecurringStatus.Active,
        RecurringDirection direction = RecurringDirection.Outflow, int? total = null, DateOnly? next = null,
        DateOnly? end = null, DateOnly? lastSeen = null) => new()
    {
        Id = Guid.NewGuid(),
        AmountCents = amount,
        Cadence = cadence,
        Status = status,
        Direction = direction,
        TotalOccurrences = total,
        NextDueDate = next ?? new DateOnly(2026, 11, 25),
        EndDate = end,
        LastSeenAt = lastSeen is { } d ? new DateTimeOffset(d.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7)) : null,
    };

    private static Loan Loan(long remaining, DateOnly? due, LoanDirection direction = LoanDirection.Borrow) => new()
    {
        Id = Guid.NewGuid(),
        Direction = direction,
        PrincipalCents = remaining,
        DueDate = due,
        Status = LoanStatus.Open,
    };

    private static SafeSpendCosts Costs(IReadOnlyList<RecurringItem> items, params Loan[] loans)
        => SafeSpendComponents.MonthlyCosts(items, loans, Today, GraceDays);

    // Kế hoạch tháng dùng đúng các khoản người dùng đã khai ở "Các khoản phải trừ": theo danh mục nếu khoản có danh mục, còn lại là "khác" (trả nợ, khoản không có danh mục).
    [Fact]
    public void PlanCosts_GroupFixedItemsByCategory_AndKeepTheRestAsOther_SumsToTheSafeSpendCosts()
    {
        var housing = Guid.NewGuid();
        var bills = Guid.NewGuid();
        var rent = Item(2_500_000); rent.CategoryId = housing;
        var internet = Item(300_000, RecurringCadence.Weekly); internet.CategoryId = bills;
        var insurance = Item(6_000_000, RecurringCadence.Yearly); insurance.CategoryId = bills;
        var nameless = Item(400_000);                       // không có danh mục
        var installment = Item(1_000_000, total: 6); installment.CategoryId = housing; // trả góp luôn là nợ, không vào danh mục
        var items = new[] { rent, internet, insurance, nameless, installment };

        var plan = SafeSpendComponents.PlanCosts(items, [], Today, GraceDays);
        var costs = SafeSpendComponents.MonthlyCosts(items, [], Today, GraceDays);

        plan.ByCategory[housing].Should().Be(2_500_000);
        plan.ByCategory[bills].Should().Be(1_300_000 + 500_000, "tuần quy về tháng + khoản năm chia 12");
        plan.Other.Should().Be(400_000 + 1_000_000);
        (plan.ByCategory.Values.Sum() + plan.Other).Should().Be(costs.Debt + costs.Fixed + costs.Irregular);
    }

    [Fact]
    public void WeeklyAndMonthlyAreFixed_YearlyIsSpreadOverTwelveMonths()
    {
        var costs = Costs(
        [
            Item(300_000, RecurringCadence.Weekly),
            Item(5_000_000),
            Item(6_000_000, RecurringCadence.Yearly),
        ]);

        (costs.Debt, costs.Fixed, costs.Irregular).Should().Be((0L, 6_300_000L, 500_000L));
    }

    [Fact]
    public void AnItemWithATotalNumberOfPeriodsIsAnInstallment_SoItIsDebtNotFixedCost()
    {
        var costs = Costs([Item(2_000_000, total: 12)]);

        (costs.Debt, costs.Fixed).Should().Be((2_000_000L, 0L));
    }

    [Fact]
    public void OnlyTrackedOutflowsCount_AndAFinishedItemStillCountsForTheMonthItWasPaidIn()
    {
        var costs = Costs(
        [
            Item(1_000_000, status: RecurringStatus.Completed, lastSeen: new DateOnly(2026, 11, 3)),
            Item(2_000_000, status: RecurringStatus.Completed, lastSeen: new DateOnly(2026, 10, 28)),
            Item(4_000_000, status: RecurringStatus.Paused),
            Item(8_000_000, status: RecurringStatus.Cancelled),
            Item(16_000_000, status: RecurringStatus.Suggested),
            Item(32_000_000, direction: RecurringDirection.Inflow),
            Item(64_000_000, end: new DateOnly(2026, 10, 31)),
        ]);

        costs.Fixed.Should().Be(1_000_000);
    }

    [Fact]
    public void BorrowedMoneyDueByTheEndOfTheMonthOrOverdueIsDebt_OtherLoansAreNot()
    {
        var costs = Costs(
            [],
            Loan(100_000, new DateOnly(2026, 11, 30)),
            Loan(200_000, new DateOnly(2026, 9, 1)),
            Loan(400_000, new DateOnly(2026, 12, 1)),
            Loan(800_000, null),
            Loan(1_600_000, new DateOnly(2026, 11, 22), LoanDirection.Lend));

        (costs.Debt, costs.PossibleDuplicateDebt).Should().Be((300_000L, false));
    }

    [Fact]
    public void TheSameRepaymentInTheLoanBookAndAsAnInstallmentIsTakenOutOnce()
    {
        var costs = Costs([Item(2_000_000, total: 12)], Loan(2_000_000, new DateOnly(2026, 11, 26)));

        (costs.Debt, costs.PossibleDuplicateDebt).Should().Be((2_000_000L, true));
    }

    [Fact]
    public void AWeeklyInstallmentAbsorbsEveryMatchingLoanThisMonth_NotJustTheFirst()
    {
        // Greptile #51: khoản tuần đã quy đủ 4–5 lần trả vào B (2 triệu × 52 / 12), nên hai khoản vay khớp hai lần trả trong tháng không được cộng thêm.
        var weekly = Item(2_000_000, RecurringCadence.Weekly, total: 12, next: new DateOnly(2026, 11, 22));

        var costs = Costs([weekly], Loan(2_000_000, new DateOnly(2026, 11, 22)), Loan(2_000_000, new DateOnly(2026, 11, 29)));

        (costs.Debt, costs.PossibleDuplicateDebt).Should().Be((2_000_000L * 52 / 12, true));
    }

    [Fact]
    public void AMonthlyInstallmentAbsorbsOnlyOneLoan()
    {
        // Khoản tháng chỉ có một lần trả trong tháng: khoản vay thứ hai cùng số tiền là một lần trả khác.
        var costs = Costs([Item(2_000_000, total: 12)], Loan(2_000_000, new DateOnly(2026, 11, 26)), Loan(2_000_000, new DateOnly(2026, 11, 27)));

        costs.Debt.Should().Be(4_000_000);
    }

    // ---- "Phải trả" của trần tiền thật (BR-SAFE-14): ghép khoản vay với từng LẦN chi của khoản trả góp, không với cả khoản. ----

    private static readonly RecurringItem WeeklyInstallment = Item(2_000_000, RecurringCadence.Weekly, total: 12, next: new DateOnly(2026, 11, 22));

    private static readonly CashflowEvent[] TwoWeeklyPayments =
    [
        new(new DateOnly(2026, 11, 22), -2_000_000, "Trả góp", CashflowEventKinds.RecurringOutflow, WeeklyInstallment.Id),
        new(new DateOnly(2026, 11, 29), -2_000_000, "Trả góp", CashflowEventKinds.RecurringOutflow, WeeklyInstallment.Id),
    ];

    private static SpendableLoanDto DueLoan(DateOnly due, long amount = 2_000_000) => new(Guid.NewGuid(), due, "Trả nợ", amount);

    private static long Payable(params SpendableLoanDto[] loans)
        => SafeSpendComponents.PayableBeforeIncome(TwoWeeklyPayments, [WeeklyInstallment], loans, GraceDays);

    [Fact]
    public void TwoWeeklyPaymentsAndTwoMatchingLoans_ArePayableOnce()
        => Payable(DueLoan(new DateOnly(2026, 11, 22)), DueLoan(new DateOnly(2026, 11, 29))).Should().Be(4_000_000, "không phải 6 triệu");

    [Fact]
    public void OneMatchingLoan_LeavesTheOtherPaymentAsIs()
        => Payable(DueLoan(new DateOnly(2026, 11, 22))).Should().Be(4_000_000);

    [Fact]
    public void AThirdLoanWithNoPaymentLeftToMatch_IsAdded()
        => Payable(DueLoan(new DateOnly(2026, 11, 22)), DueLoan(new DateOnly(2026, 11, 29)), DueLoan(new DateOnly(2026, 11, 29)))
            .Should().Be(6_000_000);

    [Fact]
    public void ALoanDueOutsideEveryPaymentsWindow_IsAdded()
        => Payable(DueLoan(new DateOnly(2026, 12, 15))).Should().Be(6_000_000);

    [Fact]
    public void GreptileOne_TwoLoansOnTheSameDayNextToOneWeeklyDueDate_OnlyOneIsTheInstallment()
    {
        // Trả góp tuần 2 triệu đến hạn 22/11, grace 5, hai khoản vay 2 triệu cùng hạn 23/11: chỉ lần 22/11 khớp, khoản vay kia phải vào B.
        var weekly = Item(2_000_000, RecurringCadence.Weekly, total: 12, next: new DateOnly(2026, 11, 22));

        var costs = Costs([weekly], Loan(2_000_000, new DateOnly(2026, 11, 23)), Loan(2_000_000, new DateOnly(2026, 11, 23)));

        (costs.Debt, costs.PossibleDuplicateDebt).Should().Be((2_000_000L * 52 / 12 + 2_000_000, true));
    }

    [Fact]
    public void GreptileTwo_AnOverdueInstallmentMovedToTomorrow_StillMatchesItsLoanByTheOriginalDueDate()
    {
        // Hôm nay 20/11, trả góp tháng chưa trả và khoản vay cùng hạn 1/11. Engine dời lần chi sang 21/11 (Phase 92, S1) nhưng giữ ngày gốc để ghép.
        var overdue = Item(2_000_000, total: 12, next: new DateOnly(2026, 11, 1));
        var events = CashflowEngine.RecurringEvents([overdue.ToView()], [], Today, new DateOnly(2026, 11, 30), Rules);
        var loan = new SpendableLoanDto(Guid.NewGuid(), new DateOnly(2026, 11, 1), "Trả nợ", 2_000_000);

        events.Should().ContainSingle().Which.Should().Match<CashflowEvent>(e => e.Date == new DateOnly(2026, 11, 21) && e.DueDate == new DateOnly(2026, 11, 1));
        SafeSpendComponents.PayableBeforeIncome(events, [overdue], [loan], GraceDays).Should().Be(2_000_000, "không cộng hai lần");
        Costs([overdue], Loan(2_000_000, new DateOnly(2026, 11, 1))).Debt.Should().Be(2_000_000);
    }

    [Fact]
    public void BothFunctionsMatchTheSameLoansOnTheSameData()
    {
        // Cùng khoản tuần (22/11, 29/11 trước kỳ thu nhập) và cùng ba khoản vay: hai hàm phải ghép đúng như nhau (khoản 23/11 không ghép được).
        var weekly = Item(2_000_000, RecurringCadence.Weekly, total: 12, next: new DateOnly(2026, 11, 22));
        var events = CashflowEngine.RecurringEvents([weekly.ToView()], [], Today, new DateOnly(2026, 11, 30), Rules);
        var dates = new[] { new DateOnly(2026, 11, 22), new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29) };

        var monthlyUnmatched = Costs([weekly], dates.Select(d => Loan(2_000_000, d)).ToArray()).Debt - 2_000_000L * 52 / 12;
        var payableUnmatched = SafeSpendComponents.PayableBeforeIncome(events, [weekly], dates.Select(d => new SpendableLoanDto(Guid.NewGuid(), d, "Trả nợ", 2_000_000)).ToList(), GraceDays)
            + events.Sum(e => e.AmountCents);

        (monthlyUnmatched, payableUnmatched).Should().Be((2_000_000L, 2_000_000L));
    }

    [Fact]
    public void ADifferentAmountIsNotTreatedAsTheSameRepayment()
    {
        var costs = Costs([Item(2_000_000, total: 12)], Loan(2_000_001, new DateOnly(2026, 11, 26)));

        (costs.Debt, costs.PossibleDuplicateDebt).Should().Be((4_000_001L, false));
    }

    [Theory]
    [InlineData(2_000_000, 17_000_000, 20, 0, 0, 3_400_000)]
    [InlineData(5_000_000, 17_000_000, 20, 6_000_000, 0, 6_000_000)]
    [InlineData(0, 17_000_000, 0, 0, 1_500_000, 1_500_000)]
    [InlineData(2_000_000, 17_000_000, 0, 0, 9_000_000, 2_000_000)]
    public void SavingIsTheLargestOfGoalsMethodShareAndDeposits(
        long goals, long income, long percent, long deposited, long declared, long expected)
        => SafeSpendComponents.Saving(goals, income, percent, deposited, declared).Should().Be(expected);

    [Theory]
    [InlineData(17_000_000L, 0, 12_000_000L, true, 12_000_000)]
    [InlineData(17_000_000L, 0, 12_000_000L, false, 17_000_000)]
    [InlineData(null, 9_000_000, null, false, 9_000_000)]
    [InlineData(null, 0, 12_000_000L, false, 12_000_000)]
    [InlineData(null, 0, null, false, 0)]
    public void IncomeIsWhatTheUserReallyReceives(long? declared, long recurring, long? conservative, bool variable, long expected)
        => SafeSpendComponents.Income(declared, recurring, conservative, variable).Should().Be(expected);

    // Phase 108: /me/spendable cho app biết số thu nhập lấy từ đâu, để hiện ghi chú "ước tính".
    [Theory]
    [InlineData(17_000_000L, 0, 12_000_000L, true, "estimated")]
    [InlineData(17_000_000L, 0, 20_000_000L, true, "declared")]
    [InlineData(17_000_000L, 0, 12_000_000L, false, "declared")]
    [InlineData(null, 9_000_000, 12_000_000L, false, "recurring")]
    [InlineData(null, 0, 12_000_000L, false, "estimated")]
    [InlineData(null, 0, null, false, null)]
    public void IncomeSaysWhereItCameFrom(long? declared, long recurring, long? conservative, bool variable, string? expected)
        => SafeSpendComponents.IncomeWithSource(declared, recurring, conservative, variable).Source.Should().Be(expected);

    private static ForecastTransaction Tx(
        long amount, DateOnly date, string? counterparty = null, TransactionType type = TransactionType.Debit, bool excluded = false)
        => new(Guid.NewGuid(), Guid.NewGuid(), null, amount, type,
            new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7)), date, counterparty, counterparty, excluded);

    private static readonly RecurringItemView Rent = new(
        Guid.NewGuid(), RecurringDirection.Outflow, "Tiền nhà", "chu nha", null, 5_000_000, RecurringCadence.Monthly,
        new DateOnly(2026, 12, 5), 5);

    [Theory]
    [InlineData(5, 5_000_000)]
    [InlineData(2, 6_500_000)]   // trả sớm và đổi giá quá dung sai
    public void APaidRecurringBillIsNotLivingSpend_ItIsAlreadyTakenOutAsAFixedCost(int day, long paid)
        => SafeSpendComponents.LivingSpent(
                [Tx(paid, new DateOnly(2026, 11, day), "chu nha"), Tx(100_000, new DateOnly(2026, 11, 6))], [Rent], Rules)
            .Should().Be(100_000);

    [Fact]
    public void MoneyReallySpentCounts_EvenWhenHiddenFromTheForecast_AndIncomeNeverLowersIt()
        => SafeSpendComponents.LivingSpent(
                [
                    Tx(300_000, new DateOnly(2026, 11, 7), excluded: true),
                    Tx(9_000_000, new DateOnly(2026, 11, 8), type: TransactionType.Credit),
                ], [Rent], Rules)
            .Should().Be(300_000);
}
