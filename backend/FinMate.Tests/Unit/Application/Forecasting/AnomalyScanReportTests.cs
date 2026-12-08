using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class AnomalyScanReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Food = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function221", typeof(AnomalyScanReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ScanAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IAnomalyRepository> anomalies = new();
        Mock<IForecastDataRepository> data = new();
        Mock<IRecurringItemRepository> items = new();
        Mock<IForecastSettingsService> settings = new();
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        items.Setup(i => i.ListAsync(UserId, It.IsAny<RecurringStatus>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        anomalies.Setup(a => a.GetPriorNormalsAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        anomalies.Setup(a => a.GetForTransactionsAsync(UserId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        anomalies.Setup(a => a.TryAddAsync(It.IsAny<TransactionAnomaly>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("tryAddWins"));

        List<ForecastTransaction> history = [.. Enumerable.Range(4, 6).Select(i => Row(i, 100_000, TransactionType.Debit, false))];
        history.Add(Row(
            (int)d.Input.GetProperty("candidateDaysAgo").GetInt64(),
            d.Input.GetProperty("candidateAmount").GetInt64(),
            Enum.Parse<TransactionType>(d.InputString("candidateType")),
            d.InputBool("candidateExcluded")));
        data.Setup(r => r.GetTransactionsAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(history);

        AnomalyService service = new(anomalies.Object, data.Object, items.Object, settings.Object, config.Object);
        IReadOnlyList<DetectedAnomaly> found = await service.ScanAsync(UserId);

        found.Should().HaveCount(d.Expected.GetProperty("returned").GetInt32());
        anomalies.Verify(a => a.TryAddAsync(It.IsAny<TransactionAnomaly>(), It.IsAny<CancellationToken>()), Times.Exactly(d.Expected.GetProperty("addAttempts").GetInt32()));
    }

    private static ForecastTransaction Row(int daysAgo, long amount, TransactionType type, bool excluded)
    {
        DateOnly date = VietnamTime.Today().AddDays(-daysAgo);
        string merchant = $"Quán {daysAgo}";
        return new ForecastTransaction(Guid.NewGuid(), Guid.NewGuid(), Food, amount, type,
            new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), VietnamTime.Offset), date, merchant, CounterpartyKey.From(merchant), excluded);
    }
}
