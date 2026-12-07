using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.SafeSpend;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.SafeSpend;

/// <summary>
/// Phase 108: <c>/me/spendable</c> lấy thẳng phần còn lại của tháng ở chi an toàn (F − S) trừ chi sinh hoạt hôm nay đã lọc khoản định kỳ,
/// không tự tính lại A/B/C/D. Ví dụ (c) của báo cáo bước 1: lương 25 triệu, tiền nhà 6 triệu đã trả 5/12, trả góp 2 triệu hạn 20/12, kỳ vay 3 triệu hạn 25/12.
/// </summary>
public partial class SafeSpendServiceTests
{
    private const string Landlord = "chu nha";
    private const string Lender = "fe credit";

    private long _rawDebitsToday;
    private long _rawDebitsMonth;

    private GoalPlanningService Planning()
    {
        var userMethods = new Mock<IUserMethodRepository>();
        userMethods.Setup(r => r.GetActiveAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var goals = new Mock<ISavingGoalRepository>();
        goals.Setup(r => r.GetListForUserAsync(_userId, SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(() => _goals);
        var snapshots = new Mock<IFinanceSnapshotRepository>();
        // Tổng chi thô (không lọc khoản định kỳ) như GetDebitTotalAsync thật: khoảng một ngày là hôm nay, còn lại là cả tháng.
        snapshots.Setup(r => r.GetDebitTotalAsync(_userId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, DateTimeOffset start, DateTimeOffset end, CancellationToken _) => end - start <= TimeSpan.FromDays(1) ? _rawDebitsToday : _rawDebitsMonth);
        snapshots.Setup(r => r.GetGoalDepositsAsync(_userId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        return new GoalPlanningService(
            Mock.Of<IFinanceMethodRepository>(), userMethods.Object, Mock.Of<ISurveyRepository>(), Mock.Of<IUserRepository>(),
            Mock.Of<IBudgetRepository>(), goals.Object, snapshots.Object, Service());
    }

    private ForecastTransaction Paid(long amount, DateOnly date, string counterparty)
        => Spend(amount, date) with { CounterpartyKey = counterparty };

    private void ExampleC(DateOnly today)
    {
        _today = today;
        _user.MonthlyIncomeCents = 25_000_000;
        var rent = Outflow(6_000_000, next: new DateOnly(2027, 1, 5));
        rent.CounterpartyKey = Landlord;
        var installment = Outflow(2_000_000, next: new DateOnly(2026, 12, 20));
        installment.CounterpartyKey = Lender;
        installment.TotalOccurrences = 12;
        _items.AddRange([rent, installment]);
        _loans.Add(new Loan
        {
            Id = Guid.NewGuid(), Direction = LoanDirection.Borrow, PrincipalCents = 3_000_000, DueDate = new DateOnly(2026, 12, 25), Status = LoanStatus.Open,
        });
        _rows.Add(Paid(6_000_000, new DateOnly(2026, 12, 5), Landlord));
        _rows.Add(Spend(4_000_000, new DateOnly(2026, 12, 10)));
    }

    // Lỗi bước 1: "chi hôm nay" không lọc khoản định kỳ nên ngày trả góp bị trừ hai lần (9,7 → 7,7 → 9,7 triệu).
    [Fact]
    public async Task OnTheDayAnInstallmentIsPaid_SpendableDoesNotTakeItOutTwice()
    {
        ExampleC(new DateOnly(2026, 12, 20));
        _rows.Add(Paid(2_000_000, _today, Lender));
        _rows.Add(Spend(300_000, _today));
        (_rawDebitsToday, _rawDebitsMonth) = (2_300_000, 12_300_000);

        var spendable = await Planning().GetSpendableAsync(_userId);

        // F = 25 − (2 + 3) − 6 = 14 triệu; S tới hôm qua = 4 triệu (tiền nhà đã lọc); hôm nay 300.000 (trả góp đã lọc).
        spendable.SpendableCents.Should().Be(9_700_000);
        spendable.LivingSpentCents.Should().Be(4_300_000);
        spendable.DeductionsCents.Should().Be(11_000_000);
    }

    [Fact]
    public async Task TheDayAfterTheInstallment_SpendableStaysWhereItWas()
    {
        ExampleC(new DateOnly(2026, 12, 21));
        _rows.Add(Paid(2_000_000, new DateOnly(2026, 12, 20), Lender));
        _rows.Add(Spend(300_000, new DateOnly(2026, 12, 20)));
        (_rawDebitsToday, _rawDebitsMonth) = (0, 12_300_000);

        (await Planning().GetSpendableAsync(_userId)).SpendableCents.Should().Be(9_700_000);
    }


    [Fact]
    public async Task SpendablePlusTodaysLivingSpend_IsTheSafeSpendMonthRemaining_AndBothTakeOutTheMethodsSavingRate()
    {
        ExampleC(new DateOnly(2026, 12, 20));
        _rows.Add(Paid(2_000_000, _today, Lender));
        _rows.Add(Spend(300_000, _today));
        (_rawDebitsToday, _rawDebitsMonth) = (2_300_000, 12_300_000);
        _methods.Add(new UserMethodDto(
            Guid.NewGuid(), new MethodDto("rule_80_20", "80/20", "", "primary", "available_to_spend", "", [], []), "Primary", "survey",
            new Dictionary<string, long>(), new Dictionary<string, long> { ["saving_pct"] = 20 }, DateTimeOffset.UtcNow));

        var spendable = await Planning().GetSpendableAsync(_userId);
        var safe = spendable.SafeSpend!;

        safe.SavingCents.Should().Be(5_000_000, "20% của 25 triệu");
        (spendable.SpendableCents + safe.LivingSpentTodayCents).Should().Be(safe.MonthRemainingCents);
        spendable.SpendableCents.Should().Be(4_700_000, "14 − 5 (để dành) − 4 − 0,3 triệu");
    }

    // Review PR #62 P2-7: màn B5 hiện các thành phần của số khả dụng; chúng phải cộng đúng ra số đó, không còn "chi thô" (gồm tiền nhà) cạnh số đã lọc.
    [Fact]
    public async Task TheSpendableComponentsAddUpToTheSpendable()
    {
        ExampleC(new DateOnly(2026, 12, 20));
        _rows.Add(Paid(2_000_000, _today, Lender));
        _rows.Add(Spend(300_000, _today));
        (_rawDebitsToday, _rawDebitsMonth) = (2_300_000, 12_300_000);
        _methods.Add(new UserMethodDto(
            Guid.NewGuid(), new MethodDto("rule_80_20", "80/20", "", "primary", "available_to_spend", "", [], []), "Primary", "survey",
            new Dictionary<string, long>(), new Dictionary<string, long> { ["saving_pct"] = 20 }, DateTimeOffset.UtcNow));

        var s = await Planning().GetSpendableAsync(_userId);

        (s.IncomeCents, s.PayablesCents, s.SavingsCents, s.BudgetLimitCents, s.LivingSpentCents).Should().Be(((long?)25_000_000, 11_000_000L, 5_000_000L, 0L, 4_300_000L));
        (s.IncomeCents - s.PayablesCents - s.SavingsCents - s.BudgetLimitCents - s.LivingSpentCents).Should().Be(s.SpendableCents).And.Be(4_700_000);
    }

    [Fact]
    public async Task ATotalBudgetBelowTheFreeMoney_ShowsAsItsOwnComponent_SoTheSumStillHolds()
    {
        ExampleC(new DateOnly(2026, 12, 20));
        _rows.Add(Spend(300_000, _today));
        // Ngân sách tổng 20 triệu gồm cả nợ và cố định (11 triệu): còn 9 triệu, nhỏ hơn F = 14 triệu, nên 5 triệu bị ngân sách giữ lại.
        _budgets.Add(new Budget { Id = Guid.NewGuid(), UserId = _userId, PeriodType = BudgetPeriodType.Monthly, LimitCents = 20_000_000 });

        var s = await Planning().GetSpendableAsync(_userId);

        s.BudgetLimitCents.Should().Be(5_000_000);
        (s.IncomeCents - s.PayablesCents - s.SavingsCents - s.BudgetLimitCents - s.LivingSpentCents).Should().Be(s.SpendableCents).And.Be(4_700_000);
    }

    [Fact]
    public async Task SpendableCarriesWhereTheIncomeCameFrom()
    {
        ExampleC(new DateOnly(2026, 12, 20));

        var spendable = await Planning().GetSpendableAsync(_userId);

        (spendable.IncomeCents, spendable.IncomeSource).Should().Be(((long?)25_000_000, IncomeSources.Declared));
    }

    [Fact]
    public async Task WithoutAnyIncome_SpendableIsUnknownNotZero()
    {
        _user.MonthlyIncomeCents = null;

        var spendable = await Planning().GetSpendableAsync(_userId);

        (spendable.IncomeCents, spendable.SpendableCents, spendable.IncomeSource).Should().Be(((long?)null, (long?)null, (string?)null));
    }
}
