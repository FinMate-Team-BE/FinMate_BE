using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.Notifications;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastAlertCheckUserReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BudgetId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid TransactionId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function227", typeof(ForecastAlertCheckUserReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CheckUserAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IForecastService> forecast = new();
        Mock<IBudgetForecastService> budgetForecast = new();
        Mock<IUserRepository> users = new();
        Mock<IForecastAlertDispatcher> dispatcher = new();
        Mock<ISystemConfigProvider> config = new();
        Mock<IAnomalyService> anomalies = new();
        Mock<IUserNotificationService> inbox = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        users.Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = UserId, LowBalanceThresholdCents = d.InputNullableLong("lowBalanceThresholdCents") });
        long lowest = d.Input.GetProperty("lowestBalanceCents").GetInt64();
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        List<CashflowDayDto> days = [new(today, 2_000_000, 2_000_000, 2_000_000, 0, []), new(today.AddDays(1), lowest, lowest, lowest, 0, [])];
        forecast.Setup(f => f.GetCashflowAsync(UserId, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CashflowForecastDto(today, today.AddDays(1), 2_000_000, lowest, lowest, lowest, today.AddDays(1), lowest, "normal", "history", days, []));
        string budgetStatus = d.InputString("budgetStatus");
        List<BudgetForecastDto> budgets = budgetStatus == "none" ? [] :
            [new BudgetForecastDto(BudgetId, null, null, 1_000_000, 700_000, 1_200_000, 120, budgetStatus, 20_000, (int)d.Input.GetProperty("budgetDaysRemaining").GetInt64(), "pace")];
        budgetForecast.Setup(b => b.GetAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(budgets);
        string severity = d.InputString("anomalySeverity");
        List<DetectedAnomaly> found = severity == "none" ? [] :
            [new DetectedAnomaly(new TransactionAnomaly { Id = Guid.NewGuid(), UserId = UserId, TransactionId = TransactionId, Severity = Enum.Parse<AnomalySeverity>(severity), AmountCents = 700_000, TypicalCents = 100_000, RatioPercent = 700 }, "Quán mới", today)];
        anomalies.Setup(a => a.ScanAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(found);
        ForecastAlertService service = new(forecast.Object, budgetForecast.Object, Mock.Of<IRecurringItemRepository>(), Mock.Of<IForecastDataRepository>(), users.Object,
            dispatcher.Object, Mock.Of<IForecastAlertRepository>(), config.Object, Mock.Of<ICacheService>(), anomalies.Object, null, inbox.Object);

        await service.CheckUserAsync(UserId);

        Verify(dispatcher, ForecastAlertKind.LowBalance, d.Expected.GetProperty("lowBalanceRaised").GetBoolean());
        Verify(dispatcher, ForecastAlertKind.BudgetRisk, d.Expected.GetProperty("budgetRiskRaised").GetBoolean());
        Verify(dispatcher, ForecastAlertKind.Anomaly, d.Expected.GetProperty("anomalyRaised").GetBoolean());
        inbox.Verify(i => i.CreateAsync(UserId, UserNotificationType.AnomalyDetected, It.IsAny<string>(), It.IsAny<string>(), "Transaction", TransactionId, It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("anomalyRaised").GetBoolean() ? Times.Once() : Times.Never());
        if (d.InputNullableLong("lowBalanceThresholdCents") is null)
        {
            forecast.Verify(f => f.GetCashflowAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    private static void Verify(Mock<IForecastAlertDispatcher> dispatcher, ForecastAlertKind kind, bool raised)
        => dispatcher.Verify(x => x.RaiseAsync(It.Is<ForecastAlertRequest>(r => r.Kind == kind && r.UserId == UserId), It.IsAny<CancellationToken>()), raised ? Times.Once() : Times.Never());
}
