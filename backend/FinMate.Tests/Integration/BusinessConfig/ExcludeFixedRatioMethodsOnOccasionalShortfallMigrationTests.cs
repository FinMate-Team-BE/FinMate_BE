using System.Text.Json.Nodes;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence.Seed;
using FinMate.Tests.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Phase 111: <c>FinanceMethodSeeder</c> chỉ thêm cách chưa có, nên DB đang chạy chỉ nhận <c>occasional_shortfall</c> trong <c>excludes</c> của năm
/// cách tỷ lệ cứng qua migration. Migration chỉ chạm khoá <c>excludes</c> của đúng năm <c>code</c> đó, và với dòng thật sự được thêm signal thì
/// tăng <c>version</c> (gợi ý lưu version của từng cách để truy ngược) và đặt <c>updated_at</c>. Down gỡ signal và cũng TĂNG <c>version</c> của dòng nó
/// đổi (version chỉ tăng, nên hai bộ điều kiện khác nhau không bao giờ dùng chung một version), không khôi phục <c>updated_at</c>.
/// </summary>
public class ExcludeFixedRatioMethodsOnOccasionalShortfallMigrationTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string MigrationBefore = "20261210000000_CategoryTreeLockWhenChecking";
    private const string ThisMigration = "20261211000000_ExcludeFixedRatioMethodsOnOccasionalShortfall";
    private const string Signal = FinanceSignals.OccasionalShortfall;

    private static readonly string[] FixedRatio =
    [
        FinanceMethodCodes.CategoryBudget, FinanceMethodCodes.Rule702010, FinanceMethodCodes.Rule8020, FinanceMethodCodes.SixJars, FinanceMethodCodes.GoalFund,
    ];

    private readonly ReceiptScanDbFixture _fixture;

    public ExcludeFixedRatioMethodsOnOccasionalShortfallMigrationTests(ReceiptScanDbFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>DB ở mốc trước migration, đủ 13 cách; <c>eligibility</c> của từng cách đặt lại theo <paramref name="eligibility"/> (thiếu thì bỏ signal khỏi bản seed).</summary>
    private sealed record Row(JsonNode Eligibility, int Version, DateTimeOffset UpdatedAt);

    private async Task<(FinMate.Infrastructure.Persistence.FinMateDbContext Db, IMigrator Migrator, Dictionary<string, Row> Before)> OldDatabaseAsync(
        Dictionary<string, string> eligibility)
    {
        var db = _fixture.NewContext(_fixture.ConnectionStringFor($"fmshort_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MigrationBefore);
        await FinanceMethodSeeder.SeedAsync(db);

        // Bản seed cũ: occasional_shortfall chưa nằm trong excludes của cách nào.
        await db.Database.ExecuteSqlRawAsync($"""
            UPDATE finance_methods
            SET eligibility = jsonb_set(eligibility, ARRAY['excludes'],
                (SELECT COALESCE(jsonb_agg(e ORDER BY i), '[]'::jsonb) FROM jsonb_array_elements(eligibility->'excludes') WITH ORDINALITY AS x(e, i) WHERE e <> '"{Signal}"'::jsonb))
            """);
        foreach (var (code, json) in eligibility)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE finance_methods SET eligibility = {json}::jsonb WHERE code = {code}");
        }

        return (db, migrator, await RowsAsync(db));
    }

    private static async Task<Dictionary<string, Row>> RowsAsync(FinMate.Infrastructure.Persistence.FinMateDbContext db)
        => (await db.FinanceMethods.AsNoTracking().Select(m => new { m.Code, m.Eligibility, m.Version, m.UpdatedAt }).ToListAsync())
            .ToDictionary(m => m.Code, m => new Row(JsonNode.Parse(m.Eligibility)!, m.Version, m.UpdatedAt));

    private static JsonNode WithSignalAppended(JsonNode before)
    {
        var after = before.DeepClone().AsObject();
        var excludes = after["excludes"]?.AsArray() ?? [];
        if (after["excludes"] is null)
        {
            after["excludes"] = excludes;
        }

        excludes.Add(Signal);
        return after;
    }

    [Fact]
    public async Task Up_AppendsTheSignalToTheFiveFixedRatioMethodsOnly_KeepingAdminEdits_AndDownRemovesOnlyIt()
    {
        // rule_80_20 do admin sửa: trọng số và excludes khác bản seed (b). cash_flow_budget CỘNG điểm cho signal này và phải giữ nguyên.
        var (db, migrator, before) = await OldDatabaseAsync(new()
        {
            [FinanceMethodCodes.Rule8020] = """{"weights":{"dislikes_limits":7,"time_monthly":1},"excludes":["overdue_obligations","custom_admin_signal"]}""",
        });
        await using var _ = db;
        before.Values.Should().OnlyContain(r => r.Eligibility["excludes"] == null || !r.Eligibility["excludes"]!.AsArray().Any(x => x!.GetValue<string>() == Signal), "mốc cũ chưa có signal");

        await migrator.MigrateAsync(ThisMigration);

        var afterUp = await RowsAsync(db);
        foreach (var (code, row) in before)
        {
            var changed = FixedRatio.Contains(code);
            var expected = changed ? WithSignalAppended(row.Eligibility) : row.Eligibility;
            JsonNode.DeepEquals(afterUp[code].Eligibility, expected).Should().BeTrue($"{code}: Up chỉ thêm {Signal} vào excludes của năm cách tỷ lệ cứng; có {afterUp[code].Eligibility.ToJsonString()}");
            afterUp[code].Version.Should().Be(row.Version + (changed ? 1 : 0), $"{code}: chỉ dòng được thêm signal mới tăng version");
            if (changed)
            {
                afterUp[code].UpdatedAt.Should().BeAfter(row.UpdatedAt, $"{code}: dòng được thêm signal đặt updated_at");
            }
            else
            {
                afterUp[code].UpdatedAt.Should().Be(row.UpdatedAt, $"{code}: dòng không đổi giữ updated_at");
            }
        }

        await migrator.MigrateAsync(MigrationBefore);

        var afterDown = await RowsAsync(db);
        foreach (var (code, row) in before)
        {
            JsonNode.DeepEquals(afterDown[code].Eligibility, row.Eligibility).Should().BeTrue($"{code}: Down chỉ gỡ {Signal}; có {afterDown[code].Eligibility.ToJsonString()}");
            afterDown[code].Version.Should().Be(row.Version + (FixedRatio.Contains(code) ? 2 : 0), $"{code}: Up rồi Down đều đổi dòng nên version tăng hai lần");
            // Down không khôi phục updated_at: dòng đã đổi giữ thời điểm Up; dòng không đổi giữ nguyên.
            afterDown[code].UpdatedAt.Should().Be(FixedRatio.Contains(code) ? afterUp[code].UpdatedAt : row.UpdatedAt);
        }
    }

    [Fact]
    public async Task Up_DoesNotDuplicateTheSignal_AndCreatesExcludesWhenMissing()
    {
        // goal_fund đã có signal (vd admin thêm trước) (c); six_jars không có khoá excludes.
        var (db, migrator, before) = await OldDatabaseAsync(new()
        {
            [FinanceMethodCodes.GoalFund] = """{"weights":{"saves_percent_of_income":2},"excludes":["cash_shortfall","occasional_shortfall"]}""",
            [FinanceMethodCodes.SixJars] = """{"weights":{"saves_percent_of_income":2}}""",
        });
        await using var _ = db;

        await migrator.MigrateAsync(ThisMigration);

        var after = await RowsAsync(db);
        var goalFund = after[FinanceMethodCodes.GoalFund];
        JsonNode.DeepEquals(goalFund.Eligibility, before[FinanceMethodCodes.GoalFund].Eligibility).Should().BeTrue(
            $"đã có thì không thêm trùng; có {goalFund.Eligibility.ToJsonString()}");
        goalFund.Version.Should().Be(before[FinanceMethodCodes.GoalFund].Version, "dòng đã có signal không đổi nên không tăng version");
        goalFund.UpdatedAt.Should().Be(before[FinanceMethodCodes.GoalFund].UpdatedAt);
        JsonNode.DeepEquals(after[FinanceMethodCodes.SixJars].Eligibility, JsonNode.Parse("""{"weights":{"saves_percent_of_income":2},"excludes":["occasional_shortfall"]}"""))
            .Should().BeTrue($"thiếu khoá excludes thì tạo mảng; có {after[FinanceMethodCodes.SixJars].Eligibility.ToJsonString()}");
        after[FinanceMethodCodes.SixJars].Version.Should().Be(before[FinanceMethodCodes.SixJars].Version + 1);

        // Down gỡ cả signal có từ trước Up (không phân biệt được). Dòng đó Up không đổi, Down đổi, nên version tăng đúng một lần.
        await migrator.MigrateAsync(MigrationBefore);
        var down = await RowsAsync(db);
        down[FinanceMethodCodes.GoalFund].Version.Should().Be(before[FinanceMethodCodes.GoalFund].Version + 1, "Down đổi dòng có sẵn signal nên version tăng");
        down[FinanceMethodCodes.GoalFund].Eligibility["excludes"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Equal(FinanceSignals.CashShortfall);
        down[FinanceMethodCodes.SixJars].Version.Should().Be(before[FinanceMethodCodes.SixJars].Version + 2, "Up thêm, Down gỡ: hai lần đổi");
    }
}
