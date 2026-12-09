using System.Globalization;
using System.Text;
using FinMate.Backtest.Evaluation;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Reporting;

namespace FinMate.Backtest.Comparison;

/// <summary>Một lượt chạy đã ghi ra đĩa, đọc lại cho <see cref="ComparePair"/>: phương pháp, vài dòng tham số của báo cáo, và <c>peruser.csv</c>.</summary>
public sealed record PairRun(string Name, string Method, IReadOnlyList<string> Parameters, IReadOnlyList<PerUserCell> Cells)
{
    private static readonly string[] ParameterRows = ["| Commit", "| Đặc tả bộ sinh", "| Hạt gốc", "| Người gốc", "| Kịch bản |", "| Khảo sát giả", "| Liên kết trả"];

    /// <param name="dir">Thư mục <c>--out</c> của lượt chạy (chứa <c>forecast-backtest.md</c> và <c>forecast-backtest/peruser.csv</c>).</param>
    public static PairRun Load(string dir)
    {
        var report = Path.Combine(dir, Program.ReportName + ".md");
        var lines = File.ReadAllLines(report);
        var tick = lines[0].IndexOf('`');
        var method = tick >= 0 && lines[0].IndexOf('`', tick + 1) is var end and > 0 ? lines[0][(tick + 1)..end] : throw new InvalidDataException($"{report}: thiếu tên phương pháp");
        var parameters = ReproductionTable(lines).Where(l => ParameterRows.Any(p => l.StartsWith(p, StringComparison.Ordinal))).ToList();
        return new PairRun(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), method, parameters, Parse(File.ReadAllText(Path.Combine(dir, Program.ReportName, "peruser.csv"))));
    }

    /// <summary>Chỉ bảng "Tái lập" của báo cáo: các bảng khác có cột "Kịch bản" trùng tiền tố.</summary>
    public static IEnumerable<string> ReproductionTable(IReadOnlyList<string> lines)
        => lines.SkipWhile(l => l != "## Tái lập").Skip(1).SkipWhile(l => !l.StartsWith('|')).TakeWhile(l => l.StartsWith('|'));

    public static IReadOnlyList<PerUserCell> Parse(string csv)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0] != ReportWriter.PerUserHeader)
        {
            throw new InvalidDataException("peruser.csv: đầu cột không khớp");
        }

        return lines.Skip(1).Select(l => l.Split(',')).Select(f => new PerUserCell(
            f[0], f[1], f[2], f[3], Int(f[4]), f[5], f[6], Int(f[7]), Long(f[8]), Long(f[9]), Long(f[10]), Long(f[11]), Long(f[12]), Long(f[13]), Long(f[14]))).ToList();
    }

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    private static long Long(string s) => long.Parse(s, CultureInfo.InvariantCulture);
}

/// <summary>
/// Đặc tả 2.0 §13: so cặp mô hình gốc (v3) với mô hình ứng viên (v6) trên cùng (người, thế giới, mốc, tầm). Hiệu MAE = ΣMAE ứng viên / ΣMAE gốc − 1,
/// CI bootstrap theo người. Ngưỡng so trên số chưa làm tròn. Chỉ xét các kịch bản ứng viên đã chạy; hai lượt phải có cùng tập mốc và cùng số dư thực tế.
/// </summary>
public static class ComparePair
{
    public const int MinPairs = 20;
    public const double NonInferiorityPct = 1.0;
    public const double CoveragePoints = 2.0;
    public const double BiasScalePct = 1.0;
    public const double PersonaShortPct = 5.0;

    private static readonly int[] Horizons = [7, 14, 30];
    private static readonly string[] NewScenarios = [ScenarioCodes.K10, ScenarioCodes.K11, ScenarioCodes.K12, ScenarioCodes.K13, ScenarioCodes.K14];
    private static readonly string[] ShortScenarios = [ScenarioCodes.K6, ScenarioCodes.K10];

    /// <summary>Kết quả so một ô. <see cref="DeltaPct"/>, CI, độ lệch dải và thiên lệch theo %; null khi mẫu số bằng 0.</summary>
    public sealed record Cell(
        long Pairs, int Users, long MaeBase, long MaeCand, double? DeltaPct, double? DeltaLow, double? DeltaHigh, double CoverageBase, double CoverageCand,
        long BiasBase, long BiasCand, long Scale)
    {
        public bool Enough => Pairs >= MinPairs;

        public double CoverageShift => CoverageCand - CoverageBase;

        /// <summary>(|thiên lệch ứng viên| − |thiên lệch gốc|) / quy mô, %.</summary>
        public double? BiasGrowthPct => Scale > 0 ? 100.0 * (Math.Abs((double)BiasCand) - Math.Abs((double)BiasBase)) / Scale : null;

        public bool NonInferior => DeltaHigh is { } h && h <= NonInferiorityPct && Math.Abs(CoverageShift) <= CoveragePoints && (BiasGrowthPct ?? 0) <= BiasScalePct;
    }

    public static string Run(PairRun baseline, PairRun candidate)
    {
        var scenarios = candidate.Cells.Select(c => c.Scenario).Distinct().OrderBy(ScenarioCodes.SortKey, StringComparer.Ordinal).ToList();
        var pairs = Join(baseline.Cells.Where(c => scenarios.Contains(c.Scenario)).ToList(), candidate.Cells);
        var md = new StringBuilder();
        md.Append($"# So cặp `{candidate.Method}` ({candidate.Name}) với `{baseline.Method}` ({baseline.Name})\n\n");
        md.Append("> Tệp do `FinMate.Backtest --compare-pair` sinh ra, không sửa tay. Tiêu chí ở `docs/evaluation/forecast-backtest-generator-spec.md` §13, chốt trước khi chạy.\n");
        md.Append($"> Hiệu MAE = ΣMAE ứng viên / ΣMAE gốc − 1 trên cùng (người, thế giới, mốc, tầm); âm là ứng viên tốt hơn. CI 95% bootstrap theo người gốc. Ô dưới {MinPairs} cặp: chưa đủ mẫu.\n\n");
        md.Append("| Lượt | Tham số |\n|---|---|\n");
        foreach (var (run, label) in new[] { (baseline, "gốc"), (candidate, "ứng viên") })
        {
            md.Append($"| {label}: {run.Name} | {string.Join("<br>", run.Parameters.Select(p => p.Trim('|', ' ').Replace(" | ", ": ", StringComparison.Ordinal)))} |\n");
        }

        md.Append($"\nKịch bản so: {string.Join(", ", scenarios)}. Cặp khớp: {pairs.Sum(p => p.Cand.N)} (người × thế giới × mốc × tầm); số dư thực tế và tập mốc giống hệt ở cả hai lượt.\n\n");

        var c1 = C1(md, pairs, scenarios);
        C2(md, pairs, scenarios);
        var c3 = C3(md, pairs, scenarios);
        C4(md, pairs, scenarios);
        K14(md, pairs, scenarios);
        md.Append("## Kết luận theo tiêu chí\n\n| Tiêu chí | Kết quả |\n|---|---|\n");
        md.Append($"| C1 — đủ lịch sử, không kém hơn ở mọi ô đủ mẫu | {c1} |\n");
        foreach (var (scenario, verdict) in c3)
        {
            md.Append($"| C3 — thiếu lịch sử, {scenario} | {verdict} |\n");
        }

        var overall = c1 == Pass && c3.Count == ShortScenarios.Length && c3.All(v => v.Verdict == Pass) ? "**đạt**"
            : c1 == NotRun || c3.Count < ShortScenarios.Length ? "không xét (lượt này không chạy đủ kịch bản)" : "**không đạt**";
        md.Append($"| v6 đạt trên tập này (C1 và C3 cho cả K6, K10) | {overall} |\n");
        return md.ToString();
    }

    private const string Pass = "đạt";
    private const string Fail = "không đạt";
    private const string NotRun = "không xét";

    /// <summary>Ghép hai lượt theo ô nhỏ nhất; khác tập ô, số mốc hoặc quy mô thì dừng (đặc tả §12).</summary>
    public static IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> Join(IReadOnlyList<PerUserCell> baseline, IReadOnlyList<PerUserCell> candidate)
    {
        static (string, string, string, string, int, string, string, int) Key(PerUserCell c) => (c.Mode, c.Scenario, c.Cohort, c.Persona, c.Horizon, c.Age, c.Budget, c.User);
        var byKey = baseline.ToDictionary(Key);
        if (byKey.Count != candidate.Count)
        {
            throw new InvalidDataException($"Hai lượt không cùng tập ô: gốc {byKey.Count}, ứng viên {candidate.Count}");
        }

        var pairs = new List<(PerUserCell, PerUserCell)>();
        foreach (var c in candidate)
        {
            if (!byKey.TryGetValue(Key(c), out var b) || b.N != c.N || b.Scale != c.Scale)
            {
                throw new InvalidDataException($"Hai lượt không cùng tập mốc hoặc số dư thực tế ở {Key(c)}");
            }

            pairs.Add((b, c));
        }

        return pairs;
    }

    public static Cell Measure(IEnumerable<(PerUserCell Base, PerUserCell Cand)> pairs, string seed)
    {
        var byUser = pairs.GroupBy(p => p.Cand.User).OrderBy(g => g.Key)
            .Select(g => (Base: PerUserCell.Sum(g.First().Base, g.Select(p => p.Base)), Cand: PerUserCell.Sum(g.First().Cand, g.Select(p => p.Cand))))
            .ToList();
        long n = byUser.Sum(u => u.Cand.N), absBase = byUser.Sum(u => u.Base.AbsErr), absCand = byUser.Sum(u => u.Cand.AbsErr);
        long errBase = byUser.Sum(u => u.Base.Err), errCand = byUser.Sum(u => u.Cand.Err), scale = byUser.Sum(u => u.Cand.Scale);
        var interval = Bootstrap.Interval(byUser.Select(u => ((double)u.Cand.AbsErr, (double)u.Base.AbsErr)).ToList(), seed);
        return new Cell(
            n, byUser.Count, Mean(absBase, n), Mean(absCand, n), absBase > 0 ? 100.0 * ((double)absCand / absBase - 1) : null,
            interval is null ? null : 100.0 * (interval.Value.Low - 1), interval is null ? null : 100.0 * (interval.Value.High - 1),
            n == 0 ? 0 : 100.0 * byUser.Sum(u => u.Base.Inside) / n, n == 0 ? 0 : 100.0 * byUser.Sum(u => u.Cand.Inside) / n,
            Mean(errBase, n), Mean(errCand, n), Mean(scale, n));
    }

    private static string C1(StringBuilder md, IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> pairs, IReadOnlyList<string> scenarios)
    {
        md.Append("## C1 — đủ lịch sử: ứng viên không được kém hơn\n\n");
        md.Append($"Đạt khi cận trên CI của hiệu MAE ≤ +{Num(NonInferiorityPct)}%, |đổi tỉ lệ trong dải| ≤ {Num(CoveragePoints)} điểm, |thiên lệch| tăng ≤ {Num(BiasScalePct)}% quy mô.\n\n");
        md.Append("| Kịch bản | Hồ sơ | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Trong dải gốc → ứng viên | |thiên lệch| tăng / quy mô | Kết quả |\n|---|---|---|---|---|---|---|---|---|---|\n");
        var full = pairs.Where(p => p.Cand.Cohort == CohortNames.Full).ToList();
        if (full.Count == 0)
        {
            md.Append("\nKhông có mốc đủ lịch sử trong các kịch bản của lượt này.\n\n");
            return NotRun;
        }

        var failed = 0;
        var enough = 0;
        foreach (var scenario in scenarios)
        {
            foreach (var persona in Personas())
            {
                foreach (var h in Horizons)
                {
                    var subset = full.Where(p => p.Cand.Scenario == scenario && p.Cand.Horizon == h && (persona == MetricsBook.AllPersonas || p.Cand.Persona == persona)).ToList();
                    if (subset.Count == 0)
                    {
                        continue;
                    }

                    var cell = Measure(subset, $"pair|C1|{scenario}|{persona}|{h}");
                    var verdict = !cell.Enough ? Format.NotEnough : cell.NonInferior ? Pass : Fail;
                    enough += cell.Enough ? 1 : 0;
                    failed += cell.Enough && !cell.NonInferior ? 1 : 0;
                    if (persona == MetricsBook.AllPersonas || verdict == Fail)
                    {
                        md.Append($"| {scenario} | {persona} | {h} | {cell.Pairs} | {Format.Money(cell.MaeBase)} | {Format.Money(cell.MaeCand)} | {Delta(cell)} | "
                                  + $"{Num(cell.CoverageBase)}% → {Num(cell.CoverageCand)}% | {Pct(cell.BiasGrowthPct)} | {verdict} |\n");
                    }
                }
            }
        }

        md.Append($"\nBảng in mọi ô gộp hồ sơ và mọi ô từng hồ sơ không đạt. Ô đủ mẫu: {enough}; không đạt: {failed}.\n\n");
        return failed == 0 ? Pass : $"{Fail} ({failed}/{enough} ô)";
    }

    private static void C2(StringBuilder md, IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> pairs, IReadOnlyList<string> scenarios)
    {
        var present = NewScenarios.Where(scenarios.Contains).ToList();
        if (present.Count == 0)
        {
            return;
        }

        md.Append("## C2 — \"tốt hơn\" theo từng kịch bản K10–K14 (mọi mốc, gộp hồ sơ)\n\n");
        md.Append("Tầm 14 quyết định: cận trên CI < 0 → tốt hơn; ≤ +1% → không kém hơn; còn lại → kém hơn. Tầm 7 và 30 để tham khảo.\n\n");
        md.Append("| Kịch bản | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Kết luận |\n|---|---|---|---|---|---|---|\n");
        foreach (var scenario in present)
        {
            foreach (var h in Horizons)
            {
                var cell = Measure(pairs.Where(p => p.Cand.Scenario == scenario && p.Cand.Horizon == h), $"pair|C2|{scenario}|{h}");
                var verdict = !cell.Enough ? Format.NotEnough : cell.DeltaHigh < 0 ? "tốt hơn" : cell.DeltaHigh <= NonInferiorityPct ? "không kém hơn" : "kém hơn";
                md.Append($"| {scenario} | {h}{(h == 14 ? " (quyết định)" : string.Empty)} | {cell.Pairs} | {Format.Money(cell.MaeBase)} | {Format.Money(cell.MaeCand)} | {Delta(cell)} | {verdict} |\n");
            }
        }

        md.Append('\n');
    }

    private static List<(string Scenario, string Verdict)> C3(StringBuilder md, IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> pairs, IReadOnlyList<string> scenarios)
    {
        var verdicts = new List<(string, string)>();
        var present = ShortScenarios.Where(scenarios.Contains).ToList();
        if (present.Count == 0)
        {
            return verdicts;
        }

        md.Append("## C3 — thiếu lịch sử: ứng viên không kém hơn\n\n");
        md.Append($"Đạt khi, ở mọi tầm, gộp hồ sơ có cận trên CI ≤ +{Num(NonInferiorityPct)}% và không hồ sơ nào có ước lượng điểm > +{Num(PersonaShortPct)}%.\n\n");
        md.Append("| Kịch bản | Hồ sơ | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) | Kết quả ô |\n|---|---|---|---|---|---|---|---|\n");
        var shortPairs = pairs.Where(p => p.Cand.Cohort == CohortNames.Short).ToList();
        foreach (var scenario in present)
        {
            var ok = true;
            var any = false;
            foreach (var h in Horizons)
            {
                foreach (var persona in Personas())
                {
                    var subset = shortPairs.Where(p => p.Cand.Scenario == scenario && p.Cand.Horizon == h && (persona == MetricsBook.AllPersonas || p.Cand.Persona == persona)).ToList();
                    if (subset.Count == 0)
                    {
                        continue;
                    }

                    var cell = Measure(subset, $"pair|C3|{scenario}|{persona}|{h}");
                    var cellOk = persona == MetricsBook.AllPersonas ? cell.DeltaHigh is { } high && high <= NonInferiorityPct : cell.DeltaPct is not { } d || d <= PersonaShortPct;
                    any |= cell.Enough;
                    ok &= !cell.Enough || cellOk;
                    md.Append($"| {scenario} | {persona} | {h} | {cell.Pairs} | {Format.Money(cell.MaeBase)} | {Format.Money(cell.MaeCand)} | "
                              + $"{(persona == MetricsBook.AllPersonas ? Delta(cell) : Pct(cell.DeltaPct))} | {(!cell.Enough ? Format.NotEnough : cellOk ? Pass : Fail)} |\n");
                }
            }

            verdicts.Add((scenario, !any ? Format.NotEnough : ok ? Pass : Fail));
        }

        md.Append('\n');
        return verdicts;
    }

    private static void C4(StringBuilder md, IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> pairs, IReadOnlyList<string> scenarios)
    {
        if (!scenarios.Contains(ScenarioCodes.K10))
        {
            return;
        }

        md.Append("## C4 — K10 theo tuổi dữ liệu × ngân sách\n\n");
        md.Append("Tuổi 0 đọc chủ yếu theo hai cột \"tốt hơn B-hold / B0\": không ngân sách thì mô hình gốc chiếu chi linh hoạt bằng 0, nên ứng viên hơn gốc ở đó không chứng minh gì. "
                  + "Tốt hơn baseline = 1 − ΣMAE mô hình / ΣMAE baseline; cận dưới > 0 là tốt hơn, CI chứa 0 là chưa khẳng định.\n\n");
        md.Append("| Tuổi | Ngân sách | Tầm | Cặp | MAE gốc | MAE ứng viên | MAE B-hold | MAE B0 | Hiệu ứng viên/gốc (CI) | Gốc tốt hơn B-hold | Ứng viên tốt hơn B-hold | Gốc tốt hơn B0 | Ứng viên tốt hơn B0 |\n"
                  + "|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        var k10 = pairs.Where(p => p.Cand.Scenario == ScenarioCodes.K10).ToList();
        foreach (var age in ScenarioCodes.K10Ages.Select(a => a.ToString(CultureInfo.InvariantCulture)).Append(CohortNames.AllAges))
        {
            foreach (var budget in new[] { CohortNames.AllBudgets, CohortNames.WithBudget, CohortNames.NoBudget })
            {
                foreach (var h in Horizons)
                {
                    var subset = k10.Where(p => (age == CohortNames.AllAges || p.Cand.Age == age) && (budget == CohortNames.AllBudgets || p.Cand.Budget == budget) && p.Cand.Horizon == h).ToList();
                    if (subset.Count == 0)
                    {
                        continue;
                    }

                    var seed = $"pair|C4|{age}|{budget}|{h}";
                    var cell = Measure(subset, seed);
                    md.Append($"| {age} | {budget} | {h} | {cell.Pairs} | {Format.Money(cell.MaeBase)} | {Format.Money(cell.MaeCand)} | {Format.Money(Mean(subset, p => p.Base.AbsHold))} | "
                              + $"{Format.Money(Mean(subset, p => p.Base.AbsB0))} | {Delta(cell)} | {Skill(subset, p => p.Base.AbsErr, p => p.Base.AbsHold, $"{seed}|base|hold")} | "
                              + $"{Skill(subset, p => p.Cand.AbsErr, p => p.Base.AbsHold, $"{seed}|cand|hold")} | {Skill(subset, p => p.Base.AbsErr, p => p.Base.AbsB0, $"{seed}|base|b0")} | "
                              + $"{Skill(subset, p => p.Cand.AbsErr, p => p.Base.AbsB0, $"{seed}|cand|b0")} |\n");
                }
            }
        }

        md.Append('\n');
    }

    private static void K14(StringBuilder md, IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> pairs, IReadOnlyList<string> scenarios)
    {
        if (!scenarios.Contains(ScenarioCodes.K14))
        {
            return;
        }

        md.Append("## K14 — ứng viên thua gốc bao nhiêu\n\n| Nhóm | Tầm | Cặp | MAE gốc | MAE ứng viên | Hiệu MAE (CI 95%) |\n|---|---|---|---|---|---|\n");
        foreach (var cohort in new[] { CohortNames.All, CohortNames.Full, CohortNames.Short })
        {
            foreach (var h in Horizons)
            {
                var subset = pairs.Where(p => p.Cand.Scenario == ScenarioCodes.K14 && p.Cand.Horizon == h && (cohort == CohortNames.All || p.Cand.Cohort == cohort)).ToList();
                if (subset.Count == 0)
                {
                    continue;
                }

                var cell = Measure(subset, $"pair|K14|{cohort}|{h}");
                md.Append($"| {cohort} | {h} | {cell.Pairs} | {Format.Money(cell.MaeBase)} | {Format.Money(cell.MaeCand)} | {Delta(cell)} |\n");
            }
        }

        md.Append('\n');
    }

    private static string Skill(IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> subset, Func<(PerUserCell Base, PerUserCell Cand), long> model, Func<(PerUserCell Base, PerUserCell Cand), long> baseline, string seed)
    {
        var byUser = subset.GroupBy(p => p.Cand.User).OrderBy(g => g.Key).Select(g => ((double)g.Sum(model), (double)g.Sum(baseline))).ToList();
        var den = byUser.Sum(u => u.Item2);
        if (den <= 0)
        {
            return "—";
        }

        var point = 100.0 * (1 - (byUser.Sum(u => u.Item1) / den));
        var interval = Bootstrap.Interval(byUser, seed);
        var n = subset.Sum(p => p.Cand.N);
        return n < MinPairs ? Format.NotEnough : $"{Pct(point)} ({Pct(interval is null ? null : 100.0 * (1 - interval.Value.High))} – {Pct(interval is null ? null : 100.0 * (1 - interval.Value.Low))})";
    }

    private static long Mean(IReadOnlyList<(PerUserCell Base, PerUserCell Cand)> subset, Func<(PerUserCell Base, PerUserCell Cand), long> value)
        => Mean(subset.Sum(value), subset.Sum(p => p.Cand.N));

    private static IEnumerable<string> Personas() => GeneratorSpec.Personas.Prepend(MetricsBook.AllPersonas);

    private static string Delta(Cell c) => !c.Enough ? Format.NotEnough : $"{Pct(c.DeltaPct)} ({Pct(c.DeltaLow)} – {Pct(c.DeltaHigh)})";

    private static string Pct(double? v) => v is { } x ? (x >= 0 ? "+" : string.Empty) + Num(x) + "%" : "—";

    private static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');

    private static long Mean(long sum, long n) => n == 0 ? 0 : (long)Math.Round((double)sum / n, MidpointRounding.AwayFromZero);
}
