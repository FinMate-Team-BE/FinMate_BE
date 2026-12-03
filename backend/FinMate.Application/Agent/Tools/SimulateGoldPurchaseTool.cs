using System.Globalization;
using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.MarketData;

namespace FinMate.Application.Agent;

/// <summary>
/// Công cụ <c>simulate_gold_purchase</c>: "mua 2 chỉ vàng được không?". CHỈ đánh giá khả năng chi trả, không khuyên mua hay bán, không dự đoán giá.
/// Số chỉ được quy ra tiền bằng giá bán ra còn hạn (<see cref="IGoldQuoteService"/>, không bao giờ để AI đoán giá), rồi đánh giá như mọi khoản mua bằng <see cref="SimulatePurchaseTool"/>.
/// Không có giá còn hạn thì không tính theo số chỉ; người dùng nêu số tiền thì vẫn đánh giá được.
/// </summary>
public sealed class SimulateGoldPurchaseTool(IPurchaseCheckService purchases, IGoldQuoteService quotes, ISystemConfigProvider config) : IAgentTool, IRuntimeDescribedTool
{
    public const string ToolName = "simulate_gold_purchase";

    /// <summary>Bằng chứng mang câu cố định "không khuyên mua": <see cref="AgentOrchestrator"/> ghép nó vào cuối câu trả lời nếu LLM bỏ qua.</summary>
    public const string NoteEvidenceId = "gold_note";

    private const string QuoteEvidenceId = "gold_quote";
    private const string ManualSourceName = "FinMate nhập tay";
    private const decimal PhanPerChi = 10; // chỉ để viết "2,5 chỉ"; không phải tiền

    public ToolSpec Spec { get; } = new(
        ToolName,
        "Đánh giá có ĐỦ TIỀN mua vàng không (không tư vấn đầu tư). Người dùng nêu số lượng thì điền gold_phan (1 chỉ = 10 phân, 1 cây hay lượng = 100 phân); nêu số tiền định chi thì điền price_vnd. Chỉ điền MỘT trong hai. purchase_in_days là số ngày nữa mới mua. "
            + "gold_type là mã loại vàng người dùng nói (để trống nếu không nói).",
        [
            new ToolArg("gold_phan", "int", false, 1, AgentLimits.MaxGoldPhan),
            new ToolArg("price_vnd", "int", false, 1, AgentLimits.MaxPriceVnd),
            new ToolArg("purchase_in_days", "int", false, 0, AgentLimits.MaxSimulationDays),
            new ToolArg("gold_type", "string", false, Max: 30),
        ]);

    /// <summary>Mô tả kèm các loại vàng đang bật trong cấu hình (<c>mã = tên</c>), để bộ lập kế hoạch chỉ chọn loại có thật.</summary>
    public async Task<ToolSpec> GetSpecAsync(CancellationToken ct = default)
    {
        var kinds = (await config.GetAsync(ct)).Document.MarketData.Gold.Rows.Where(r => r.Enabled).Select(r => $"{r.Key} = {r.Label}");
        return Spec with
        {
            Description = $"{Spec.Description} Các loại vàng: {string.Join("; ", kinds)}. Không nói loại thì để trống (dùng {AgentLimits.DefaultGoldKey}). "
                + $"Người dùng nói một loại hay thương hiệu KHÔNG có trong danh sách thì điền gold_type = {OtherKind}.",
        };
    }

    /// <summary>
    /// Mã bộ lập kế hoạch điền khi người dùng nói một loại vàng chưa có giá (ví dụ vàng PNJ khi chỉ có vàng miếng SJC). Không có mã này thì trợ lý từng lặng lẽ
    /// tính theo vàng miếng SJC: con số trông đúng nhưng sai loại. Hỏi theo số chỉ thì từ chối tính; hỏi theo số tiền thì vẫn đánh giá, không kèm giá vàng nào.
    /// </summary>
    public const string OtherKind = "other";

    public async Task<ToolResult> RunAsync(ToolContext context, JsonElement args, CancellationToken ct = default)
    {
        var hasQuantity = args.TryGetProperty("gold_phan", out var quantity);
        var hasMoney = args.TryGetProperty("price_vnd", out var money);
        if (hasQuantity == hasMoney)
        {
            return ToolResult.Rejected("invalid_argument:gold_phan");
        }

        var document = (await config.GetAsync(ct)).Document;
        var kind = args.TryGetProperty("gold_type", out var type) ? type.GetString()! : AgentLimits.DefaultGoldKey;
        var unpriced = kind == OtherKind;
        if (!unpriced && !document.MarketData.Gold.Rows.Any(r => r.Key == kind && r.Enabled))
        {
            return ToolResult.Rejected("invalid_argument:gold_type"); // AI không bịa được loại vàng: chỉ loại có trong cấu hình và đang bật
        }

        if (unpriced && hasQuantity)
        {
            return ToolResult.Insufficient("gold_kind_unavailable");
        }

        var quote = unpriced ? null : await quotes.GetAsync(kind, context.Now, ct);
        if (hasQuantity && quote is null)
        {
            return ToolResult.Insufficient("gold_price_stale");
        }

        var texts = document.Agent.Texts;
        var price = hasQuantity ? GoldQuoteMath.Cost(quote!.SellCentsPerTael, quantity.GetInt64()) : money.GetInt64();
        var wording = new PurchaseWording(
            PriceText: hasQuantity ? AgentTexts.Render(texts, "gold_cost", ("chi", Chi(quantity.GetInt64())), ("label", quote!.Label)) : null,
            PriceSource: hasQuantity ? EvidenceSource.Estimated : null,
            FittingSummary: AgentTexts.Render(texts, "gold_fits"));

        var result = await new SimulatePurchaseTool(purchases).SimulateAsync(context, price, args, wording, ct);
        if (result.Status != ToolStatus.Ok)
        {
            return result;
        }

        var evidence = result.Evidence.ToList();
        if (quote is not null)
        {
            evidence.Add(QuoteEvidence(quote, texts, context.Now));
        }

        evidence.Add(new Evidence(
            NoteEvidenceId, NoteEvidenceId, null, AgentTexts.Render(texts, "gold_note"), "text", EvidenceSource.Estimated, context.Now,
            ConfidenceCalculator.Compute(EvidenceSource.Estimated, context.Now, context.Now, 1.0)));

        return ToolResult.Ok(evidence, result.Actions ?? []);
    }

    private static Evidence QuoteEvidence(GoldQuote quote, IReadOnlyDictionary<string, string> texts, DateTimeOffset now)
    {
        var time = VietnamTime.ToLocal(quote.ConfirmedAt).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
        var domain = quote.SourceDomains.Count > 0 ? quote.SourceDomains[0] : null;
        return new Evidence(
            QuoteEvidenceId, QuoteEvidenceId, quote.SellCentsPerTael, AgentTexts.Render(texts, "gold_quote", ("label", quote.Label), ("time", time)), "VND",
            EvidenceSource.Document, quote.ConfirmedAt, ConfidenceCalculator.Compute(EvidenceSource.Document, quote.ConfirmedAt, now, 1.0),
            domain is null ? ManualSourceName : string.Join(", ", quote.SourceDomains),
            domain is null ? null : $"https://{domain}");
    }

    private static string Chi(long goldPhan) => (goldPhan / PhanPerChi).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');
}
