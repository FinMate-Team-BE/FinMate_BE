using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.MarketData;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>
/// "Mua 2 chỉ vàng được không?": backend quy số chỉ ra tiền bằng giá còn hạn rồi đánh giá khả năng chi trả như một khoản mua bình thường.
/// AI không được tự đoán giá, và câu trả lời không được đọc thành lời khuyên mua.
/// </summary>
public class SimulateGoldPurchaseToolTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(7));
    private static readonly DateOnly Today = new(2026, 12, 2);
    private static readonly GoldQuote Quote = new("sjc_bar", "vàng miếng SJC", 135_300_000, new DateTimeOffset(2026, 12, 2, 1, 5, 0, TimeSpan.Zero), ["24h.com.vn", "cafef.vn"], false);

    private static JsonElement Args(object args) => JsonDocument.Parse(JsonSerializer.Serialize(args)).RootElement.Clone();

    private static PurchaseCheckDto Check(string verdict = "fits_plan", long after = 40_000_000)
        => new(
            "assessable", verdict, "Nếu mua khoản này, số dư vẫn trên vùng đệm. Phù hợp với kế hoạch hiện tại theo dữ liệu đang có.", 27_060_000, Today, null,
            new PurchasePeriodDto(Today, Today.AddDays(29), "next_income"),
            new PurchasePointDto(Today.AddDays(3), after + 27_060_000), new PurchasePointDto(Today.AddDays(3), after), null,
            1_000_000, after < 0 ? -after : 0, new PurchaseBudgetImpactDto("unknown", null, null, null, null), new PurchasePlanImpactDto("unknown", null, null),
            null, null, [], [], "high", Now.AddHours(-1), Now);

    private static (SimulateGoldPurchaseTool Tool, Func<PurchaseCheckCommand?> Sent) Build(
        GoldQuote? quote, PurchaseCheckDto? check = null, Dictionary<string, string>? texts = null, GoldSettings? gold = null, GoldQuote? ringQuote = null)
    {
        PurchaseCheckCommand? sent = null;
        var purchases = new Mock<IPurchaseCheckService>();
        purchases.Setup(p => p.CheckAsync(It.IsAny<PurchaseCheckCommand>(), It.IsAny<CancellationToken>()))
            .Callback<PurchaseCheckCommand, CancellationToken>((c, _) => sent = c)
            .ReturnsAsync(check ?? Check());
        var quotes = new Mock<IGoldQuoteService>();
        quotes.Setup(q => q.GetAsync("sjc_bar", Now, It.IsAny<CancellationToken>())).ReturnsAsync(quote);
        quotes.Setup(q => q.GetAsync("ring", Now, It.IsAny<CancellationToken>())).ReturnsAsync(ringQuote);
        var document = new SystemConfigDocument();
        if (gold is not null)
        {
            document = document with { MarketData = document.MarketData with { Gold = gold } };
        }

        if (texts is not null)
        {
            document = document with { Agent = document.Agent with { Texts = texts } };
        }

        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, document, null));
        return (new SimulateGoldPurchaseTool(purchases.Object, quotes.Object, config.Object), () => sent);
    }

    private static Task<ToolResult> RunAsync(SimulateGoldPurchaseTool tool, object args) => tool.RunAsync(new ToolContext(Guid.NewGuid(), Now), Args(args));

    [Fact]
    public async Task TwoChiAreTurnedIntoMoneyByTheBackendAndCheckedLikeAnyPurchase()
    {
        var (tool, sent) = Build(Quote);

        var result = await RunAsync(tool, new { gold_phan = 20, purchase_in_days = 3 });

        result.Status.Should().Be(ToolStatus.Ok);
        sent()!.AmountCents.Should().Be(27_060_000);
        sent()!.PurchaseDate.Should().Be(Today.AddDays(3));
        var price = result.Evidence.Single(e => e.Id == "price");
        price.ValueVnd.Should().Be(27_060_000);
        price.Source.Should().Be(EvidenceSource.Estimated);
        price.Text.Should().Contain("2 chỉ").And.Contain("vàng miếng SJC").And.NotContain("người dùng nêu");
    }

    [Fact]
    public async Task TheAnswerShowsWhichPriceWasUsedWhenAndFromWhere()
    {
        var (tool, _) = Build(Quote);

        var quote = (await RunAsync(tool, new { gold_phan = 25 })).Evidence.Single(e => e.Id == "gold_quote");

        quote.ValueVnd.Should().Be(135_300_000);
        quote.Source.Should().Be(EvidenceSource.Document);
        quote.AsOf.Should().Be(Quote.ConfirmedAt);
        quote.SourceName.Should().Be("24h.com.vn, cafef.vn");
        quote.SourceUrl.Should().Be("https://24h.com.vn");
        quote.Text.Should().Contain("bán ra").And.Contain("mỗi lượng").And.Contain("08:05 02/12/2026", "giờ Việt Nam");
    }

    [Fact]
    public async Task HalfAChiIsWrittenAsADecimal()
    {
        var (tool, _) = Build(Quote);

        (await RunAsync(tool, new { gold_phan = 25 })).Evidence.Single(e => e.Id == "price").Text.Should().Contain("2,5 chỉ");
    }

    [Fact]
    public async Task EveryGoldAnswerCarriesTheFixedNote()
    {
        var (tool, _) = Build(Quote);

        var note = (await RunAsync(tool, new { gold_phan = 20 })).Evidence.Single(e => e.Id == "gold_note");

        note.ValueVnd.Should().BeNull();
        note.Text.Should().Contain("không khuyên nên hay không nên mua vàng");
    }

    [Fact]
    public async Task AFittingResultIsNeverWordedAsAnEndorsement()
    {
        var (tool, _) = Build(Quote);

        var verdict = (await RunAsync(tool, new { gold_phan = 20 })).Evidence.Single(e => e.Id == "verdict").Text!;

        verdict.Should().StartWith("verdict: feasible");
        verdict.Should().NotContainEquivalentOf("phù hợp");
    }

    [Fact]
    public async Task AShortfallKeepsTheExplanationOfTheCashFlowCheck()
    {
        var (tool, _) = Build(Quote, Check("shortfall_risk", after: -2_000_000) with { Summary = "Nếu mua khoản này, có nguy cơ thiếu 2.000.000 ₫." });

        (await RunAsync(tool, new { gold_phan = 20 })).Evidence.Single(e => e.Id == "verdict").Text
            .Should().StartWith("verdict: infeasible").And.Contain("có nguy cơ thiếu");
    }

    [Fact]
    public async Task WithoutACurrentPriceAQuantityCannotBeEvaluatedAndNothingIsGuessed()
    {
        var (tool, sent) = Build(quote: null);

        var result = await RunAsync(tool, new { gold_phan = 20 });

        result.Status.Should().Be(ToolStatus.InsufficientData);
        result.Code.Should().Be("gold_price_stale");
        sent().Should().BeNull();
        AgentMessages.Insufficient("gold_price_stale").Should().Contain("giá vàng").And.Contain("số tiền");
    }

    [Fact]
    public async Task AnAmountOfMoneyCanBeEvaluatedEvenWithoutAPrice()
    {
        var (tool, sent) = Build(quote: null);

        var result = await RunAsync(tool, new { price_vnd = 20_000_000 });

        result.Status.Should().Be(ToolStatus.Ok);
        sent()!.AmountCents.Should().Be(20_000_000);
        result.Evidence.Should().NotContain(e => e.Id == "gold_quote");
        result.Evidence.Should().Contain(e => e.Id == "gold_note");
        result.Evidence.Single(e => e.Id == "price").Source.Should().Be(EvidenceSource.UserEntered);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"gold_phan\":20,\"price_vnd\":1000000}")]
    public async Task ExactlyOneOfQuantityOrMoneyIsRequired(string json)
    {
        var (tool, sent) = Build(Quote);

        var result = await tool.RunAsync(new ToolContext(Guid.NewGuid(), Now), JsonDocument.Parse(json).RootElement.Clone());

        result.Status.Should().Be(ToolStatus.Rejected);
        result.Code.Should().Be("invalid_argument:gold_phan");
        sent().Should().BeNull();
    }

    [Fact]
    public async Task AnAdminCanRewordTheFixedNote()
    {
        var (tool, _) = Build(Quote, texts: new Dictionary<string, string> { ["gold_note"] = "FinMate chỉ tính tiền của bạn." });

        (await RunAsync(tool, new { gold_phan = 20 })).Evidence.Single(e => e.Id == "gold_note").Text.Should().Be("FinMate chỉ tính tiền của bạn.");
    }

    [Fact]
    public void TheSpecAllowsAQuantityOrAnAmountAndNothingAboutTheUser()
    {
        var (tool, _) = Build(Quote);

        tool.Spec.Name.Should().Be("simulate_gold_purchase");
        tool.Spec.Args.Select(a => (a.Name, a.Required)).Should().BeEquivalentTo([("gold_phan", false), ("price_vnd", false), ("purchase_in_days", false), ("gold_type", false)]);
    }

    // ----- 2026-12-03: loại vàng (plan 2026-12-03-gold-price-types, Task 4) -----

    private static readonly GoldSettings TwoKinds = new()
    {
        Rows =
        [
            new GoldRow { Key = "sjc_bar", Label = "vàng miếng SJC", Names = ["SJC"] },
            new GoldRow { Key = "ring", Label = "vàng nhẫn thử", Names = ["Nhẫn"] },
            new GoldRow { Key = "off_kind", Label = "loại đang tắt", Names = ["Tắt"], Enabled = false },
        ],
    };

    private static readonly GoldQuote RingQuote = new("ring", "vàng nhẫn thử", 134_500_000, new DateTimeOffset(2026, 12, 2, 1, 5, 0, TimeSpan.Zero), ["24h.com.vn", "cafef.vn"], false);

    [Fact]
    public async Task TheKindTheUserNamedIsPricedAndNamedInTheAnswer()
    {
        var (tool, sent) = Build(Quote, gold: TwoKinds, ringQuote: RingQuote);

        var result = await RunAsync(tool, new { gold_phan = 20, gold_type = "ring" });

        sent()!.AmountCents.Should().Be(26_900_000);
        result.Evidence.Single(e => e.Id == "gold_quote").Text.Should().Contain("vàng nhẫn thử");
        result.Evidence.Single(e => e.Id == "price").Text.Should().Contain("vàng nhẫn thử");
    }

    [Fact]
    public async Task WithoutAKindTheSjcBarIsUsedAndSaid()
    {
        var (tool, _) = Build(Quote, gold: TwoKinds, ringQuote: RingQuote);

        (await RunAsync(tool, new { gold_phan = 20 })).Evidence.Single(e => e.Id == "gold_quote").Text.Should().Contain("vàng miếng SJC");
    }

    [Theory]
    [InlineData("made_up")]
    [InlineData("off_kind")]
    public async Task AKindNotOfferedIsRejectedBeforeAnythingIsRead(string kind)
    {
        var (tool, sent) = Build(Quote, gold: TwoKinds, ringQuote: RingQuote);

        var result = await RunAsync(tool, new { gold_phan = 20, gold_type = kind });

        result.Status.Should().Be(ToolStatus.Rejected);
        result.Code.Should().Be("invalid_argument:gold_type");
        sent().Should().BeNull();
    }

    [Fact]
    public async Task AKindWithoutACurrentPriceAsksForTheAmount()
    {
        var (tool, _) = Build(Quote, gold: TwoKinds, ringQuote: null);

        (await RunAsync(tool, new { gold_phan = 20, gold_type = "ring" })).Code.Should().Be("gold_price_stale");
    }

    [Fact]
    public async Task ThePlannerIsToldWhichKindsExist()
    {
        var (tool, _) = Build(Quote, gold: TwoKinds);

        var spec = await tool.GetSpecAsync();

        spec.Description.Should().Contain("sjc_bar = vàng miếng SJC").And.Contain("ring = vàng nhẫn thử").And.NotContain("off_kind");
        spec.Args.Should().Contain(a => a.Name == "gold_type");
    }

    [Fact]
    public async Task TheRegistrySendsThePlannerTheDescriptionWithTheKinds()
    {
        var (tool, _) = Build(Quote, gold: TwoKinds);

        (await new ToolRegistry([tool]).SpecsAsync()).Single().Description.Should().Contain("ring = vàng nhẫn thử");
    }

    // ----- 2026-12-03: hỏi loại vàng chưa có giá thì nói thẳng, không lặng lẽ tính theo vàng miếng SJC -----

    [Fact]
    public async Task AKindWithoutAPriceIsNotSilentlyPricedAsAnotherKind()
    {
        var (tool, sent) = Build(Quote, gold: TwoKinds);

        var result = await RunAsync(tool, new { gold_phan = 20, gold_type = SimulateGoldPurchaseTool.OtherKind });

        result.Status.Should().Be(ToolStatus.InsufficientData);
        result.Code.Should().Be("gold_kind_unavailable");
        sent().Should().BeNull();
        AgentMessages.Insufficient("gold_kind_unavailable").Should().Contain("chưa có giá").And.Contain("số tiền");
    }

    [Fact]
    public async Task AnAmountForAKindWithoutAPriceIsStillEvaluatedWithoutAnyQuote()
    {
        var (tool, sent) = Build(Quote, gold: TwoKinds);

        var result = await RunAsync(tool, new { price_vnd = 20_000_000, gold_type = SimulateGoldPurchaseTool.OtherKind });

        result.Status.Should().Be(ToolStatus.Ok);
        sent()!.AmountCents.Should().Be(20_000_000);
        result.Evidence.Should().NotContain(e => e.Id == "gold_quote");
    }

    [Fact]
    public async Task ThePlannerIsToldToMarkAKindThatIsNotListed()
        => (await Build(Quote, gold: TwoKinds).Tool.GetSpecAsync()).Description.Should().Contain($"gold_type = {SimulateGoldPurchaseTool.OtherKind}");
}
