using System.Security.Cryptography;
using System.Text;
using FinMate.Backtest;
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
