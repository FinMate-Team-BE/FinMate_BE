using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Forecasting;

/// <summary>
/// Greptile PR #51: job chụp đọc cấu hình một lần trước vòng lặp, còn mỗi lần dự báo đọc lại cấu hình. Admin đổi <c>forecast.method</c> giữa lượt chạy thì
/// người sau được tính bằng phương pháp mới; ảnh chụp phải mang nhãn của phương pháp ĐÃ TÍNH, không phải cấu hình đọc lúc đầu.
/// </summary>
public class ForecastAccuracyCaptureTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();
    private readonly List<ForecastSnapshot> _saved = [];

    private static CashflowForecastDto Forecast(string method)
    {
        var days = Enumerable.Range(0, 31)
            .Select(i => new CashflowDayDto(Today.AddDays(i), 1_000_000, 900_000, 1_100_000, 10_000, []))
            .ToList();
        return new CashflowForecastDto(Today, Today.AddDays(30), 1_000_000, 1_000_000, 900_000, 1_100_000, Today, 1_000_000, "normal", "history", days, [])
        {
            Method = method,
        };
    }

    [Fact]
    public async Task AMethodSwitchedDuringTheRun_LabelsEachSnapshotWithTheMethodActuallyUsed()
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(3, new SystemConfigDocument(), null));   // v3 lúc job bắt đầu
        var reports = new Mock<IReportRepository>();
        reports.Setup(r => r.GetUserIdsWithRecentActivityAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync([_first, _second]);
        var forecast = new Mock<IForecastService>();
        forecast.Setup(f => f.GetCashflowAsync(_first, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Forecast(ForecastMethods.MeanDowIncomeSumBand));
        forecast.Setup(f => f.GetCashflowAsync(_second, null, It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Forecast(ForecastMethods.MeanDowIncomeSumBandSurveyLinked));   // admin vừa chuyển sang v6
        var repository = new Mock<IForecastAccuracyRepository>();
        repository.Setup(r => r.AddSnapshotsAsync(It.IsAny<IReadOnlyList<ForecastSnapshot>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<ForecastSnapshot> rows, CancellationToken _) => _saved.AddRange(rows))
            .Returns(Task.CompletedTask);
        var service = new ForecastAccuracyService(
            reports.Object, forecast.Object, config.Object, repository.Object, Mock.Of<IForecastDataRepository>(),
            Mock.Of<IFinancialAccountRepository>(), Mock.Of<IOpsAccessService>(), NullLogger<ForecastAccuracyService>.Instance);

        await service.CaptureAsync(Today);

        _saved.Where(s => s.UserId == _first).Should().NotBeEmpty().And.OnlyContain(s => s.Method == ForecastMethods.MeanDowIncomeSumBand);
        _saved.Where(s => s.UserId == _second).Should().NotBeEmpty().And.OnlyContain(s => s.Method == ForecastMethods.MeanDowIncomeSumBandSurveyLinked);
    }
}
