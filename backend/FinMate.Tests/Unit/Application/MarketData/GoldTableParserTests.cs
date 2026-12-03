using System.Runtime.CompilerServices;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.MarketData;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.MarketData;

/// <summary>Bộ đọc giá vàng. Dữ liệu mẫu là trang thật của 24h và CafeF ngày 2026-11-23 (đã bỏ script và style), hai nguồn hạng licensed có số giấy phép.</summary>
public class GoldTableParserTests
{
    private static readonly GoldSettings Settings = new();

    private static string Page(string file, [CallerFilePath] string here = "")
        => HtmlTextExtractor.PageText(File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", "Fixtures", file)));

    private static readonly GoldReading Sjc = new("sjc_bar", 130_000_000, 135_000_000);

    [Theory]
    [InlineData("gold-24h-2026-11-23.html")]
    [InlineData("gold-cafef-2026-11-23.html")]
    public void ReadsTheSjcBarPriceOfTheRealPages(string file)
        => GoldTableParser.Parse(Page(file), Settings).Where(r => r.GoldKey == Sjc.GoldKey).Should().Equal(Sjc); // trang còn có loại khác (vàng nhẫn, tắt mặc định)

    [Fact]
    public void ChangeColumnsAndPercentagesAreSkipped()
        => GoldTableParser.Parse("Giá vàng miếng SJC Mua vào 130,000 1,500 (1.17%) Bán ra 135,000 1,500 (1.12%) Đơn vị: nghìn đồng/ lượng", Settings).Should().Equal(Sjc);

    [Fact]
    public void APricePerChiIsConvertedToPerLuong()
        => GoldTableParser.Parse("Vàng SJC 1L 13.000.000 13.500.000 Đơn vị: đồng / chỉ", Settings with { Rows = [new GoldRow { Key = "sjc_bar", Label = "x", Names = ["Vàng SJC 1L"] }] })
            .Should().Equal(Sjc);

    [Theory]
    [InlineData("vàng miếng SJC lên mốc 135 triệu đồng/lượng. Đơn vị: nghìn đồng/lượng")]
    [InlineData("Tìm mã vàng nhanh SJC DOJI HN 130,000 135,000 Đơn vị: nghìn đồng/lượng")]
    [InlineData("SJC 130,000 135,000")]
    [InlineData("SJC 130,000 135,000 Đơn vị: tỉ đồng/lượng")]
    public void SentencesOtherBrandsAndUnknownUnitsAreNotPrices(string text)
        => GoldTableParser.Parse(text, Settings).Should().BeEmpty();

    [Fact]
    public void ABuyPriceAboveTheSellPriceIsRejected()
        => GoldTableParser.Parse("SJC 135,000 130,000 Đơn vị: nghìn đồng/lượng", Settings).Should().BeEmpty();

    [Fact]
    public void DisabledReadsNothing()
        => GoldTableParser.Parse("SJC 130,000 135,000 Đơn vị: nghìn đồng/lượng", Settings with { Enabled = false }).Should().BeEmpty();

    // ----- 2026-12-03: mỗi loại vàng là một dòng của MỘT nơi bán; giá khác nhau theo nơi bán nên không được bắt nhầm dòng -----

    /// <summary>Cấu trúc bảng 24h (ngày 03/12): mỗi nơi bán một dòng, "SJC" còn nằm trong "BTMC SJC" và "Phú Qúy SJC" với giá khác.</summary>
    private const string Board24h = """
        <table><tr><td>Đơn vị: nghìn đồng/lượng</td><td>Giá mua</td><td>Giá bán</td></tr></table>
        <table>
        <tr><td><h2>BTMC SJC</h2></td><td>129,500 300</td><td>135,500 600</td></tr>
        <tr><td><h2>SJC</h2></td><td>132,000 1600</td><td>136,000 1100</td></tr>
        <tr><td><h2>Phú Qúy SJC</h2></td><td>130,000 600</td><td>136,000 1100</td></tr>
        <tr><td><h2>BTMH</h2></td><td>129,500 1200</td><td>134,500 1200</td></tr>
        </table><p>Đơn vị: nghìn đồng/lượng</p>
        """;

    /// <summary>Cấu trúc CafeF (ngày 03/12): ô tóm tắt theo nghìn đồng, bảng thương hiệu theo triệu đồng có số thập phân.</summary>
    private const string BoardCafef = """
        <h1>Giá vàng hôm nay: Giá vàng miếng SJC, vàng nhẫn 9999 niêm yết</h1>
        <div><div>Giá vàng miếng SJC</div><p>Mua vào</p><p>132,000</p><p>1,600 (1.23%)</p><p>Bán ra</p><p>136,000</p><p>1,100 (0.82%)</p></div>
        <div><div>Giá vàng nhẫn</div><p>Mua vào</p><p>129,500</p><p>Bán ra</p><p>134,500</p></div>
        <p>Đơn vị: nghìn đồng/ lượng</p>
        <table><tr><td><div>Nhẫn ép vỉ Kim Gia Bảo</div></td><td><div>129.50</div><div>1.20</div></td><td><div>134.50</div><div>1.20</div></td></tr>
        <tr><td><div>Vàng miếng SJC</div></td><td><div>132.00</div><div>1.60</div></td><td><div>136.00</div><div>1.10</div></td></tr></table>
        <p>Đơn vị: triệu đồng/ lượng</p>
        """;

    private static readonly GoldRow SjcRow = new()
    {
        Key = "sjc_bar", Label = "vàng miếng SJC", Names = ["Vàng miếng SJC", "SJC"],
        SourceNames = [new GoldSourceNames { Domain = "24h.com.vn", Names = ["SJC"] }, new GoldSourceNames { Domain = "cafef.vn", Names = ["Giá vàng miếng SJC", "Vàng miếng SJC"] }],
    };

    private static readonly GoldRow RingRow = new()
    {
        Key = "btmh_ring", Label = "vàng nhẫn Bảo Tín Mạnh Hải", Names = ["Nhẫn ép vỉ Kim Gia Bảo"],
        SourceNames = [new GoldSourceNames { Domain = "24h.com.vn", Names = ["BTMH"] }, new GoldSourceNames { Domain = "cafef.vn", Names = ["Nhẫn ép vỉ Kim Gia Bảo"] }],
    };

    private static readonly GoldSettings Typed = new() { Rows = [SjcRow, RingRow] };

    private static IReadOnlyList<GoldReading> Read(string html, string? domain, GoldSettings? settings = null)
        => GoldTableParser.Parse(HtmlTextExtractor.PageText(html), settings ?? Typed, domain);

    [Fact]
    public void ANameInsideAnotherSellersRowIsNotThatRow()
        => Read(Board24h, "www.24h.com.vn").Should().Equal(new GoldReading("sjc_bar", 132_000_000, 136_000_000), new GoldReading("btmh_ring", 129_500_000, 134_500_000));

    [Fact]
    public void TheSameKindsAreReadOnTheOtherSourceInBothItsLayouts()
        => Read(BoardCafef, "cafef.vn").Should().Equal(new GoldReading("sjc_bar", 132_000_000, 136_000_000), new GoldReading("btmh_ring", 129_500_000, 134_500_000));

    [Fact]
    public void NamesOfAnotherSourceAreNotUsed()
        => Read("<p>Nhẫn ép vỉ Kim Gia Bảo 129,500 134,500</p><p>Đơn vị: nghìn đồng/lượng</p>", "24h.com.vn").Should().BeEmpty();

    [Fact]
    public void WithoutADomainTheSharedNamesAreUsed()
        => Read("<p>Nhẫn ép vỉ Kim Gia Bảo 129,500 134,500</p><p>Đơn vị: nghìn đồng/lượng</p>", null).Should().Equal(new GoldReading("btmh_ring", 129_500_000, 134_500_000));

    [Fact]
    public void ADecimalPriceIsReadOnlyUnderAUnitThatAllowsIt()
    {
        Read("<p>Vàng miếng SJC 130.00 1.50 135.00 1.50</p><p>Đơn vị: triệu đồng/ lượng</p>", null).Should().Equal(new GoldReading("sjc_bar", 130_000_000, 135_000_000));
        Read("<p>Vàng miếng SJC 130.00 135.00</p><p>Đơn vị: nghìn đồng/lượng</p>", null).Should().BeEmpty();
        Read("<p>Vàng miếng SJC 130.005 135.005</p><p>Đơn vị: triệu đồng/ lượng</p>", null).Should().BeEmpty();
    }

    [Fact]
    public void OneNameShowingTwoDifferentPricesIsNotRead()
        => Read("<p>SJC 132,000 136,000</p><p>SJC 131,000 135,500</p><p>Đơn vị: nghìn đồng/lượng</p>", "24h.com.vn").Should().NotContain(r => r.GoldKey == "sjc_bar");

    [Fact]
    public void OneNameShowingTheSamePriceTwiceIsRead()
        => Read("<p>SJC 132,000 136,000</p><p>SJC 132,000 136,000</p><p>Đơn vị: nghìn đồng/lượng</p>", "24h.com.vn").Should().Contain(new GoldReading("sjc_bar", 132_000_000, 136_000_000));

    [Fact]
    public void ANameMidSentenceIsNotARow()
        => Read("<p>Giá vàng miếng SJC hôm nay SJC 131,000 135,500</p><p>Đơn vị: nghìn đồng/lượng</p>", "24h.com.vn").Should().BeEmpty();
}
