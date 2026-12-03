using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Architecture;

/// <summary>
/// Review 2026-12-01: khoá sự kiện ngân hàng và mốc số dư ngân hàng chỉ được ghi / đọc ở một chỗ. Một đường mới gán <c>NotificationLogId</c> mà không
/// ghi khoá, hay tự so <c>BankBalanceAsOf</c>, làm lỗi cộng/trừ hai lần quay lại lặng lẽ.
/// </summary>
public class BankEventUsageTests
{
    private static string BackendRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "FinMate.Application")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy thư mục backend.");
    }

    private static IEnumerable<(string Path, string Text)> ProductionFiles()
    {
        var root = BackendRoot();
        return new[] { "FinMate.Domain", "FinMate.Application", "FinMate.Infrastructure", "FinMate.API" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Contains("/obj/") && !path.Contains("/bin/") && !path.Contains("/Migrations/"))
            .Select(path => (path, File.ReadAllText(Path.Combine(root, path))));
    }

    /// <summary><c>AiResult.NotificationLogId</c> là khoá ngoại của bảng kết quả AI, không phải của giao dịch.</summary>
    private static readonly Regex AiResultBlocks = new(@"new AiResult\s*\{[^}]*\}", RegexOptions.Singleline);

    [Fact]
    public void OnlyBankEvent_AssignsTheNotificationLogOrTheEventKey()
    {
        var assignment = new Regex(@"\b(NotificationLogId|BankTransactedAt|BankReceivedAt|BankPackageName)\s*=(?!=)");
        var offenders = ProductionFiles()
            .Where(f => f.Path != "FinMate.Application/Transactions/BankEvent.cs")
            .Where(f => assignment.IsMatch(AiResultBlocks.Replace(f.Text, string.Empty)))
            .Select(f => f.Path)
            .ToList();

        offenders.Should().BeEmpty("log thông báo và khoá sự kiện chỉ được gán qua BankEvent");
    }

    [Fact]
    public void OnlyCoversAndAdopt_TouchTheBankAnchor()
    {
        var allowed = new[]
        {
            "FinMate.Domain/Entities/FinancialAccount.cs",   // Covers / Adopt / ClearBankAnchor
            "FinMate.Infrastructure/Persistence/Configurations/FinancialAccountConfiguration.cs",
        };
        var offenders = ProductionFiles()
            .Where(f => !allowed.Contains(f.Path))
            .Where(f => Regex.IsMatch(f.Text, @"\bBankBalance(AsOf|ReceivedAt|TransactionId)\b"))
            .Select(f => f.Path)
            .ToList();

        offenders.Should().BeEmpty("mốc số dư ngân hàng chỉ được đọc / ghi qua FinancialAccount.Covers / Adopt / ClearBankAnchor");
    }
}
