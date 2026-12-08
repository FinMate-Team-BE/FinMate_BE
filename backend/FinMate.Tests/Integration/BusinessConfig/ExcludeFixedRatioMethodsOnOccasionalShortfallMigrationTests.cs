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
/// cách tỷ lệ cứng qua migration. Migration chỉ chạm khoá <c>excludes</c> của đúng năm <c>code</c> đó.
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
    private async Task<(FinMate.Infrastructure.Persistence.FinMateDbContext Db, IMigrator Migrator, Dictionary<string, JsonNode> Before)> OldDatabaseAsync(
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

        return (db, migrator, await EligibilityAsync(db));
    }

    private static async Task<Dictionary<string, JsonNode>> EligibilityAsync(FinMate.Infrastructure.Persistence.FinMateDbContext db)
        => (await db.FinanceMethods.AsNoTracking().Select(m => new { m.Code, m.Eligibility }).ToListAsync())
            .ToDictionary(m => m.Code, m => JsonNode.Parse(m.Eligibility)!);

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
        before.Values.Should().OnlyContain(e => e["excludes"] == null || !e["excludes"]!.AsArray().Any(x => x!.GetValue<string>() == Signal), "mốc cũ chưa có signal");

        await migrator.MigrateAsync(ThisMigration);

        var afterUp = await EligibilityAsync(db);
        foreach (var (code, eligibility) in before)
        {
            var expected = FixedRatio.Contains(code) ? WithSignalAppended(eligibility) : eligibility;
            JsonNode.DeepEquals(afterUp[code], expected).Should().BeTrue($"{code}: Up chỉ thêm {Signal} vào excludes của năm cách tỷ lệ cứng; có {afterUp[code].ToJsonString()}");
        }

        await migrator.MigrateAsync(MigrationBefore);

        var afterDown = await EligibilityAsync(db);
        foreach (var (code, eligibility) in before)
        {
            JsonNode.DeepEquals(afterDown[code], eligibility).Should().BeTrue($"{code}: Down chỉ gỡ {Signal}; có {afterDown[code].ToJsonString()}");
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

        var after = await EligibilityAsync(db);
        JsonNode.DeepEquals(after[FinanceMethodCodes.GoalFund], before[FinanceMethodCodes.GoalFund]).Should().BeTrue(
            $"đã có thì không thêm trùng; có {after[FinanceMethodCodes.GoalFund].ToJsonString()}");
        JsonNode.DeepEquals(after[FinanceMethodCodes.SixJars], JsonNode.Parse("""{"weights":{"saves_percent_of_income":2},"excludes":["occasional_shortfall"]}"""))
            .Should().BeTrue($"thiếu khoá excludes thì tạo mảng; có {after[FinanceMethodCodes.SixJars].ToJsonString()}");
    }
}
