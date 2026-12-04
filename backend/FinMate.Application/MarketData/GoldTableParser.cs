using System.Globalization;
using System.Text.RegularExpressions;
using FinMate.Application.Admin.SystemConfig;

namespace FinMate.Application.MarketData;

/// <summary>Giá một lượng vàng, đồng.</summary>
public sealed record GoldReading(string GoldKey, long BuyCents, long SellCents);

/// <summary>
/// Đọc bảng giá vàng trong chữ của trang. Luật nằm ở <see cref="GoldSettings"/>. Giá vàng khác nhau theo NƠI BÁN và LOẠI vàng, nên một loại (<see cref="GoldRow"/>) chỉ
/// khớp tên đứng ĐẦU một dòng chữ của trang (<see cref="HtmlTextExtractor"/> xuống dòng ở hàng bảng và khối): "SJC" trong "BTMC SJC" hay giữa câu văn không phải dòng SJC.
/// Mỗi tên miền có thể có tên riêng (<see cref="GoldRow.SourceNames"/>). Sau tên chỉ được có số, số tăng giảm, phần trăm và vài chữ như "mua vào", "bán ra".
/// Một tên khớp nhiều chỗ thì mọi cặp giá phải giống nhau, khác nhau thì không đọc loại đó (không chọn bừa). Đọc được không có nghĩa là đúng: vẫn phải đủ nguồn khớp.
/// </summary>
public static class GoldTableParser
{
    private const int UnitSearchChars = 4000;

    private static readonly Regex Token = new(@"\S+", RegexOptions.CultureInvariant);
    private static readonly Regex Grouped = new(@"\A[+-]?\d{1,3}(?:[.,]\d{3})+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Plain = new(@"\A[+-]?\d+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Decimal = new(@"\A(?<whole>\d+)[.,](?<fraction>\d+)\z", RegexOptions.CultureInvariant);
    private static readonly Regex Percent = new(@"\A\(?[+-]?\d+(?:[.,]\d+)?%\)?\z", RegexOptions.CultureInvariant);
    private static readonly Regex UnitLabel = new(@"Đơn vị\s*:\s*(?<unit>[^\d:]{1,40}?(?:lượng|chỉ))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SlashSpaces = new(@"\s*/\s*", RegexOptions.CultureInvariant);

    /// <param name="domain">Tên miền hoặc tên máy của trang (ví dụ <c>www.24h.com.vn</c>); có thì dùng tên riêng của tên miền đó nếu cấu hình có.</param>
    public static IReadOnlyList<GoldReading> Parse(string pageText, GoldSettings settings, string? domain = null)
    {
        var readings = new List<GoldReading>();
        if (!settings.Enabled)
        {
            return readings;
        }

        foreach (var row in settings.Rows)
        {
            if (Read(pageText, row.Key, NamesFor(row, domain), settings) is { } reading)
            {
                readings.Add(reading);
            }
        }

        return readings;
    }

    public static bool IsValid(GoldReading reading, GoldSettings settings)
        => reading.BuyCents >= settings.MinPriceCents && reading.SellCents <= settings.MaxPriceCents
            && reading.BuyCents <= reading.SellCents
            && (reading.SellCents - reading.BuyCents) * 100 <= reading.SellCents * settings.MaxSpreadPercent;

    private static IReadOnlyList<string> NamesFor(GoldRow row, string? domain)
    {
        if (domain is null)
        {
            return row.Names;
        }

        var host = domain.Trim().TrimEnd('.').ToLowerInvariant();
        return row.SourceNames.FirstOrDefault(s => host == s.Domain || host.EndsWith("." + s.Domain, StringComparison.Ordinal))?.Names ?? row.Names;
    }

    private static GoldReading? Read(string text, string key, IReadOnlyList<string> rowNames, GoldSettings settings)
    {
        if (rowNames.Count == 0)
        {
            return null;
        }

        var names = string.Join('|', rowNames.OrderByDescending(n => n.Length).Select(n => string.Join(@"\s+", n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape))));
        var found = new HashSet<GoldReading>();
        foreach (Match name in Regex.Matches(text, $@"^[^\S\n]*(?<name>{names})(?![\p{{L}}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(1)))
        {
            var start = name.Groups["name"];
            if (UnitAfter(text, start.Index, settings) is not { } unit)
            {
                continue;
            }

            var prices = RowPrices(text, start.Index + start.Length, unit, settings).Where(p => p >= settings.MinPriceCents && p <= settings.MaxPriceCents).Take(2).ToList();
            if (prices.Count == 2 && new GoldReading(key, prices[0], prices[1]) is var reading && IsValid(reading, settings))
            {
                found.Add(reading);
            }
        }

        return found.Count == 1 ? found.First() : null; // hai cặp giá khác nhau cho cùng một tên: không biết dòng nào đúng
    }

    /// <summary>Các số ngay sau tên dòng đã quy ra đồng/lượng, dừng ở chữ đầu tiên không được phép (tên thương hiệu khác, câu văn).</summary>
    private static List<long> RowPrices(string text, int start, GoldUnit unit, GoldSettings settings)
    {
        var prices = new List<long>();
        foreach (Match token in Token.Matches(text, start))
        {
            var value = token.Value;
            if (Grouped.IsMatch(value) || Plain.IsMatch(value))
            {
                if (value[0] is not ('+' or '-') && long.TryParse(value.Replace(".", string.Empty).Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    prices.Add(number * unit.Multiplier);
                }
            }
            else if (Decimal.Match(value) is { Success: true } decimalNumber)
            {
                if (ScaledDecimal(decimalNumber, unit) is not { } price)
                {
                    break; // số thập phân dưới đơn vị không cho phép: không đoán là phần nghìn hay phần lẻ
                }

                prices.Add(price);
            }
            else if (!Percent.IsMatch(value) && !settings.RowWords.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return prices;
    }

    /// <summary>"129.50" theo "triệu đồng/lượng" = 129.500.000, tính bằng số nguyên. Null khi đơn vị không cho phép từng ấy chữ số thập phân.</summary>
    private static long? ScaledDecimal(Match number, GoldUnit unit)
    {
        var fraction = number.Groups["fraction"].Value;
        if (fraction.Length > unit.DecimalPlaces || !long.TryParse(number.Groups["whole"].Value + fraction, NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
        {
            return null;
        }

        var scale = (long)Math.Pow(10, fraction.Length);
        return unit.Multiplier % scale == 0 ? digits * (unit.Multiplier / scale) : null;
    }

    /// <summary>Đơn vị của nhãn "Đơn vị: …" gần nhất phía sau dòng. Không có nhãn hoặc nhãn lạ thì không đọc dòng đó.</summary>
    private static GoldUnit? UnitAfter(string text, int start, GoldSettings settings)
    {
        var match = UnitLabel.Match(text, start, Math.Min(UnitSearchChars, text.Length - start));
        if (!match.Success)
        {
            return null;
        }

        var unit = SlashSpaces.Replace(match.Groups["unit"].Value.Trim(), "/");
        return settings.Units.FirstOrDefault(u => string.Equals(SlashSpaces.Replace(u.Text.Trim(), "/"), unit, StringComparison.OrdinalIgnoreCase));
    }
}
