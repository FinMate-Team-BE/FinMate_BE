using FinMate.Backtest.Generation;

namespace FinMate.Backtest.Evaluation;

public static class CohortNames
{
    public const string Short = "short";
    public const string Full = "full";
    public const string All = "all";
    public const string NoAge = "-";
    public const string AllAges = "all";
    public const string AllBudgets = "all";
    public const string WithBudget = "yes";
    public const string NoBudget = "no";

    public static string Of(OriginRow r) => r.ShortHistory ? Short : Full;

    public static string AgeOf(OriginRow r) => r.Age is { } a ? a.ToString(System.Globalization.CultureInfo.InvariantCulture) : NoAge;

    public static string BudgetOf(OriginRow r) => r.HasBudget ? WithBudget : NoBudget;
}

/// <summary>
/// Đặc tả 2.0 §13: tổng theo người ở ô nhỏ nhất (kịch bản, nhóm lịch sử, hồ sơ, tầm, tuổi K10, ngân sách, người). Mọi số là tổng nguyên, để
/// <c>--compare-pair</c> gộp lại bất kỳ ô nào và bootstrap theo người mà không cần dòng gốc.
/// </summary>
/// <param name="Scale">Σ|số dư thực tế − số dư lúc dự báo|.</param>
/// <param name="Inside">Số mốc số dư thực tế nằm trong dải.</param>
public sealed record PerUserCell(
    string Mode, string Scenario, string Cohort, string Persona, int Horizon, string Age, string Budget, int User,
    long N, long AbsErr, long Err, long AbsHold, long AbsB0, long Scale, long Inside)
{
    public static PerUserCell Sum(PerUserCell key, IEnumerable<PerUserCell> cells)
    {
        long n = 0, abs = 0, err = 0, hold = 0, b0 = 0, scale = 0, inside = 0;
        foreach (var c in cells)
        {
            n += c.N;
            abs += c.AbsErr;
            err += c.Err;
            hold += c.AbsHold;
            b0 += c.AbsB0;
            scale += c.Scale;
            inside += c.Inside;
        }

        return key with { N = n, AbsErr = abs, Err = err, AbsHold = hold, AbsB0 = b0, Scale = scale, Inside = inside };
    }
}

/// <summary>
/// Một ô của bảng nhóm (§13): MAE của mô hình, B-hold, B0; mức mô hình tốt hơn B-hold / B0 (1 − ΣMAE mô hình / ΣMAE baseline, CI bootstrap theo người);
/// thiên lệch; quy mô; tỉ lệ nằm trong dải.
/// </summary>
public sealed record CohortMetric(
    string Mode, string Scenario, string Cohort, string Persona, string Age, string Budget, int Horizon, long N, int Users,
    long MaeModel, long MaeHold, long MaeB0, double? SkillHoldPct, double? SkillHoldLow, double? SkillHoldHigh,
    double? SkillB0Pct, double? SkillB0Low, double? SkillB0High, long BiasModel, long Scale, double CoveragePct);

public static class Cohorts
{
    /// <summary>Ô nhỏ nhất theo người, sắp xếp tất định.</summary>
    public static IReadOnlyList<PerUserCell> PerUser(IReadOnlyList<OriginRow> rows)
        => rows.GroupBy(r => (r.Mode, r.Scenario, Cohort: CohortNames.Of(r), r.Persona, r.Horizon, Age: CohortNames.AgeOf(r), Budget: CohortNames.BudgetOf(r), r.User))
            .Select(g => new PerUserCell(
                g.Key.Mode, g.Key.Scenario, g.Key.Cohort, g.Key.Persona, g.Key.Horizon, g.Key.Age, g.Key.Budget, g.Key.User,
                g.Count(), g.Sum(r => Math.Abs(r.Expected - r.Actual)), g.Sum(r => r.Expected - r.Actual), g.Sum(r => Math.Abs(r.Start - r.Actual)),
                g.Sum(r => Math.Abs(r.RecurringOnly - r.Actual)), g.Sum(r => Math.Abs(r.Actual - r.Start)), g.Count(r => r.InsideBand)))
            .OrderBy(c => Order(c.Mode, c.Scenario, c.Cohort, c.Persona, c.Horizon, c.Age, c.Budget), StringComparer.Ordinal).ThenBy(c => c.User)
            .ToList();

    /// <summary>
    /// Các ô của <c>cohort.csv</c>: mọi kịch bản × nhóm (thiếu / đủ / tất cả) × hồ sơ (gộp và từng hồ sơ); K10 thêm tuổi × ngân sách (gộp hồ sơ và nhóm).
    /// </summary>
    public static IReadOnlyList<CohortMetric> Compute(IReadOnlyList<PerUserCell> cells)
    {
        var groups = new Dictionary<(string Mode, string Scenario, string Cohort, string Persona, string Age, string Budget, int Horizon), List<PerUserCell>>();
        foreach (var c in cells)
        {
            foreach (var cohort in new[] { c.Cohort, CohortNames.All })
            {
                foreach (var persona in new[] { c.Persona, MetricsBook.AllPersonas })
                {
                    Add(groups, (c.Mode, c.Scenario, cohort, persona, CohortNames.AllAges, CohortNames.AllBudgets, c.Horizon), c);
                }
            }

            if (c.Age != CohortNames.NoAge)
            {
                foreach (var age in new[] { c.Age, CohortNames.AllAges })
                {
                    foreach (var budget in new[] { c.Budget, CohortNames.AllBudgets })
                    {
                        if (age != CohortNames.AllAges || budget != CohortNames.AllBudgets)
                        {
                            Add(groups, (c.Mode, c.Scenario, CohortNames.All, MetricsBook.AllPersonas, age, budget, c.Horizon), c);
                        }
                    }
                }
            }
        }

        return groups
            .OrderBy(g => Order(g.Key.Mode, g.Key.Scenario, g.Key.Cohort, g.Key.Persona, g.Key.Horizon, g.Key.Age, g.Key.Budget), StringComparer.Ordinal)
            .Select(g => Metric(g.Key, g.Value))
            .ToList();
    }

    /// <summary>Gộp các ô của cùng một người.</summary>
    public static List<PerUserCell> ByUser(IEnumerable<PerUserCell> cells)
        => cells.GroupBy(c => c.User).OrderBy(g => g.Key).Select(g => PerUserCell.Sum(g.First(), g)).ToList();

    private static CohortMetric Metric((string Mode, string Scenario, string Cohort, string Persona, string Age, string Budget, int Horizon) k, List<PerUserCell> cells)
    {
        var users = ByUser(cells);
        var total = PerUserCell.Sum(users[0], users);
        var seed = $"cohort|{k.Mode}|{k.Scenario}|{k.Cohort}|{k.Persona}|{k.Age}|{k.Budget}|{k.Horizon}";
        var (hold, holdLow, holdHigh) = Skill(users, u => u.AbsHold, total.AbsHold, total.AbsErr, $"{seed}|hold");
        var (b0, b0Low, b0High) = Skill(users, u => u.AbsB0, total.AbsB0, total.AbsErr, $"{seed}|b0");
        return new CohortMetric(
            k.Mode, k.Scenario, k.Cohort, k.Persona, k.Age, k.Budget, k.Horizon, total.N, users.Count,
            Mean(total.AbsErr, total.N), Mean(total.AbsHold, total.N), Mean(total.AbsB0, total.N), hold, holdLow, holdHigh, b0, b0Low, b0High,
            Mean(total.Err, total.N), Mean(total.Scale, total.N), Pct((double)total.Inside / total.N));
    }

    private static (double? Point, double? Low, double? High) Skill(List<PerUserCell> users, Func<PerUserCell, long> baseline, long baselineSum, long modelSum, string seed)
    {
        if (baselineSum <= 0)
        {
            return (null, null, null);
        }

        var interval = Bootstrap.Interval(users.Select(u => ((double)u.AbsErr, (double)baseline(u))).ToList(), seed);
        return (Pct(1 - ((double)modelSum / baselineSum)), interval is null ? null : Pct(1 - interval.Value.High), interval is null ? null : Pct(1 - interval.Value.Low));
    }

    /// <summary>Thứ tự in: chế độ, kịch bản (<see cref="ScenarioCodes.SortKey"/>), nhóm, hồ sơ ("all" trước), tầm, tuổi, ngân sách.</summary>
    public static string Order(string mode, string scenario, string cohort, string persona, int horizon, string age, string budget)
        => $"{mode}|{ScenarioCodes.SortKey(scenario)}|{CohortRank(cohort)}|{(persona == MetricsBook.AllPersonas ? "0" : persona)}|{horizon:D3}|"
           + $"{(age is CohortNames.AllAges or CohortNames.NoAge ? "000" : int.Parse(age, System.Globalization.CultureInfo.InvariantCulture).ToString("D3", System.Globalization.CultureInfo.InvariantCulture))}|"
           + $"{(budget == CohortNames.AllBudgets ? "0" : budget)}";

    private static int CohortRank(string cohort) => cohort switch
    {
        CohortNames.All => 0,
        CohortNames.Short => 1,
        _ => 2,
    };

    private static void Add<TKey>(Dictionary<TKey, List<PerUserCell>> groups, TKey key, PerUserCell cell)
        where TKey : notnull
    {
        if (!groups.TryGetValue(key, out var list))
        {
            groups[key] = list = [];
        }

        list.Add(cell);
    }

    private static long Mean(long sum, long n) => n == 0 ? 0 : (long)Math.Round((double)sum / n, MidpointRounding.AwayFromZero);

    private static double Pct(double fraction) => Math.Round(fraction * 100, 1, MidpointRounding.AwayFromZero);
}
