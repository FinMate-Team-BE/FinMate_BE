namespace FinMate.Backtest.Generation;

/// <summary>
/// Tham số sai số khi người dùng tự khai mức chi (đặc tả 2.0 §10): R = T × exp(<see cref="Bias"/> + <see cref="Sigma"/>·Z). Đây là GIẢ ĐỊNH, không phải số đo.
/// <see cref="MapFactor"/> nhân bảng quy đổi <c>agent.surveySpendEstimate</c> (phương án nhạy S4/S5).
/// </summary>
public sealed record SurveyOptions(double Bias, double Sigma, double MapFactor)
{
    /// <summary>Phương án gốc (§10): b = −0,10, σ = 0,30, bảng ×1.</summary>
    public static readonly SurveyOptions Base = new(-0.10, 0.30, 1.0);
}

/// <summary>Câu khảo sát <c>avg_monthly_spend</c> và bảng quy đổi của đặc tả 2.0 §10. Hàm thuần.</summary>
public static class SurveyModel
{
    public const string QuestionCode = "avg_monthly_spend";

    private const long Million = 1_000_000;

    /// <summary>Năm khoảng của <c>SurveySeeder</c>: cận trên (không gồm) của A–D; E là còn lại.</summary>
    private static readonly IReadOnlyList<(string Code, long UpperCents)> Bins = [("A", 5 * Million), ("B", 10 * Million), ("C", 15 * Million), ("D", 25 * Million)];

    /// <summary>Bảng quy đổi chủ sản phẩm chốt: khoảng đóng lấy điểm giữa; A = 70% cận trên; E = 120% cận dưới.</summary>
    public static readonly IReadOnlyDictionary<string, long> BaseEstimate = new SortedDictionary<string, long>(StringComparer.Ordinal)
    {
        ["A"] = 3_500_000,
        ["B"] = 7_500_000,
        ["C"] = 12_500_000,
        ["D"] = 20_000_000,
        ["E"] = 30_000_000,
    };

    /// <summary>Đáp án người dùng chọn khi chi thật mỗi tháng là <paramref name="truthMonthlyCents"/> và số ngẫu nhiên của họ là <paramref name="z"/>.</summary>
    public static string Answer(long truthMonthlyCents, double z, SurveyOptions options)
    {
        var reported = truthMonthlyCents * Math.Exp(options.Bias + (options.Sigma * z));
        foreach (var (code, upper) in Bins)
        {
            if (reported < upper)
            {
                return code;
            }
        }

        return "E";
    }

    /// <summary>Giá trị của <c>agent.surveySpendEstimate</c>: khóa <c>avg_monthly_spend:X</c>, mỗi dòng nhân <see cref="SurveyOptions.MapFactor"/> rồi làm tròn 1.000đ.</summary>
    public static IReadOnlyDictionary<string, long> Estimate(SurveyOptions options)
        => BaseEstimate.ToDictionary(p => $"{QuestionCode}:{p.Key}", p => Rng.RoundTo(p.Value * options.MapFactor, Rng.MoneyStep));
}
