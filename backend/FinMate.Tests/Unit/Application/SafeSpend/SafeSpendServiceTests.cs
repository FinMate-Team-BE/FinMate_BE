using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.Forecasting;
using FinMate.Application.ListenerHealth;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.SafeSpend;

public partial class SafeSpendServiceTests
{
    private static readonly DateOnly Today = new(2026, 11, 29);

    private readonly Guid _userId = Guid.NewGuid();
    private readonly User _user;
    private readonly List<FinancialAccount> _wallets = [];
    private readonly List<RecurringItem> _items = [];
    private readonly List<Loan> _loans = [];
    private readonly List<SavingGoal> _goals = [];
    private readonly List<Budget> _budgets = [];
    private readonly List<ForecastTransaction> _rows = [];
    private readonly List<UserSurveyAnswer> _answers = [];
    private readonly List<UserMethodDto> _methods = [];
    private UserCostDeclaration? _declaration;
    private string _coverage = "unknown";
    private SystemConfigDocument _document = new();
    private DateOnly _today = Today;

    public SafeSpendServiceTests()
    {
        _user = new User { Id = _userId, MonthlyIncomeCents = 17_000_000 };
        _wallets.Add(new FinancialAccount { Id = Guid.NewGuid(), UserId = _userId, AccountName = "Ví", BalanceCents = 28_300_000, IncludeInForecast = true });
        ConfirmAll();
    }

    private void ConfirmAll()
        => _declaration = new UserCostDeclaration
        {
            UserId = _userId, DebtConfirmed = true, FixedConfirmed = true, IrregularConfirmed = true, SavingConfirmed = true,
        };

    private SafeSpendService Service()
    {
        var users = new Mock<IUserRepository>();
        users.Setup(r => r.GetByIdAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(_user);
        var items = new Mock<IRecurringItemRepository>();
        items.Setup(r => r.ListAsync(_userId, It.IsAny<RecurringStatus?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, RecurringStatus? s, CancellationToken _) => _items.Where(i => i.Status == s).ToList());
        var loans = new Mock<ILoanRepository>();
        loans.Setup(r => r.ListOpenAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _loans);
        var goals = new Mock<ISavingGoalRepository>();
        goals.Setup(r => r.GetListForUserAsync(_userId, SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(() => _goals);
        var accounts = new Mock<IFinancialAccountRepository>();
        accounts.Setup(r => r.GetListByUserAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _wallets);
        var data = new Mock<IForecastDataRepository>();
        data.Setup(r => r.GetTransactionsAsync(_userId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, DateOnly from, DateOnly to, CancellationToken _) => _rows.Where(t => t.Date >= from && t.Date <= to).ToList());
        data.Setup(r => r.GetBoundaryTransfersAsync(_userId, It.IsAny<IReadOnlySet<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var methods = new Mock<IUserMethodService>();
        methods.Setup(m => m.GetMineAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _methods);
        var surveys = new Mock<ISurveyRepository>();
        surveys.Setup(r => r.GetAnswersAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _answers);
        surveys.Setup(r => r.GetQuestionsAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        surveys.Setup(r => r.GetOptionsAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var coverage = new Mock<IDataCoverageService>();
        coverage.Setup(c => c.GetForecastSummaryAsync(_userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new DataCoverageSummaryDto(null, _coverage, 30, null));
        var budgets = new Mock<IBudgetRepository>();
        budgets.Setup(r => r.GetListForUserAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _budgets);
        var declarations = new Mock<ICostDeclarationRepository>();
        declarations.Setup(r => r.GetAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _declaration);
        var snapshots = new Mock<IFinanceSnapshotRepository>();
        snapshots.Setup(r => r.GetGoalDepositsAsync(_userId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new SystemConfigSnapshot(0, _document, null));

        var now = new DateTimeOffset(_today.ToDateTime(new TimeOnly(9, 0)), VietnamTime.Offset);
        return new SafeSpendService(
            users.Object, items.Object, loans.Object, goals.Object, accounts.Object, data.Object, methods.Object, surveys.Object,
            coverage.Object, budgets.Object, declarations.Object, snapshots.Object, config.Object, () => now);
    }

    private Task<SafeSpendDto> GetAsync() => Service().GetAsync(_userId);

    private RecurringItem Outflow(long amount, RecurringCadence cadence = RecurringCadence.Monthly, DateOnly? next = null)
        => new()
        {
            Id = Guid.NewGuid(), UserId = _userId, Direction = RecurringDirection.Outflow, Status = RecurringStatus.Active, Name = "Khoản",
            AmountCents = amount, Cadence = cadence, NextDueDate = next ?? new DateOnly(2026, 12, 1),
        };

    private ForecastTransaction Spend(long amount, DateOnly date)
        => new(Guid.NewGuid(), _wallets[0].Id, null, amount, TransactionType.Debit,
            new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset), date, null, null, false);

    private void ThirtyDaysOfSpending(long perDay)
    {
        for (var i = 1; i <= 30; i++)
        {
            _rows.Add(Spend(perDay, _today.AddDays(-i)));
        }
    }

    // lỗi thật 29/11/2026: lương cả tháng dồn vào 2 ngày cuối ra 8.500.000 ₫/ngày
    [Fact]
    public async Task ANewUserLateInTheMonth_GetsOneThirtiethOfTheFreeMoney()
    {
        var result = await GetAsync();

        (result.Status, result.TodayCents).Should().Be((SafeSpendStatuses.Ok, (long?)566_666));
    }

    [Fact]
    public async Task UntilEveryCostGroupIsConfirmed_NoSafeNumberIsGiven()
    {
        _declaration = new UserCostDeclaration { UserId = _userId, FixedConfirmed = true };

        var result = await GetAsync();

        result.Status.Should().Be(SafeSpendStatuses.Incomplete);
        result.TodayCents.Should().BeNull();
        result.MissingGroups.Should().BeEquivalentTo(CostGroups.Debt, CostGroups.Irregular, CostGroups.Saving);
        result.Groups[CostGroups.Fixed].Should().Be(CostGroupStates.None);
    }

    [Fact]
    public async Task ACostAddedAfterSayingThereWasNone_IsTakenOutAtOnce()
    {
        _items.Add(Outflow(5_000_000));

        var result = await GetAsync();

        (result.Groups[CostGroups.Fixed], result.FixedCents, result.FreeCents).Should().Be((CostGroupStates.Declared, 5_000_000L, 12_000_000L));
    }

    [Fact]
    public async Task WithoutAnyIncome_ThereIsNothingToStartFrom()
    {
        _user.MonthlyIncomeCents = null;

        var result = await GetAsync();

        (result.Status, result.TodayCents, result.ExpectedSavingCents).Should().Be((SafeSpendStatuses.NoIncome, (long?)null, (long?)null));
    }

    [Fact]
    public async Task WhenObligationsExceedIncome_ItIsAShortfall()
    {
        _items.Add(Outflow(20_000_000));

        var result = await GetAsync();

        (result.Status, result.TodayCents, result.FreeCents).Should().Be((SafeSpendStatuses.Shortfall, (long?)null, -3_000_000L));
    }

    [Fact]
    public async Task GoalsAreSetAsideWhateverTheMethodIs()
    {
        _goals.Add(new SavingGoal
        {
            Id = Guid.NewGuid(), UserId = _userId, Name = "Quỹ", TargetCents = 4_000_000, SavedCents = 0,
            Deadline = new DateTimeOffset(_today.AddDays(60).ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset),
        });

        var result = await GetAsync();

        // Cùng cách chia tháng với màn mục tiêu: 4 triệu trong 60 ngày là 3 kỳ.
        result.SavingCents.Should().Be(1_333_334);
        result.Groups[CostGroups.Saving].Should().Be(CostGroupStates.Declared);
    }

    [Fact]
    public async Task TheAmountTheUserSaysTheyWantToKeep_IsUsedWhenNothingElseSaysHowMuch()
    {
        _declaration!.SavingAmountCents = 1_500_000;

        (await GetAsync()).SavingCents.Should().Be(1_500_000);
    }

    [Fact]
    public async Task ThirtyRecordedDays_AreEnough_UnlessTheBankNotificationsAreMostlyMissing()
    {
        ThirtyDaysOfSpending(100_000);

        (await GetAsync()).EnoughHistory.Should().BeTrue();

        _coverage = "poor";
        (await GetAsync()).EnoughHistory.Should().BeFalse();
    }

    // BR-SAFE-27: phần dồn lại của cả tháng hiện thành dòng riêng, không phải mức "an toàn hôm nay"
    [Fact]
    public async Task TheMonthsRemainderIsReportedBesideTheDailyAmount()
    {
        _today = new DateOnly(2026, 11, 30);
        ThirtyDaysOfSpending(100_000);

        var result = await GetAsync();

        result.EnoughHistory.Should().BeTrue();
        result.TodayCents.Should().Be(result.PoolCents / 30);
        result.MonthRemainingCents.Should().Be(result.PoolCents - result.LivingSpentCents).And.BeGreaterThan(result.TodayCents!.Value);
    }

    [Fact]
    public async Task OnTheLastDayOfTheMonth_TheCashCapCoversOnlyThatDay_AndSaysWhenItBinds()
    {
        _today = new DateOnly(2026, 11, 30);
        _wallets[0].BalanceCents = 1_000_000;
        _user.ForecastReserveCents = 0;

        var result = await GetAsync();

        (result.DaysToIncome, result.CashCapCents, result.Binding, result.TodayCents)
            .Should().Be((1, 1_000_000L, SafeSpendBinding.Plan, (long?)566_666));

        _wallets[0].BalanceCents = 200_000;
        var capped = await GetAsync();
        (capped.Binding, capped.TodayCents).Should().Be((SafeSpendBinding.Cash, (long?)200_000));
    }

    [Fact]
    public async Task TheSurveyOnlyEstimatesSavings_NeverTheSafeAmount()
    {
        _items.Add(Outflow(5_000_000));
        _document = _document with { Agent = _document.Agent with { SurveySpendEstimate = new Dictionary<string, long> { ["avg_monthly_spend:A"] = 12_000_000 } } };
        _answers.Add(new UserSurveyAnswer { UserId = _userId, QuestionCode = "avg_monthly_spend", OptionCode = "A" });

        var result = await GetAsync();

        // F = 12 triệu; L = 12 triệu khảo sát − 5 triệu cố định = 7 triệu; để dành = 0 + (12 − 7).
        (result.TodayCents, result.ExpectedSavingCents, result.ExpectedSavingIsReference)
            .Should().Be(((long?)400_000, (long?)5_000_000, true));
    }

    // Greptile PR #49: một lần trả 2 triệu ghi CẢ khoản trả góp lẫn khoản vay đến hạn. MonthlyCosts đã trừ một lần (BR-SAFE-04), nhưng "Phải trả"
    // của trần tiền thật (BR-SAFE-14) cộng cả hai: (3 − 4) triệu ÷ 2 ngày = −500.000 thay vì (3 − 2) ÷ 2 = 500.000.
    [Fact]
    public async Task TheSameRepaymentInTheLoanBookAndAsAnInstallment_IsPayableOnceUnderTheCashCap()
    {
        _wallets[0].BalanceCents = 3_000_000;
        _user.ForecastReserveCents = 0;
        var due = new DateOnly(2026, 11, 30);
        var installment = Outflow(2_000_000, next: due);
        installment.TotalOccurrences = 12;
        _items.Add(installment);
        _loans.Add(new Loan { Id = Guid.NewGuid(), Direction = LoanDirection.Borrow, PrincipalCents = 2_000_000, DueDate = due, Status = LoanStatus.Open });

        var result = await GetAsync();

        result.DebtCents.Should().Be(2_000_000, "B đã trừ lần trả này một lần");
        (result.DaysToIncome, result.CashCapCents).Should().Be((2, 500_000L));
    }

    [Fact]
    public async Task ALoanThatIsNotTheInstallment_IsStillPayableUnderTheCashCap()
    {
        _wallets[0].BalanceCents = 3_000_000;
        _user.ForecastReserveCents = 0;
        var due = new DateOnly(2026, 11, 30);
        var installment = Outflow(2_000_000, next: due);
        installment.TotalOccurrences = 12;
        _items.Add(installment);
        _loans.Add(new Loan { Id = Guid.NewGuid(), Direction = LoanDirection.Borrow, PrincipalCents = 500_000, DueDate = due, Status = LoanStatus.Open });

        var result = await GetAsync();

        (result.DaysToIncome, result.CashCapCents).Should().Be((2, 250_000L), "(3 − 2 − 0,5) triệu ÷ 2 ngày: hai khoản khác số tiền là hai lần trả");
    }

    [Fact]
    public async Task ABorrowedAmountWithoutADueDate_IsNotSubtractedButIsPointedOut()
    {
        _loans.Add(new Loan { Id = Guid.NewGuid(), Direction = LoanDirection.Borrow, PrincipalCents = 1_000_000, Status = LoanStatus.Open });

        var result = await GetAsync();

        result.DebtCents.Should().Be(0);
        result.Warnings.Should().Contain(SafeSpendWarnings.UndatedLoans);
    }

    [Fact]
    public async Task TheUsersDeclarationReplacesWhatWasConfirmedBefore()
    {
        UserCostDeclaration? saved = null;
        var declarations = new Mock<ICostDeclarationRepository>();
        declarations.Setup(r => r.SaveAsync(It.IsAny<UserCostDeclaration>(), It.IsAny<CancellationToken>()))
            .Callback((UserCostDeclaration d, CancellationToken _) => saved = d);
        var safeSpend = new Mock<ISafeSpendService>();
        safeSpend.Setup(s => s.GetAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(await GetAsync());
        var service = new CostDeclarationService(declarations.Object, safeSpend.Object);

        await service.SetAsync(_userId, [CostGroups.Debt, CostGroups.Saving], 2_000_000);

        (saved!.DebtConfirmed, saved.FixedConfirmed, saved.IrregularConfirmed, saved.SavingConfirmed, saved.SavingAmountCents)
            .Should().Be((true, false, false, true, (long?)2_000_000));
    }

    [Theory]
    [InlineData("rent", null)]
    [InlineData("debt", -1L)]
    public async Task UnknownGroupsAndNegativeAmountsAreRefused(string group, long? amount)
    {
        var service = new CostDeclarationService(Mock.Of<ICostDeclarationRepository>(), Mock.Of<ISafeSpendService>());

        await FluentActions.Awaiting(() => service.SetAsync(_userId, [group], amount)).Should().ThrowAsync<ValidationException>();
    }
}
