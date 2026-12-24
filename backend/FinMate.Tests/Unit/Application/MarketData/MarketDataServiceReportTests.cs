using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.MarketData;
using FinMate.Application.Monitoring;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class MarketDataServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid AdminId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static IEnumerable<object[]> SourceCases => UnitReportCaseData.Ids("Function280", typeof(MarketDataServiceReportTests).FullName!);

    public static IEnumerable<object[]> FuelCases => UnitReportCaseData.Ids("Function281", typeof(MarketDataServiceReportTests).FullName!);

    public static IEnumerable<object[]> GoldCases => UnitReportCaseData.Ids("Function282", typeof(MarketDataServiceReportTests).FullName!);

    private readonly Mock<IMarketDataRepository> _repository = new();
    private readonly Mock<IWebPageFetcher> _fetcher = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IMarketAlertTrigger> _trigger = new();

    private MarketDataService Service()
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        return new MarketDataService(_repository.Object, _fetcher.Object, config.Object, _audit.Object, Mock.Of<IMarketSignalProcessor>(), _trigger.Object, Mock.Of<IProviderFailureTracker>(), NullLogger<MarketDataService>.Instance);
    }

    private static string Note(UnitReportCaseData d) => new('n', (int)d.Input.GetProperty("noteLength").GetInt64());

    private async Task Check(UnitReportCaseData d, Func<Task> act, Action success)
    {
        var outcome = d.ExpectedString("outcome");
        if (outcome == "Success")
        {
            await act();
            success();
            _audit.Verify(a => a.LogAsync(It.IsAny<string>(), AdminId, "127.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
            return;
        }

        var thrown = outcome == "ConflictException"
            ? (Exception)(await act.Should().ThrowAsync<ConflictException>()).Which
            : (await act.Should().ThrowAsync<BusinessRuleException>()).Which;
        ((string)thrown.GetType().GetProperty("ErrorCode")!.GetValue(thrown)!).Should().Be(d.ExpectedString("errorCode"));
        _audit.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(SourceCases))]
    public async Task CreateSourceAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var robots = Enum.Parse<WebFetchOutcome>(d.InputString("robotsOutcome"));
        var page = Enum.Parse<WebFetchOutcome>(d.InputString("pageOutcome"));
        _fetcher.Setup(f => f.FetchAsync(It.Is<Uri>(u => u.AbsolutePath == "/robots.txt"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebFetchResult(robots, d.InputString("robotsBody")));
        _fetcher.Setup(f => f.FetchAsync(It.Is<Uri>(u => u.AbsolutePath != "/robots.txt"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WebFetchResult(page, "<html><body><p>Tin giá cả</p></body></html>", "text/html"));
        _repository.Setup(r => r.TryAddSourceAsync(It.IsAny<MarketSource>(), It.IsAny<CancellationToken>())).ReturnsAsync(!d.InputBool("duplicate"));
        var name = d.InputString("name");
        CreatedMarketSourceDto? created = null;

        await Check(d, async () => created = await Service().CreateSourceAsync(AdminId, "127.0.0.1", d.InputString("url"), name.Trim().Length == 0 ? null : name), () =>
            created!.Source.Name.Should().Be(d.ExpectedString("name")));
    }

    [Theory]
    [MemberData(nameof(FuelCases))]
    public async Task CorrectFuelPriceAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var stored = d.Input.GetProperty("storedRegion1").GetInt64();
        _repository.Setup(r => r.ListLatestFuelPricesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            stored == 0 ? [] : [new FuelPrice { FuelKey = FuelKeys.E10Ron95Level3, Region1PriceCents = stored, Region2PriceCents = stored + 400 }]);
        var r1 = d.Input.GetProperty("region1PriceCents").GetInt64();
        var input = new CorrectFuelPriceInput(d.InputString("fuelKey"), r1, d.Input.GetProperty("region2PriceCents").GetInt64(), Note(d));

        await Check(d, () => Service().CorrectFuelPriceAsync(AdminId, "127.0.0.1", input), () =>
        {
            _repository.Verify(r => r.AddFuelPrice(It.Is<FuelPrice>(p => p.Region1PriceCents == r1)), Times.Once);
            _trigger.Verify(t => t.Enqueue(), Times.Once);
        });
    }

    [Theory]
    [MemberData(nameof(GoldCases))]
    public async Task CorrectGoldPriceAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var stored = d.Input.GetProperty("storedSell").GetInt64();
        _repository.Setup(r => r.ListLatestGoldPricesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            stored == 0 ? [] : [new GoldPrice { GoldKey = "sjc_bar", BuyCents = stored - 3_000_000, SellCents = stored }]);
        var sell = d.Input.GetProperty("sellCents").GetInt64();
        var input = new CorrectGoldPriceInput(d.InputString("goldKey"), d.Input.GetProperty("buyCents").GetInt64(), sell, Note(d));

        await Check(d, () => Service().CorrectGoldPriceAsync(AdminId, "127.0.0.1", input), () =>
        {
            _repository.Verify(r => r.AddGoldPrice(It.Is<GoldPrice>(p => p.SellCents == sell)), Times.Once);
            _trigger.Verify(t => t.Enqueue(), Times.Once);
        });
    }
}
