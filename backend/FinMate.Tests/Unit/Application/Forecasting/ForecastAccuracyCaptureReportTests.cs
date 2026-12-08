using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastAccuracyCaptureReportTests(ITestOutputHelper output)
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly Guid FirstUser = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SecondUser = Guid.Parse("12222222-2222-2222-2222-222222222222");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function225", typeof(ForecastAccuracyCaptureReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CaptureAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        int userCount = (int)d.Input.GetProperty("activeUserCount").GetInt64();
        List<Guid> users = [.. new[] { FirstUser, SecondUser }.Take(userCount)];
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(3, new SystemConfigDocument(), null));
        Mock<IReportRepository> reports = new();
        reports.Setup(r => r.GetUserIdsWithRecentActivityAsync(It.IsAny<DateOnly>(), Today, It.IsAny<CancellationToken>())).ReturnsAsync(users);
        Mock<IForecastAccuracyRepository> repository = new();
        repository.Setup(r => r.HasSnapshotsAsync(FirstUser, Today, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("firstHasSnapshot"));
        List<ForecastSnapshot> saved = [];
        repository.Setup(r => r.AddSnapshotsAsync(It.IsAny<IReadOnlyList<ForecastSnapshot>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<ForecastSnapshot> rows, CancellationToken _) => saved.AddRange(rows))
            .Returns(Task.CompletedTask);
        Mock<IForecastService> forecast = new();
        long balance = d.Input.GetProperty("startBalanceCents").GetInt64();
        if (d.InputBool("firstForecastFails"))
        {
            forecast.Setup(f => f.GetCashflowAsync(FirstUser, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("forecast failed"));
        }
        else
        {
            forecast.Setup(f => f.GetCashflowAsync(FirstUser, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Forecast(balance));
        }

        forecast.Setup(f => f.GetCashflowAsync(SecondUser, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Forecast(1_000_000));
        ForecastAccuracyService service = new(
            reports.Object, forecast.Object, config.Object, repository.Object, Mock.Of<IForecastDataRepository>(),
            Mock.Of<IFinancialAccountRepository>(), Mock.Of<IOpsAccessService>(), NullLogger<ForecastAccuracyService>.Instance);

        int created = await service.CaptureAsync(Today);

        created.Should().Be(saved.Count);
        saved.Where(s => s.UserId == FirstUser).Any().Should().Be(d.Expected.GetProperty("firstSaved").GetBoolean());
        saved.Where(s => s.UserId == SecondUser).Any().Should().Be(d.Expected.GetProperty("secondSaved").GetBoolean());
        repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(d.Expected.GetProperty("saves").GetInt32()));
        if (d.InputBool("firstHasSnapshot"))
        {
            forecast.Verify(f => f.GetCashflowAsync(FirstUser, It.IsAny<Guid?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    private static CashflowForecastDto Forecast(long balance)
    {
        List<CashflowDayDto> days = [.. Enumerable.Range(0, 31).Select(i => new CashflowDayDto(Today.AddDays(i), balance, balance, balance, 0, []))];
        return new CashflowForecastDto(Today, Today.AddDays(30), balance, balance, balance, balance, Today, balance, "normal", "history", days, [])
        {
            Method = ForecastMethods.MeanDowIncomeSumBand,
        };
    }
}
