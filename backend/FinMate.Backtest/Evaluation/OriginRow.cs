namespace FinMate.Backtest.Evaluation;

public static class Methods
{
    public const string Model = "model";
    public const string Hold = "B-hold";
    public const string RecurringOnly = "B0";
    public const string Mean30 = "B-mean30";
    public const string Naive = "B-naive";

    public static readonly IReadOnlyList<string> Balance = [Model, Hold, RecurringOnly, Mean30, Naive];
    public static readonly IReadOnlyList<string> Flexible = [Model, Mean30, Naive];
}

public static class Modes
{
    /// <summary>Chế độ đáp án (D8): cận trên.</summary>
    public const string Oracle = "oracle";
}

/// <summary>
/// Kết quả của một (người, kịch bản, mốc, tầm): số dư thực tế và dự báo của mô hình + từng baseline, chi linh hoạt dự báo và thực tế.
/// <paramref name="IncomeActual"/>/<paramref name="IncomeModel"/>: thu không định kỳ thực tế / mô hình chiếu trong [T, T+h] (Phase 97).
/// <see cref="User"/> là người gốc (hồ sơ × hạt giống), dùng để bootstrap theo người (D10).
/// </summary>
public sealed record OriginRow(
    string Mode,
    string Scenario,
    string Persona,
    int User,
    DateOnly Origin,
    int Horizon,
    bool LowConfidence,
    bool Affected,
    long Actual,
    long Start,
    long Expected,
    long Low,
    long High,
    long RecurringOnly,
    long Mean30,
    long Naive,
    long FlexActual,
    long FlexModel,
    long FlexMean30,
    long FlexNaive,
    long IncomeActual = 0,
    long IncomeModel = 0)
{
    /// <summary>K10: thế giới j của người gốc; 0 ở mọi kịch bản khác. Cùng (người, mốc, tầm) có thể có nhiều thế giới K10.</summary>
    public int Variant { get; init; }

    /// <summary>K10: tuổi dữ liệu (ngày) của mốc; null ở mọi kịch bản khác.</summary>
    public int? Age { get; init; }

    /// <summary>
    /// Đặc tả 2.0 §13: <c>activeDays</c> &lt; <c>forecast.minHistoryDays</c>, do harness đếm trên đúng đường engine đọc (<c>GetTransactionsAsync</c>, ví được tính,
    /// trước T), nên như nhau với mọi mô hình.
    /// </summary>
    public bool ShortHistory { get; init; }

    /// <summary>Người gốc có ngân sách (§5.4).</summary>
    public bool HasBudget { get; init; }

    public long Predicted(string method) => method switch
    {
        Methods.Model => Expected,
        Methods.Hold => Start,
        Methods.RecurringOnly => RecurringOnly,
        Methods.Mean30 => Mean30,
        Methods.Naive => Naive,
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
    };

    public long PredictedFlexible(string method) => method switch
    {
        Methods.Model => FlexModel,
        Methods.Mean30 => FlexMean30,
        Methods.Naive => FlexNaive,
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
    };

    public bool InsideBand => Actual >= Math.Min(Low, High) && Actual <= Math.Max(Low, High);

    public long BandWidth => Math.Abs(High - Low);
}
