using System.Diagnostics;
using System.Globalization;
using FinMate.Application.Forecasting;
using FinMate.Backtest.Evaluation;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Reporting;

namespace FinMate.Backtest;

/// <summary>
/// Backtest dự báo (Phase 96). <c>dotnet run --project FinMate.Backtest -c Release -- [--out DIR] [--seed N] [--seeds N] [--step N] [--quick]</c>.
/// Phase 113: <c>--method v3|v6</c>, <c>--scenarios K0,K6|tier1|all</c>, <c>--survey-bias B --survey-sigma S --survey-map-factor F --manual-link-p P</c>. Ghi <c>DIR/forecast-backtest.md</c> và <c>DIR/forecast-backtest/*.csv</c>. Phase 97: <c>--compare-runs ROOT [--notes FILE] --out FILE</c> so bốn lượt chạy đã có. Phase 113: <c>--compare-pair BASE CAND --out FILE</c> so cặp hai lượt (đặc tả 2.0 §13). Chỉ in tiến độ, không in số tiền (D21).
/// </summary>
public static class Program
{
    public const string ReportName = "forecast-backtest";

    public static int Main(string[] args)
    {
        try
        {
            var (options, outDir) = Parse(args);
            var watch = Stopwatch.StartNew();
            if (OptionValue(args, "--compare-runs") is { } root)
            {
                var target = OptionValue(args, "--out") ?? throw new ArgumentException("--compare-runs cần --out FILE");
                File.WriteAllText(target, Comparison.CompareRuns.Run(root, OptionValue(args, "--notes")));
                Console.Error.WriteLine($"So sánh xong: {target}");
                return 0;
            }

            if (OptionIndex(args, "--compare-pair") is { } at)
            {
                var target = OptionValue(args, "--out") ?? throw new ArgumentException("--compare-pair cần --out FILE");
                var (baseDir, candDir) = (Value(args, at + 1), Value(args, at + 2));
                File.WriteAllText(target, Comparison.ComparePair.Run(Comparison.PairRun.Load(baseDir), Comparison.PairRun.Load(candDir)));
                Console.Error.WriteLine($"So cặp xong: {target}");
                return 0;
            }

            if (DiagnosePath(args) is { } diagnose)
            {
                File.WriteAllText(diagnose, Diagnostics.Diagnosis.Run(options, line => Console.Error.WriteLine(line)));
                Console.Error.WriteLine($"Chẩn đoán xong trong {watch.Elapsed.TotalSeconds:0.0} s: {diagnose}");
                return 0;
            }

            var (markdown, csv) = Produce(options, line => Console.Error.WriteLine(line));
            Write(outDir, markdown, csv);
            Console.Error.WriteLine($"Xong trong {watch.Elapsed.TotalSeconds:0.0} s. Báo cáo: {Path.Combine(outDir, ReportName + ".md")}");
            return 0;
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"Tham số sai: {ex.Message}");
            return 2;
        }
    }

    /// <summary>Chạy toàn bộ và trả nội dung báo cáo (không ghi đĩa), để test so từng byte.</summary>
    public static (string Markdown, IReadOnlyDictionary<string, string> Csv) Produce(RunOptions options, Action<string>? progress = null)
    {
        var rows = BacktestRunner.Run(options, progress);
        var metrics = MetricsBook.Compute(rows);
        var worlds = options.Personas.Count * options.SeedsPerPersona * options.Scenarios.Sum(s => s == ScenarioCodes.K10 ? ScenarioCodes.K10Worlds : 1);
        var info = RunInfoFactory.Create(options, worlds, rows.Count);
        return (ReportWriter.Markdown(info, metrics), ReportWriter.Csv(metrics));
    }

    public static (RunOptions Options, string OutDir) Parse(IReadOnlyList<string> args)
    {
        var options = RunOptions.Default;
        var outDir = Path.Combine("..", "docs", "evaluation");
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--out": outDir = Value(args, ++i); break;
                case "--seed": options = options with { RootSeed = ulong.Parse(Value(args, ++i), CultureInfo.InvariantCulture) }; break;
                case "--seeds": options = options with { SeedsPerPersona = Positive(Value(args, ++i)) }; break;
                case "--step": options = options with { StepDays = Positive(Value(args, ++i)) }; break;
                case "--quick": options = options with { SeedsPerPersona = 2, StepDays = 7 }; break;
                case "--method": options = options with { Settings = options.Settings with { Method = MethodName(Value(args, ++i)) } }; break;
                case "--scenarios": options = options with { Scenarios = ScenarioList(Value(args, ++i)) }; break;
                case "--survey-bias": options = options with { Survey = options.Survey with { Bias = Number(Value(args, ++i)) } }; break;
                case "--survey-sigma": options = options with { Survey = options.Survey with { Sigma = NonNegative(Value(args, ++i)) } }; break;
                case "--manual-link-p": options = options with { ManualLinkP = Probability(Value(args, ++i)) }; break;
                case "--survey-map-factor": options = options with { Survey = options.Survey with { MapFactor = NonNegative(Value(args, ++i)) } }; break;
                case "--diagnose": _ = Value(args, ++i); break;   // chẩn đoán sau tầng 1; không ghi báo cáo backtest
                case "--compare-runs": _ = Value(args, ++i); break;   // Phase 97: so bốn lượt chạy đã có, --out là tệp Markdown
                case "--notes": _ = Value(args, ++i); break;
                case "--compare-pair": _ = Value(args, ++i); _ = Value(args, ++i); break;   // Phase 113: so cặp hai lượt đã có, --out là tệp Markdown
                default: throw new ArgumentException($"không hiểu '{args[i]}'");
            }
        }

        return (options, outDir);
    }

    /// <summary><c>--diagnose FILE</c>: chạy chẩn đoán (Phase 96, sau tầng 1) và ghi Markdown vào FILE thay cho báo cáo backtest.</summary>
    public static string? DiagnosePath(IReadOnlyList<string> args) => OptionValue(args, "--diagnose");

    /// <summary>Giá trị sau <paramref name="name"/>; null nếu không có.</summary>
    private static int? OptionIndex(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == name)
            {
                return i;
            }
        }

        return null;
    }

    public static string? OptionValue(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static void Write(string outDir, string markdown, IReadOnlyDictionary<string, string> csv)
    {
        var csvDir = Path.Combine(outDir, ReportName);
        Directory.CreateDirectory(csvDir);
        File.WriteAllText(Path.Combine(outDir, ReportName + ".md"), markdown);
        foreach (var (name, content) in csv)
        {
            File.WriteAllText(Path.Combine(csvDir, name), content);
        }
    }

    private static string Value(IReadOnlyList<string> args, int i) => i < args.Count ? args[i] : throw new ArgumentException($"thiếu giá trị sau {args[i - 1]}");

    /// <summary>Phase 113: <c>v3</c>, <c>v6</c> hoặc tên đầy đủ; chỉ những phương pháp admin chọn được (<see cref="ForecastMethods.Selectable"/>).</summary>
    private static string MethodName(string text)
    {
        var name = text switch
        {
            "v3" => ForecastMethods.MeanDowIncomeSumBand,
            "v6" => ForecastMethods.MeanDowIncomeSumBandSurveyLinked,
            _ => text,
        };
        return ForecastMethods.Selectable.Contains(name)
            ? name
            : throw new ArgumentException($"'{text}' không phải phương pháp chọn được ({string.Join(", ", ForecastMethods.Selectable)})");
    }

    /// <summary>Phase 113: mã kịch bản cách nhau bằng dấu phẩy, hoặc <c>tier1</c> / <c>all</c>.</summary>
    private static IReadOnlyList<string> ScenarioList(string text)
    {
        if (text == "tier1")
        {
            return ScenarioCodes.Tier1;
        }

        if (text == "all")
        {
            return ScenarioCodes.All;
        }

        var codes = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (codes.Length == 0 || codes.Distinct().Count() != codes.Length || codes.Any(c => !ScenarioCodes.All.Contains(c)))
        {
            throw new ArgumentException($"'{text}' phải là các mã khác nhau trong {string.Join(", ", ScenarioCodes.All)}");
        }

        return codes;
    }

    private static double Number(string text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : throw new ArgumentException($"'{text}' phải là số");

    private static double NonNegative(string text) => Number(text) is >= 0 and var n ? n : throw new ArgumentException($"'{text}' không được âm");

    private static double Probability(string text) => Number(text) is >= 0 and <= 1 and var n ? n : throw new ArgumentException($"'{text}' phải trong [0, 1]");

    private static int Positive(string text)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : throw new ArgumentException($"'{text}' phải là số nguyên dương");
}
