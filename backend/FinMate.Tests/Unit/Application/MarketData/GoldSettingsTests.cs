using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.MarketData;

/// <summary>Cấu hình loại vàng (2026-12-03): mặc định hai loại mà hai nguồn 24h và CafeF cùng có; vàng nhẫn tắt cho tới khi kiểm nhiều ngày. Cấu hình admin đã lưu trước đó phải còn đọc được.</summary>
public class GoldSettingsTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static SystemConfigDocument WithGold(GoldSettings gold)
    {
        var document = new SystemConfigDocument();
        return document with { MarketData = document.MarketData with { Gold = gold } };
    }

    private static bool Valid(GoldSettings gold) => new SystemConfigDocumentValidator().Validate(WithGold(gold)).IsValid;

    [Fact]
    public void TheDefaultsPointEachKindAtItsRowOnEachSource()
    {
        var rows = new GoldSettings().Rows;

        rows.Select(r => (r.Key, r.Enabled)).Should().Equal(("sjc_bar", true), ("btmh_ring", false));
        var sjc = rows[0].SourceNames.ToDictionary(s => s.Domain, s => s.Names);
        sjc["24h.com.vn"].Should().Equal("SJC");
        sjc["cafef.vn"].Should().Equal("Giá vàng miếng SJC", "Vàng miếng SJC");
        var ring = rows[1].SourceNames.ToDictionary(s => s.Domain, s => s.Names);
        ring["24h.com.vn"].Should().Equal("BTMH");
        ring["cafef.vn"].Should().Equal("Nhẫn ép vỉ Kim Gia Bảo");
        Valid(new GoldSettings()).Should().BeTrue();
    }

    [Fact]
    public void AConfigurationSavedBeforeTheNewFieldsStillReadsAndIsValid()
    {
        const string saved = """{"enabled":true,"rows":[{"key":"sjc_bar","label":"vàng miếng SJC","names":["Vàng miếng SJC","SJC"]}],"units":[{"text":"nghìn đồng/lượng","multiplier":1000}]}""";

        var gold = JsonSerializer.Deserialize<GoldSettings>(saved, Json)!;

        gold.Rows.Single().Enabled.Should().BeTrue();
        gold.Rows.Single().SourceNames.Should().BeEmpty();
        gold.Units.Single().DecimalPlaces.Should().Be(0);
        Valid(gold).Should().BeTrue();
    }

    [Theory]
    [InlineData("24H.com.vn")]
    [InlineData("https://24h.com.vn")]
    [InlineData("")]
    public void ASourceDomainMustBeABareLowercaseDomain(string domain)
        => Valid(new GoldSettings { Rows = [new GoldRow { Key = "sjc_bar", Label = "x", Names = ["SJC"], SourceNames = [new GoldSourceNames { Domain = domain, Names = ["SJC"] }] }] })
            .Should().BeFalse();

    [Fact]
    public void ASourceNeedsOneToTenShortNames()
    {
        static GoldSettings With(params string[] names) => new() { Rows = [new GoldRow { Key = "sjc_bar", Label = "x", Names = ["SJC"], SourceNames = [new GoldSourceNames { Domain = "24h.com.vn", Names = names }] }] };

        Valid(With()).Should().BeFalse();
        Valid(With(new string('x', 51))).Should().BeFalse();
        Valid(With(Enumerable.Range(0, 11).Select(i => $"n{i}").ToArray())).Should().BeFalse();
        Valid(With("SJC")).Should().BeTrue();
    }

    [Fact]
    public void AtMostTenSourcesPerKind()
        => Valid(new GoldSettings { Rows = [new GoldRow { Key = "sjc_bar", Label = "x", Names = ["SJC"], SourceNames = Enumerable.Range(0, 11).Select(i => new GoldSourceNames { Domain = $"a{i}.vn", Names = ["SJC"] }).ToList() }] })
            .Should().BeFalse();

    [Theory]
    [InlineData(0, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(-1, false)]
    public void DecimalPlacesStayBetweenZeroAndThree(int places, bool valid)
        => Valid(new GoldSettings { Units = [new GoldUnit { Text = "triệu đồng/lượng", Multiplier = 1_000_000, DecimalPlaces = places }] }).Should().Be(valid);
}
