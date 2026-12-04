using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;

namespace FinMate.Application.MarketData;

/// <summary>Giá bán ra của một loại vàng, còn hạn dùng.</summary>
/// <param name="SellCentsPerTael">Đồng mỗi lượng, giá cửa hàng bán ra (giá người dùng phải trả khi mua).</param>
/// <param name="ConfirmedAt">Lần gần nhất đủ nguồn báo đúng giá này, để câu trả lời ghi "giá cập nhật lúc ...".</param>
/// <param name="SourceDomains">Tên miền đã cho giá này; rỗng với giá admin nhập tay.</param>
public sealed record GoldQuote(string GoldKey, string Label, long SellCentsPerTael, DateTimeOffset ConfirmedAt, IReadOnlyList<string> SourceDomains, bool Manual);

public static class GoldQuoteMath
{
    private const long PhanPerTael = 100; // 1 lượng = 10 chỉ = 100 phân

    /// <summary>Số tiền mua <paramref name="goldPhan"/> phân vàng, làm tròn LÊN đồng: không báo thiếu số tiền phải trả.</summary>
    public static long Cost(long sellCentsPerTael, long goldPhan) => (sellCentsPerTael * goldPhan + PhanPerTael - 1) / PhanPerTael;
}

public interface IGoldQuoteService
{
    /// <summary>
    /// Giá còn hạn của một loại vàng, hoặc null: chưa có giá, giá không được xác nhận trong <c>marketData.gold.maxQuoteAgeHours</c> giờ,
    /// loại vàng không còn trong cấu hình, hay phần giá vàng đang tắt. Null nghĩa là KHÔNG biết giá: không được lấy giá cũ hay để AI tự đoán thay.
    /// </summary>
    Task<GoldQuote?> GetAsync(string goldKey, DateTimeOffset now, CancellationToken ct = default);
}

public sealed class GoldQuoteService(ISystemConfigProvider config, IMarketDataRepository market) : IGoldQuoteService
{
    public async Task<GoldQuote?> GetAsync(string goldKey, DateTimeOffset now, CancellationToken ct = default)
    {
        var gold = (await config.GetAsync(ct)).Document.MarketData.Gold;
        if (!gold.Enabled || gold.Rows.FirstOrDefault(r => r.Key == goldKey && r.Enabled) is not { } row)
        {
            return null;
        }

        var price = (await market.ListLatestGoldPricesAsync(ct)).FirstOrDefault(p => p.GoldKey == goldKey);
        if (price is null || now - price.ConfirmedAt > TimeSpan.FromHours(gold.MaxQuoteAgeHours))
        {
            return null;
        }

        return new GoldQuote(goldKey, row.Label, price.SellCents, price.ConfirmedAt, price.SourceDomains ?? [], price.Origin == FuelPriceOrigin.Manual);
    }
}
