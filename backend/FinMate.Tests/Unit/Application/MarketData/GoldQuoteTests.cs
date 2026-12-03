using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.MarketData;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.MarketData;

/// <summary>Trợ lý chỉ được quy đổi số chỉ ra tiền khi giá còn mới: giá quá hạn hoặc chưa có thì coi như không biết giá.</summary>
public class GoldQuoteTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private static GoldPrice Price(double confirmedHoursAgo, FuelPriceOrigin origin = FuelPriceOrigin.Sources, string key = "sjc_bar") => new()
    {
        Id = Guid.NewGuid(),
        GoldKey = key,
        BuyCents = 130_800_000,
        SellCents = 135_300_000,
        FirstSeenAt = Now.AddDays(-10),
        ConfirmedAt = Now.AddHours(-confirmedHoursAgo),
        Origin = origin,
        SourceDomains = origin == FuelPriceOrigin.Sources ? ["24h.com.vn", "cafef.vn"] : null,
    };

    private static Task<GoldQuote?> QuoteAsync(GoldSettings? gold = null, string key = "sjc_bar", params GoldPrice[] stored)
    {
        var document = new SystemConfigDocument();
        document = document with { MarketData = document.MarketData with { Gold = gold ?? new GoldSettings() } };
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, document, null));
        var repository = new Mock<IMarketDataRepository>();
        repository.Setup(r => r.ListLatestGoldPricesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([.. stored]);
        return new GoldQuoteService(config.Object, repository.Object).GetAsync(key, Now);
    }

    [Fact]
    public async Task ARecentlyConfirmedPriceIsQuotedEvenWhenItHasNotChangedForDays()
    {
        var quote = await QuoteAsync(stored: Price(35));

        quote.Should().NotBeNull();
        quote!.SellCentsPerTael.Should().Be(135_300_000);
        quote.Label.Should().Be("vàng miếng SJC");
        quote.ConfirmedAt.Should().Be(Now.AddHours(-35));
        quote.SourceDomains.Should().Equal("24h.com.vn", "cafef.vn");
        quote.Manual.Should().BeFalse();
    }

    [Theory]
    [InlineData(36, true)]
    [InlineData(36.1, false)]
    public async Task ThirtySixHoursIsTheDefaultLimit(double hoursAgo, bool usable)
        => ((await QuoteAsync(stored: Price(hoursAgo))) is not null).Should().Be(usable);

    [Fact]
    public async Task TheLimitComesFromTheAdminConfiguration()
        => (await QuoteAsync(new GoldSettings { MaxQuoteAgeHours = 12 }, stored: Price(13))).Should().BeNull();

    [Fact]
    public async Task AManualPriceHasNoSourceDomains()
    {
        var quote = await QuoteAsync(stored: Price(1, FuelPriceOrigin.Manual));

        quote!.Manual.Should().BeTrue();
        quote.SourceDomains.Should().BeEmpty();
    }

    [Fact]
    public async Task NoStoredPriceMeansNoQuote() => (await QuoteAsync()).Should().BeNull();

    [Fact]
    public async Task APriceOfAnotherGoldTypeIsNotUsed() => (await QuoteAsync(stored: Price(1, key: "ring"))).Should().BeNull();

    [Fact]
    public async Task AGoldTypeRemovedFromTheConfigurationIsNotQuoted()
        => (await QuoteAsync(key: "ring", stored: Price(1, key: "ring"))).Should().BeNull();

    [Fact]
    public async Task SwitchingGoldOffStopsQuoting() => (await QuoteAsync(new GoldSettings { Enabled = false }, stored: Price(1))).Should().BeNull();

    [Theory]
    [InlineData(135_300_000, 20, 27_060_000)] // 2 chỉ
    [InlineData(135_300_000, 5, 6_765_000)]   // nửa chỉ
    [InlineData(135_300_000, 100, 135_300_000)] // 1 lượng
    [InlineData(135_300_001, 1, 1_353_001)]   // lẻ thì làm tròn LÊN: không được báo thiếu tiền cần trả
    public void TheCostIsPerHundredthOfATaelRoundedUp(long sellPerTael, long goldPhan, long expected)
        => GoldQuoteMath.Cost(sellPerTael, goldPhan).Should().Be(expected);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(168, true)]
    [InlineData(169, false)]
    public void TheAdminCanOnlySetASensibleLimit(int hours, bool valid)
    {
        var document = new SystemConfigDocument();
        document = document with { MarketData = document.MarketData with { Gold = document.MarketData.Gold with { MaxQuoteAgeHours = hours } } };

        var errors = new SystemConfigDocumentValidator().Validate(document).Errors;

        errors.Any(e => e.PropertyName.EndsWith(nameof(GoldSettings.MaxQuoteAgeHours), StringComparison.Ordinal)).Should().Be(!valid);
    }

    [Fact]
    public async Task AKindSwitchedOffIsNotQuoted()
    {
        var gold = new GoldSettings { Rows = [new GoldRow { Key = "sjc_bar", Label = "vàng miếng SJC", Names = ["SJC"], Enabled = false }] };

        (await QuoteAsync(gold, stored: Price(1))).Should().BeNull();
    }
}
