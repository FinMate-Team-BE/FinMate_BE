using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Forecasting;
using FinMate.Backtest.Evaluation;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Simulation;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113 (đặc tả 2.0 §13): nhóm thiếu / đủ lịch sử do harness đếm, tổng theo người, bảng nhóm.</summary>
public class CohortTests
{
    private static readonly RunOptions Small = BacktestGoldenTests.Tiny with
    {
        Personas = [Persona.StableWorker, Persona.Student], SeedsPerPersona = 2, Scenarios = [ScenarioCodes.K0, ScenarioCodes.K6, ScenarioCodes.K10],
    };

    [Theory]
    [InlineData(Persona.Freelancer, 3, ScenarioCodes.K6)]
    [InlineData(Persona.Family, 5, ScenarioCodes.K10)]
    [InlineData(Persona.SmallTrader, 1, ScenarioCodes.K10)]
    public void ShortHistory_IsExactlyWhereTheEngineHasNoHistoryBaseline(string persona, int seed, string scenario)
    {
        var settings = new ForecastSettings();
        var rules = ForecastRules.From(settings);
        foreach (var variant in new[] { 0, 6 })
        {
            var world = WorldBuilder.Build(persona, seed, scenario, variant: variant);
            var harness = new ForecastHarness(world, settings);
            var counted = world.Accounts.Where(a => a.IncludeInForecast).Select(a => a.Id).ToHashSet();
            var seen = new HashSet<bool>();
            for (var origin = world.FirstDay; origin <= world.FirstDay.AddDays(75) && origin <= GeneratorSpec.EvaluationEnd; origin = origin.AddDays(3))
            {
                var forecast = harness.ForecastAt(origin, 30);
                var isShort = BacktestRunner.ActiveDays(harness.View, counted, origin, rules) < rules.MinHistoryDays;
                isShort.Should().Be(forecast.Basis != "history", $"mốc {origin}");
                seen.Add(isShort);
            }

            seen.Should().BeEquivalentTo([true, false], "phép thử phải đi qua ranh giới 30 ngày");
        }
    }

    [Fact]
    public void Rows_CarryCohortAndBudget_AndOldScenariosAreAlwaysFullHistory()
    {
        var rows = BacktestRunner.Run(Small);

        rows.Where(r => r.Scenario == ScenarioCodes.K0).Should().OnlyContain(r => !r.ShortHistory && r.Age == null && r.Variant == 0);
        rows.Where(r => r.Scenario == ScenarioCodes.K10).Select(r => r.Age).Distinct().Should().BeSubsetOf(ScenarioCodes.K10Ages.Select(a => (int?)a));
        rows.Where(r => r.Scenario == ScenarioCodes.K10 && r.Age == 0).Should().OnlyContain(r => r.ShortHistory);
        rows.Where(r => r.Scenario == ScenarioCodes.K10 && r.Age == 60).Should().Contain(r => !r.ShortHistory);
        rows.Select(r => r.Variant).Distinct().Should().HaveCount(ScenarioCodes.K10Worlds);
        rows.GroupBy(r => r.User).Should().OnlyContain(g => g.Select(r => r.HasBudget).Distinct().Count() == 1);
    }

    [Fact]
    public void PerUserCells_AddUpToTheRows()
    {
        var rows = BacktestRunner.Run(Small);
        var cells = Cohorts.PerUser(rows);

        cells.Sum(c => c.N).Should().Be(rows.Count);
        cells.Sum(c => c.AbsErr).Should().Be(rows.Sum(r => Math.Abs(r.Expected - r.Actual)));
        cells.Sum(c => c.Err).Should().Be(rows.Sum(r => r.Expected - r.Actual));
        cells.Sum(c => c.AbsHold).Should().Be(rows.Sum(r => Math.Abs(r.Start - r.Actual)));
        cells.Sum(c => c.AbsB0).Should().Be(rows.Sum(r => Math.Abs(r.RecurringOnly - r.Actual)));
        cells.Sum(c => c.Inside).Should().Be(rows.Count(r => r.InsideBand));
        cells.Where(c => c.Scenario != ScenarioCodes.K10).Should().OnlyContain(c => c.Age == CohortNames.NoAge);
    }

    [Fact]
    public void CohortTable_SplitsAndPoolsConsistently()
    {
        var metrics = MetricsBook.Compute(BacktestRunner.Run(Small));
        var c = metrics.Cohort.Where(x => x.Persona == MetricsBook.AllPersonas && x.Age == CohortNames.AllAges && x.Budget == CohortNames.AllBudgets).ToList();

        foreach (var g in c.GroupBy(x => (x.Scenario, x.Horizon)))
        {
            g.Single(x => x.Cohort == CohortNames.All).N.Should().Be(g.Where(x => x.Cohort != CohortNames.All).Sum(x => x.N));
        }

        var k10 = metrics.Cohort.Where(x => x.Scenario == ScenarioCodes.K10 && x.Age != CohortNames.AllAges && x.Budget == CohortNames.AllBudgets).ToList();
        k10.Select(x => x.Age).Distinct().Should().BeEquivalentTo(ScenarioCodes.K10Ages.Select(a => a.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        metrics.Cohort.Where(x => x.Scenario != ScenarioCodes.K10).Should().OnlyContain(x => x.Age == CohortNames.AllAges && x.Budget == CohortNames.AllBudgets);
        metrics.Cohort.Select(x => x.Scenario).Distinct().Should().Equal(ScenarioCodes.K0, ScenarioCodes.K6, ScenarioCodes.K10);
    }

    [Fact]
    public void OnK6_V6DiffersFromV3_OnlyAtShortHistoryOriginsWithoutBudgets()
    {
        var options = BacktestGoldenTests.Tiny with { SeedsPerPersona = 4, StepDays = 5, Scenarios = [ScenarioCodes.K6] };
        var v3 = BacktestRunner.Run(options);
        var v6 = BacktestRunner.Run(options with { Settings = options.Settings with { Method = ForecastMethods.MeanDowIncomeSumBandSurveyLinked } });

        v6.Should().HaveCount(v3.Count);
        var changed = v3.Zip(v6).Where(p => p.First != p.Second).ToList();
        changed.Should().NotBeEmpty("khảo sát phải có tác dụng ở ít nhất một mốc thiếu lịch sử, không ngân sách");
        changed.Should().OnlyContain(p => p.First.ShortHistory && !p.First.HasBudget);
    }
}
