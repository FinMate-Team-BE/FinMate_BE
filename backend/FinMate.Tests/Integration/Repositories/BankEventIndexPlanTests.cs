using System.Text.RegularExpressions;
using FinMate.Infrastructure.Persistence.Repositories;
using FinMate.Tests.Integration.Controllers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace FinMate.Tests.Integration.Repositories;

/// <summary>
/// Ultrareview PR #55 (F7): câu SQL thật của <c>HasConfirmedNewerAsync</c> phải tìm theo index biểu thức <c>COALESCE(bank_transacted_at,
/// transacted_at)</c> theo cả ví lẫn thời điểm, ở vế nguồn và vế đích (mỗi vế một câu). EXPLAIN với seqscan tắt, để kế hoạch không phụ thuộc cỡ bảng test.
/// </summary>
[Collection("Integration")]
public class BankEventIndexPlanTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApi _api;

    public BankEventIndexPlanTests(RefundApiFactory factory) => _api = new RefundApi(factory);

    [Theory]
    [InlineData(false, true, "ix_transactions_account_bank_event", "financial_account_id")]
    [InlineData(false, false, "ix_transactions_account_bank_event", "financial_account_id")]
    [InlineData(true, true, "ix_transactions_counter_bank_event", "counter_account_id")]
    [InlineData(true, false, "ix_transactions_counter_bank_event", "counter_account_id")]
    public async Task HasConfirmedNewer_EachLegSearchesItsIndexByWalletAndTime(bool counterLeg, bool withReceivedAt, string index, string column)
    {
        var plan = await _api.WithDbAsync(async db =>
        {
            var sql = Inline(new TransactionRepository(db).ConfirmedNewerQuery(
                Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, withReceivedAt ? DateTimeOffset.UtcNow : null, Guid.NewGuid(), counterLeg).Select(t => t.Id).ToQueryString());

            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off");
            var connection = db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction = tx.GetDbTransaction();
            command.CommandText = "EXPLAIN " + sql;
            var lines = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    lines.Add(reader.GetString(0));
                }
            }

            await tx.RollbackAsync();
            return string.Join('\n', lines);
        });

        plan.Should().Contain(index);
        Regex.IsMatch(plan, $@"Index Cond: .*\({column} = .*COALESCE\(bank_transacted_at, transacted_at\) >=")
            .Should().BeTrue("index được tìm theo cả ví lẫn thời điểm, không chỉ một trong hai:\n" + plan);
    }

    /// <summary>F8: index thường trên (user_id, content_hash) chỉ còn phần log Ignored; phần còn lại do index unique lọc status &lt;&gt; 'ignored' lo.</summary>
    [Fact]
    public async Task TheOldContentHashIndex_CoversOnlyIgnoredLogs()
    {
        var definitions = await _api.WithDbAsync(db => db.Database
            .SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename = 'notification_logs' AND indexdef LIKE '%(user_id, content_hash)%'")
            .ToListAsync());

        definitions.Should().HaveCount(2);
        definitions.Should().ContainSingle(d => d.Contains("idx_notification_logs_user_content_hash") && d.Contains("WHERE") && d.Contains("= 'ignored'") && !d.Contains("<>"));
        definitions.Should().ContainSingle(d => d.Contains("uq_notification_logs_user_content_hash") && d.Contains("<> 'ignored'"));
    }

    /// <summary>Thay tham số trong chuỗi <c>ToQueryString</c> của Npgsql (dòng đầu dạng <c>-- @p='giá trị' (DbType = …)</c>) bằng giá trị trực tiếp.</summary>
    private static string Inline(string queryString)
    {
        var lines = queryString.Split('\n');
        var parameters = lines.TakeWhile(l => l.StartsWith("--"))
            .Select(l => Regex.Match(l, @"^-- (@\w+)=('[^']*'|NULL)(?: \(.*\))*\r?$"))
            .Where(m => m.Success)
            .OrderByDescending(m => m.Groups[1].Value.Length)   // @p10 trước @p1
            .ToList();
        var sql = string.Join('\n', lines.SkipWhile(l => l.StartsWith("--")));
        foreach (var m in parameters)
        {
            var value = m.Groups[2].Value;
            sql = Regex.Replace(sql, Regex.Escape(m.Groups[1].Value) + @"\b", value == "NULL" ? "NULL" : value);
        }

        return sql;
    }
}
