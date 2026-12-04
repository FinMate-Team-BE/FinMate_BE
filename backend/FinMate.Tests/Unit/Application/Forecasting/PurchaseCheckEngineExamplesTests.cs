using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Forecasting;

/// <summary>
/// Ba ví dụ của báo cáo review purchase-check (2026-12-04) chạy qua ForecastService và PurchaseCheckService thật, chỉ thay repository.
/// Hôm nay 04/12, mua ngay hôm nay 4.000.000đ; chi 300.000đ mỗi ngày trong 90 ngày qua; lương 15.000.000đ; tiền nhà 6.000.000đ ba ngày
/// sau lương; bảo hiểm 8.000.000đ ngày 20/12; vùng đệm 2.000.000đ. Kỳ xét tối thiểu 30 ngày khiến lương sớm không còn cắt ngắn kỳ.
/// </summary>
public class PurchaseCheckEngineExamplesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private static readonly DateTimeOffset Now = new(Today.ToDateTime(new TimeOnly(9, 0)), VietnamTime.Offset);
    private const long Million = 1_000_000;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _walletId = Guid.NewGuid();

    private sealed record Scenario(
        long Balance, int PaydayInDays, bool Insurance = true, long? MonthFree = null, int MinWindowDays = 30,
        bool SafeSpendBroken = false, bool SafeSpendNoData = false, int PurchaseInDays = 0);

    private async Task<PurchaseCheckDto> CheckAsync(Scenario s)
    {
        var wallet = new FinancialAccount
        {
            Id = _walletId, UserId = _userId, AccountName = "Ví", BalanceCents = s.Balance, IncludeInForecast = true, UpdatedAt = Now,
        };
        var user = new User { Id = _userId, LowBalanceThresholdCents = 2 * Million };
        var payday = Today.AddDays(s.PaydayInDays);
        var rentDay = payday.AddDays(3);
        var items = new List<RecurringItem>
        {
            Item("Lương", RecurringDirection.Inflow, 15 * Million, payday),
            Item("Tiền nhà", RecurringDirection.Outflow, 6 * Million, rentDay),
        };
        if (s.Insurance)
        {
            items.Add(Item("Bảo hiểm", RecurringDirection.Outflow, 8 * Million, new DateOnly(2026, 12, 20)));
        }

        var history = Enumerable.Range(1, 90)
            .Select(i => Today.AddDays(-i))
            .Select(d => new ForecastTransaction(
                Guid.NewGuid(), _walletId, null, 300_000, TransactionType.Debit,
                new DateTimeOffset(d.ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset), d, "Ăn uống", CounterpartyKey.From("Ăn uống"), false))
            .ToList();

        var accounts = new Mock<IFinancialAccountRepository>();
        accounts.Setup(r => r.GetListByUserAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync([wallet]);
        var itemRepo = new Mock<IRecurringItemRepository>();
        itemRepo.Setup(r => r.ListAsync(_userId, RecurringStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(items);
        itemRepo.Setup(r => r.ListAsync(_userId, RecurringStatus.Completed, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var data = new Mock<IForecastDataRepository>();
        data.Setup(r => r.GetTransactionsAsync(_userId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, DateOnly from, DateOnly to, CancellationToken _) => history.Where(t => t.Date >= from && t.Date <= to).ToList());
        var budgets = new Mock<IBudgetRepository>();
        budgets.Setup(r => r.GetListForUserAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var users = new Mock<IUserRepository>();
        users.Setup(r => r.GetByIdAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var goals = new Mock<IGoalPlanningService>();
        goals.Setup(g => g.GetSpendableAsync(_userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SpendableDto(null, null, 0, 0, null, Array.Empty<SpendableGoalDto>()));
        var config = new Mock<ISystemConfigProvider>();
        var document = new SystemConfigDocument();
        document = document with { Forecast = document.Forecast with { PurchaseMinWindowDays = s.MinWindowDays } };
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, document, null));
        var budgetForecast = new Mock<IBudgetForecastService>();
        budgetForecast.Setup(b => b.GetAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        ISafeSpendService? safeSpend = null;
        if (s.MonthFree is { } free)
        {
            var mock = new Mock<ISafeSpendService>();
            var setup = mock.Setup(m => m.GetAsync(_userId, It.IsAny<CancellationToken>()));
            if (s.SafeSpendBroken)
            {
                setup.ThrowsAsync(new InvalidOperationException("safe-spend down"));
            }
            else
            {
                setup.ReturnsAsync(SafeSpendWithMonthRemaining(free) with { TodayCents = s.SafeSpendNoData ? null : 100_000 });
            }

            safeSpend = mock.Object;
        }

        var forecast = new ForecastService(
            accounts.Object, itemRepo.Object, data.Object, budgets.Object, users.Object, goals.Object, config.Object, Mock.Of<ICacheService>(), () => Now);
        var service = new PurchaseCheckService(
            forecast, accounts.Object, itemRepo.Object, budgetForecast.Object, goals.Object, users.Object, Mock.Of<ICategoryRepository>(), config.Object,
            () => Now, coverage: null, safeSpend: safeSpend);

        var date = s.PurchaseInDays == 0 ? (DateOnly?)null : Today.AddDays(s.PurchaseInDays);
        return await service.CheckAsync(new PurchaseCheckCommand(_userId, 4 * Million, date, "Điện thoại", null, null, null));
    }

    private RecurringItem Item(string name, RecurringDirection direction, long amount, DateOnly due) => new()
    {
        Id = Guid.NewGuid(), UserId = _userId, Direction = direction, Name = name, CounterpartyKey = CounterpartyKey.From(name),
        FinancialAccountId = _walletId, AmountCents = amount, Cadence = RecurringCadence.Monthly, NextDueDate = due, AnchorDay = due.Day,
        Status = RecurringStatus.Active, Source = RecurringSource.Manual,
    };

    private static SafeSpendDto SafeSpendWithMonthRemaining(long monthRemaining) => new(
        "plan", 100_000, new Dictionary<string, string>(), [], 15 * Million, 0, 0, 0, 0, monthRemaining, monthRemaining, 0,
        31, 27, 0, 2, "free", true, false, null, false, []);

    [Fact]
    public async Task A_PaydayInTwoDays_NowSeesTheBillsOfTheNextThirtyDays_AndIsAShortfall()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 2));

        result.Period.Should().Be(new PurchasePeriodDto(Today, Today.AddDays(30), PurchasePeriodBases.DefaultHorizon));
        result.Verdict.Should().Be(PurchaseVerdicts.ShortfallRisk, "main chỉ nhìn 05/12 và ra fits_plan");
        result.LowestBefore!.BalanceCents.Should().Be(1_700_000);
        result.LowestAfter!.BalanceCents.Should().Be(-2_300_000);
        result.MaxAffordableCents.Should().Be(0);
    }

    [Fact]
    public async Task B_PaydayInFifteenDays_NowSeesTheRentAfterPayday_AndIsAShortfall()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 15));

        result.Period.Should().Be(new PurchasePeriodDto(Today, Today.AddDays(30), PurchasePeriodBases.DefaultHorizon));
        result.Verdict.Should().Be(PurchaseVerdicts.ShortfallRisk, "main dừng ở 18/12 và ra consider");
        result.LowestBefore!.BalanceCents.Should().Be(1_700_000);
        result.MaxAffordableCents.Should().Be(0);
    }

    [Fact]
    public async Task C_PaydayInFortyDays_KeepsTheNextIncomePeriod_AndIsUnchanged()
    {
        var result = await CheckAsync(new Scenario(25 * Million, 40));

        result.Period.Should().Be(new PurchasePeriodDto(Today, Today.AddDays(39), PurchasePeriodBases.NextIncome));
        result.Verdict.Should().Be(PurchaseVerdicts.Consider);
        result.LowestBefore!.BalanceCents.Should().Be(5_000_000);
        result.MaxAffordableCents.Should().Be(3_000_000);
    }

    [Fact]
    public async Task A_WithoutTheInsurance_ButAPriceAboveTheMoneyFreeThisMonth_IsConsider()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 2, Insurance: false, MonthFree: 3 * Million));

        result.Verdict.Should().Be(PurchaseVerdicts.Consider);
        result.LowestAfter!.BalanceCents.Should().BeGreaterThanOrEqualTo(2 * Million, "số dư vẫn trên vùng đệm: lý do là tiền tự do của tháng");
        result.Warnings.Should().Contain(w => w.Code == PurchaseWarningCodes.OverMonthFree);
        result.EarliestSafeDate.Should().BeNull();
        result.MonthFreeRemainingCents.Should().Be(3 * Million);
    }

    /// <summary>Kỳ tối thiểu = 0 là cách tính của main trước đợt này: kỳ dừng ngày trước lương. Giữ để báo cáo "trước/sau" là số của engine, không phải số tự tính.</summary>
    [Theory]
    [InlineData(2, 1, PurchaseVerdicts.FitsPlan, 9_400_000, 7_400_000)]
    [InlineData(15, 14, PurchaseVerdicts.Consider, 5_500_000, 3_500_000)]
    public async Task WithoutTheMinimumWindow_ThePeriodEndsTheDayBeforePayday_AsOnMain(int paydayInDays, int periodDays, string verdict, long lowestBefore, long max)
    {
        var result = await CheckAsync(new Scenario(10 * Million, paydayInDays, MinWindowDays: 0));

        result.Period.Should().Be(new PurchasePeriodDto(Today, Today.AddDays(periodDays), PurchasePeriodBases.NextIncome));
        result.Verdict.Should().Be(verdict);
        result.LowestBefore!.BalanceCents.Should().Be(lowestBefore);
        result.MaxAffordableCents.Should().Be(max);
    }

    /// <summary>Review độc lập PR #61 (P2-5): chi an toàn lỗi thì chỉ bỏ phép so tiền tự do của tháng; purchase-check vẫn trả kết quả.</summary>
    [Fact]
    public async Task ABrokenSafeSpend_SkipsOnlyTheMonthFreeComparison()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 2, Insurance: false, MonthFree: 3 * Million, SafeSpendBroken: true));

        result.Verdict.Should().Be(PurchaseVerdicts.FitsPlan, "không có phép so tiền tự do thì kết luận theo số dư như trước");
        result.Warnings.Should().NotContain(w => w.Code == PurchaseWarningCodes.OverMonthFree);
        result.MonthFreeRemainingCents.Should().BeNull();
    }

    /// <summary>Review độc lập PR #61 (P2-6): chi an toàn chưa có số (TodayCents null) thì không so.</summary>
    [Fact]
    public async Task ASafeSpendWithoutANumber_IsNotCompared()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 2, Insurance: false, MonthFree: 3 * Million, SafeSpendNoData: true));

        result.Verdict.Should().Be(PurchaseVerdicts.FitsPlan);
        result.Warnings.Should().NotContain(w => w.Code == PurchaseWarningCodes.OverMonthFree);
        result.MonthFreeRemainingCents.Should().BeNull();
    }

    /// <summary>Review độc lập PR #61 (P2-6): tiền tự do còn lại là của tháng này; mua ở tháng sau thì không so.</summary>
    [Fact]
    public async Task APurchaseNextMonth_IsNotComparedWithThisMonthsFreeMoney()
    {
        var result = await CheckAsync(new Scenario(10 * Million, 2, Insurance: false, MonthFree: 3 * Million, PurchaseInDays: 29));

        result.PurchaseDate.Month.Should().Be(1, "02/01/2027");
        result.Warnings.Should().NotContain(w => w.Code == PurchaseWarningCodes.OverMonthFree);
        result.MonthFreeRemainingCents.Should().Be(3 * Million, "số vẫn được trả để app hiện, chỉ không dùng để kết luận");
    }
}
