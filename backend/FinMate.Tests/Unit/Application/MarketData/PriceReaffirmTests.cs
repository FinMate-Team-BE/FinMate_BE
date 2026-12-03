using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.MarketData;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.MarketData;

/// <summary>Giá không đổi thì không thêm dòng, nhưng phải biết nguồn VỪA xác nhận lại giá đó: không thì không phân biệt được giá còn mới với giá bỏ quên.</summary>
public class PriceReaffirmTests
{
    private const string Key = "sjc_bar";
    private static readonly MarketDataSettings Settings = new();
    private static readonly Dictionary<string, FuelReading> Stored = new() { [Key] = new FuelReading(Key, 130_000_000, 135_000_000) };

    private static SourceFuelTable Table(string domain, long sell = 135_000_000) => new(domain, [new FuelReading(Key, 130_000_000, sell)]);

    [Fact]
    public void EnoughSourcesShowingTheStoredPriceReaffirmIt()
    {
        var result = FuelPriceConfirmer.Confirm([Table("a.vn"), Table("b.vn")], Stored, Settings);

        result.Confirmed.Should().BeEmpty();
        result.Reaffirmed.Should().Equal(Key);
    }

    [Fact]
    public void OneSourceShowingTheStoredPriceReaffirmsNothing()
    {
        var result = FuelPriceConfirmer.Confirm([Table("a.vn")], Stored, Settings);

        result.Confirmed.Should().BeEmpty();
        result.Reaffirmed.Should().BeEmpty();
    }

    [Fact]
    public void ANewPriceIsConfirmedNotReaffirmed()
    {
        var result = FuelPriceConfirmer.Confirm([Table("a.vn", 136_000_000), Table("b.vn", 136_000_000)], Stored, Settings);

        result.Confirmed.Should().ContainSingle();
        result.Reaffirmed.Should().BeEmpty();
    }

    [Fact]
    public void SourcesStillShowingThePriceAnAdminReplacedDoNotReaffirmTheAdminPrice()
    {
        var oldPrice = new Dictionary<string, FuelReading> { [Key] = new FuelReading(Key, 130_000_000, 134_000_000) };

        var result = FuelPriceConfirmer.Confirm([Table("a.vn", 134_000_000), Table("b.vn", 134_000_000)], Stored, Settings, oldPrice);

        result.Confirmed.Should().BeEmpty();
        result.Reaffirmed.Should().BeEmpty();
    }
}
