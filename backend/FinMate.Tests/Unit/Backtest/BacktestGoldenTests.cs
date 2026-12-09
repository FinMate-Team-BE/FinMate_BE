using System.Security.Cryptography;
using System.Text;
using FinMate.Application.Forecasting;
using FinMate.Backtest;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Evaluation;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>
/// Phase 113 (đặc tả 2.0 §14): năm CSV của bộ sinh v1.2 không được đổi một byte khi harness có thêm khảo sát, liên kết trả và K10–K14.
/// Băm lấy trên `main` @ 1b2d2ea7, trước khi Phase 113 sửa dòng code nào của harness.
/// </summary>
public class BacktestGoldenTests
{
    internal static readonly RunOptions Tiny = RunOptions.Default with { SeedsPerPersona = 1, StepDays = 45 };

    internal static readonly string[] V12Files = ["balance.csv", "band.csv", "effects.csv", "flexible.csv", "income.csv"];

    private const string TinyV12Sha256 = "71fc232c9bb8879dd37cc71f9546df69f9cfd73d087587d41003bc934bf9049f";

    [Fact]
    public void TheDefaultRun_WritesTheV12CsvsByteForByte()
        => Hash(Program.Produce(Tiny).Csv).Should().Be(TinyV12Sha256);

    [Fact]
    public void TheExtendedRun_WithoutTheNewScenarioRows_WritesTheSameV12Csvs()
    {
        var run = Program.Produce(Tiny with { Scenarios = ScenarioCodes.All }).Csv;
        var filtered = V12Files.ToDictionary(f => f, f => WithoutNewScenarios(run[f]));

        run["balance.csv"].Should().Contain(",K10,").And.Contain(",K14,");
        Hash(filtered).Should().Be(TinyV12Sha256);
    }

    [Fact]
    public void V6_OnTheOldScenarios_WritesTheSameCsvsAsV3_ExceptTheMethodName()
    {
        var v6 = Tiny with { Settings = Tiny.Settings with { Method = ForecastMethods.MeanDowIncomeSumBandSurveyLinked } };

        Hash(Program.Produce(v6 with { Scenarios = OldWithoutK6 }).Csv)
            .Should().Be(Hash(Program.Produce(Tiny with { Scenarios = OldWithoutK6 }).Csv));
    }

    private static readonly IReadOnlyList<string> OldWithoutK6 = ScenarioCodes.Tier1.Where(s => s != ScenarioCodes.K6).ToList();

    private static readonly HashSet<string> NewScenarios = [ScenarioCodes.K10, ScenarioCodes.K11, ScenarioCodes.K12, ScenarioCodes.K13, ScenarioCodes.K14];

    internal static string WithoutNewScenarios(string csv)
        => string.Concat(csv.Split('\n').Select((line, i) => (line, i)).Where(x => !x.line.Split(',').Any(NewScenarios.Contains))
            .Select(x => x.line + "\n")).TrimEnd('\n') + (csv.EndsWith('\n') ? "\n" : string.Empty);

    internal static string Hash(IReadOnlyDictionary<string, string> csv)
    {
        var text = new StringBuilder();
        foreach (var name in V12Files)
        {
            text.Append(name).Append('\n').Append(csv[name]);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
