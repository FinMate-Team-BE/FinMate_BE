using FinMate.Application.Forecasting;
using FinMate.Backtest;
using FinMate.Backtest.Comparison;
using FinMate.Backtest.Evaluation;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Reporting;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113 (đặc tả 2.0 §12–13): so cặp hai lượt chạy từ <c>peruser.csv</c>.</summary>
public class ComparePairTests
{
    private static PerUserCell Cell(int user, long abs, long n = 10, string scenario = ScenarioCodes.K10, string cohort = CohortNames.Short, int h = 14, long scale = 1_000_000)
        => new(Modes.Oracle, scenario, cohort, Persona.Student, h, "7", CohortNames.NoBudget, user, n, abs, -abs / 2, 2 * abs, 3 * abs, scale, n / 2);

    [Fact]
    public void Measure_IsTheRatioOfSummedErrorsMinusOne_WithAPersonBootstrap()
    {
        var baseline = Enumerable.Range(0, 30).Select(u => Cell(u, 1_000_000 + (u * 10_000))).ToList();
        var candidate = baseline.Select(c => c with { AbsErr = c.AbsErr * 9 / 10 }).ToList();

        var cell = ComparePair.Measure(ComparePair.Join(baseline, candidate), "t");

        cell.Pairs.Should().Be(300);
        cell.Users.Should().Be(30);
        cell.DeltaPct.Should().BeApproximately(-10, 1e-9);
        cell.DeltaLow.Should().BeApproximately(-10, 1e-9);
        cell.DeltaHigh.Should().BeApproximately(-10, 1e-9);
        cell.NonInferior.Should().BeTrue();
    }

    [Fact]
    public void NonInferiority_FailsOnTheUpperBound_TheBandOrTheBias()
    {
        var baseline = Enumerable.Range(0, 30).Select(u => Cell(u, 1_000_000)).ToList();
        ComparePair.Measure(ComparePair.Join(baseline, baseline.Select(c => c with { AbsErr = c.AbsErr * 102 / 100 }).ToList()), "t").NonInferior.Should().BeFalse();
        ComparePair.Measure(ComparePair.Join(baseline, baseline.Select(c => c with { Inside = c.Inside - 1 }).ToList()), "t").NonInferior
            .Should().BeFalse("trong dải giảm 10 điểm");
        ComparePair.Measure(ComparePair.Join(baseline, baseline.Select(c => c with { Err = c.Err - 200_000 }).ToList()), "t").NonInferior
            .Should().BeFalse("thiên lệch tăng 2% quy mô");
        ComparePair.Measure(ComparePair.Join(baseline, baseline), "t").NonInferior.Should().BeTrue();
    }

    [Fact]
    public void Join_RefusesRunsThatDoNotShareOriginsOrActuals()
    {
        var baseline = Enumerable.Range(0, 3).Select(u => Cell(u, 100)).ToList();

        FluentActions.Invoking(() => ComparePair.Join(baseline, baseline.Take(2).ToList())).Should().Throw<InvalidDataException>();
        FluentActions.Invoking(() => ComparePair.Join(baseline, baseline.Select(c => c with { N = c.N + 1 }).ToList())).Should().Throw<InvalidDataException>();
        FluentActions.Invoking(() => ComparePair.Join(baseline, baseline.Select(c => c with { Scale = c.Scale + 1 }).ToList())).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Run_OnTwoRealRuns_WritesEveryCriterion_AndTheSameModelPassesAgainstItself()
    {
        var options = BacktestGoldenTests.Tiny with { Scenarios = [ScenarioCodes.K0, ScenarioCodes.K6, ScenarioCodes.K10, ScenarioCodes.K14] };
        var v3 = Load("v3", Program.Produce(options));
        var v6 = Load("v6", Program.Produce(options with { Settings = options.Settings with { Method = ForecastMethods.MeanDowIncomeSumBandSurveyLinked } }));

        var self = ComparePair.Run(v3, v3);
        self.Should().Contain("| C1 — đủ lịch sử, không kém hơn ở mọi ô đủ mẫu | đạt |").And.Contain("## C4").And.Contain("## K14").And.Contain("Kịch bản: K0, K6, K10, K14");
        var pair = ComparePair.Run(v3, v6);
        pair.Should().StartWith($"# So cặp `{ForecastMethods.MeanDowIncomeSumBandSurveyLinked}` (v6) với `{ForecastMethods.MeanDowIncomeSumBand}` (v3)");
        pair.Should().Contain("## C2").And.Contain("## C3").And.Contain("C3 — thiếu lịch sử, K6").And.Contain("C3 — thiếu lịch sử, K10");
        ComparePair.Run(v3, v6).Should().Be(pair, "tất định");
    }

    [Fact]
    public void Run_LimitsTheBaseToTheCandidatesScenarios()
    {
        var all = Load("v3", Program.Produce(BacktestGoldenTests.Tiny with { Scenarios = [ScenarioCodes.K0, ScenarioCodes.K6] }));
        var k6 = Load("s1", Program.Produce(BacktestGoldenTests.Tiny with { Scenarios = [ScenarioCodes.K6], Survey = new SurveyOptions(-0.25, 0.5, 1) }));

        ComparePair.Run(all, k6).Should().Contain("Kịch bản so: K6.");
    }

    [Fact]
    public void Load_ReadsWhatTheRunWrote()
    {
        var dir = Directory.CreateTempSubdirectory("pair").FullName;
        try
        {
            var (markdown, csv) = Program.Produce(BacktestGoldenTests.Tiny with { Scenarios = [ScenarioCodes.K12], ManualLinkP = 0 });
            File.WriteAllText(Path.Combine(dir, Program.ReportName + ".md"), markdown);
            Directory.CreateDirectory(Path.Combine(dir, Program.ReportName));
            File.WriteAllText(Path.Combine(dir, Program.ReportName, "peruser.csv"), csv["peruser.csv"]);

            var run = PairRun.Load(dir);
            run.Method.Should().Be(ForecastMethods.MeanDowIncomeSumBand);
            run.Cells.Should().Equal(PairRun.Parse(csv["peruser.csv"]));
            run.Parameters.Should().Contain(p => p.Contains("p = 0,00"));
            run.Parameters.Should().ContainSingle(p => p.StartsWith("| Kịch bản |", StringComparison.Ordinal)).Which.Should().Be("| Kịch bản | K12 |");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static PairRun Load(string name, (string Markdown, IReadOnlyDictionary<string, string> Csv) run)
    {
        var first = run.Markdown.Split('\n')[0];
        var method = first[(first.IndexOf('`') + 1)..first.LastIndexOf('`')];
        var parameters = run.Markdown.Split('\n').Where(l => l.StartsWith("| Kịch bản |", StringComparison.Ordinal)).ToList();
        run.Csv["peruser.csv"].Should().StartWith(ReportWriter.PerUserHeader);
        return new PairRun(name, method, parameters, PairRun.Parse(run.Csv["peruser.csv"]));
    }
}
