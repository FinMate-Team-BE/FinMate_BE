using FinMate.Tests.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Gỡ Cộng đồng (chủ sản phẩm chốt 2026-12-02, Q1–Q6 chốt 2026-12-09). <c>RemoveCommunity</c> drop sáu bảng và bốn cột hồ sơ Cộng đồng trên
/// <c>users</c>; giữ <c>community_consent_version</c>/<c>community_consent_at</c> làm bằng chứng (Q1); không đụng <c>role_permissions</c> (Q5)
/// và <c>ops_notifications</c> (Q4). Down tạo lại bảng và cột rỗng: dữ liệu không phục hồi được (Q6).
/// </summary>
public class RemoveCommunityMigrationTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string MigrationBefore = "20261211000000_ExcludeFixedRatioMethodsOnOccasionalShortfall";
    private const string ThisMigration = "20261212000000_RemoveCommunity";

    private static readonly string[] Tables =
    [
        "community_places", "community_posts", "community_comments", "community_post_images", "community_post_votes", "community_reports",
    ];

    private static readonly string[] DroppedColumns =
    [
        "community_area_code", "community_province_code", "community_prompts_enabled", "community_muted_until",
    ];

    private static readonly string[] KeptColumns = ["community_consent_version", "community_consent_at"];

    private const long Staff = 9961503 | (1L << 14);
    private const long Manager = 33552383;
    private static readonly DateTimeOffset ConsentAt = new(2026, 11, 20, 3, 4, 5, TimeSpan.Zero);

    private readonly ReceiptScanDbFixture _fixture;

    public RemoveCommunityMigrationTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    /// <summary>DB ở mốc liền trước, có dữ liệu ở cả sáu bảng, bốn cột hồ sơ, đồng ý cũ, quyền ops và chuông Cộng đồng.</summary>
    private async Task<(FinMate.Infrastructure.Persistence.FinMateDbContext Db, IMigrator Migrator, Guid Author)> OldDatabaseAsync()
    {
        var db = _fixture.NewContext(_fixture.ConnectionStringFor($"rmcomm_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MigrationBefore);

        var author = Guid.NewGuid();
        var staff = Guid.NewGuid();
        await RawUserSeed.InsertAsync(db, author, $"author-{author:N}@example.com", "Author");
        await RawUserSeed.InsertAsync(db, staff, $"staff-{staff:N}@example.com", "Staff");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE users SET community_area_code = 'quan-1', community_province_code = 'ho-chi-minh', community_prompts_enabled = false,
                             community_muted_until = now() + interval '1 day', community_consent_version = 1, community_consent_at = {ConsentAt}
            WHERE id = {author}
            """);

        var place = Guid.NewGuid();
        var post = Guid.NewGuid();
        var comment = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO community_places (id, name, name_key, province_code, area_code, created_at, updated_at)
            VALUES ({place}, 'Quán A', 'quan a', 'ho-chi-minh', 'quan-1', now(), now())
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO community_posts (id, topic, author_id, body, place_id, price_cents, tags, status, created_at, updated_at)
            VALUES ({post}, 'places', {author}, 'Ngon', {place}, 3500000, ARRAY['ngon'], 'visible', now(), now())
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO community_comments (id, post_id, author_id, body, status, created_at, updated_at)
            VALUES ({comment}, {post}, {staff}, 'Đồng ý', 'visible', now(), now())
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO community_post_images (id, post_id, data, width, height, size_bytes, position, status, created_at)
            VALUES ({Guid.NewGuid()}, {post}, {new byte[] { 0xFF, 0xD8, 0xFF }}, 1, 1, 3, 0, 'pending', now())
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO community_post_votes (post_id, user_id, created_at) VALUES ({post}, {staff}, now())");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO community_reports (id, post_id, reporter_id, reason, priority, status, created_at)
            VALUES ({Guid.NewGuid()}, {post}, {staff}, 'self_harm', 'urgent', 'open', now())
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO role_permissions (role_id, capabilities, updated_at) VALUES (2, {Staff}, now()), (3, {Manager}, now())");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ops_notifications (id, user_id, type, title, body, related_entity_type, related_entity_id, created_at)
            VALUES ({Guid.NewGuid()}, {staff}, 'community_report', 'Báo cáo mới', 'Có báo cáo nội dung', 'CommunityPost', {post}, now()),
                   ({Guid.NewGuid()}, {staff}, 'community_image_pending', 'Ảnh chờ duyệt', 'Có ảnh chờ duyệt', 'CommunityImage', {post}, now())
            """);

        foreach (var table in Tables)
        {
            (await CountAsync(db, table)).Should().BeGreaterThan(0, $"{table} phải có dữ liệu trước Up");
        }

        return (db, migrator, author);
    }

    private static Task<bool> TableExistsAsync(DbContext db, string table) => db.Database.SqlQuery<bool>($"""
        SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = {table}) AS "Value"
        """).SingleAsync();

    private static Task<bool> ColumnExistsAsync(DbContext db, string column) => db.Database.SqlQuery<bool>($"""
        SELECT EXISTS (SELECT 1 FROM information_schema.columns
                       WHERE table_schema = current_schema() AND table_name = 'users' AND column_name = {column}) AS "Value"
        """).SingleAsync();

    /// <summary>Tên bảng không tham số hoá được; chỉ nhận đúng các tên hằng trong <see cref="Tables"/>.</summary>
    private static Task<int> CountAsync(DbContext db, string table)
    {
        Tables.Should().Contain(table);
        return db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM " + table).SingleAsync();
    }

    private static async Task<List<string>> SnapshotAsync(DbContext db) =>
    [
        .. await db.Database.SqlQuery<string>($"""SELECT role_id::text || ':' || capabilities::text AS "Value" FROM role_permissions ORDER BY role_id""").ToListAsync(),
        .. await db.Database.SqlQuery<string>($"""
            SELECT type || '|' || related_entity_type || '|' || related_entity_id::text || '|' || (read_at IS NULL)::text AS "Value"
            FROM ops_notifications ORDER BY type
            """).ToListAsync(),
    ];

    [Fact]
    public async Task Up_DropsTheSixTablesAndFourColumns_AndKeepsConsentPermissionsAndBell()
    {
        var (db, migrator, author) = await OldDatabaseAsync();
        await using var _ = db;
        var before = await SnapshotAsync(db);

        await migrator.MigrateAsync(ThisMigration);

        foreach (var table in Tables)
        {
            (await TableExistsAsync(db, table)).Should().BeFalse($"{table} phải bị drop");
        }

        foreach (var column in DroppedColumns)
        {
            (await ColumnExistsAsync(db, column)).Should().BeFalse($"users.{column} phải bị drop");
        }

        foreach (var column in KeptColumns)
        {
            (await ColumnExistsAsync(db, column)).Should().BeTrue($"users.{column} là bằng chứng đồng ý, phải giữ (Q1)");
        }

        var consent = await db.Database.SqlQuery<string>($"""
            SELECT community_consent_version::text || '|' || to_char(community_consent_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS') AS "Value"
            FROM users WHERE id = {author}
            """).SingleAsync();
        consent.Should().Be("1|2026-11-20T03:04:05");

        (await SnapshotAsync(db)).Should().Equal(before, "role_permissions (Q5) và ops_notifications (Q4) không đổi");
        (await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM users""").SingleAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Down_RecreatesEmptyTablesAndColumns_AndUpRunsAgain()
    {
        var (db, migrator, author) = await OldDatabaseAsync();
        await using var _ = db;
        await migrator.MigrateAsync(ThisMigration);

        await migrator.MigrateAsync(MigrationBefore);

        foreach (var table in Tables)
        {
            (await TableExistsAsync(db, table)).Should().BeTrue($"Down tạo lại {table}");
            (await CountAsync(db, table)).Should().Be(0, "dữ liệu Cộng đồng không phục hồi được");
        }

        foreach (var column in DroppedColumns)
        {
            (await ColumnExistsAsync(db, column)).Should().BeTrue($"Down tạo lại users.{column}");
        }

        var profile = await db.Database.SqlQuery<string>($"""
            SELECT coalesce(community_area_code, '-') || '|' || coalesce(community_province_code, '-') || '|'
                   || community_prompts_enabled::text || '|' || coalesce(community_muted_until::text, '-') AS "Value"
            FROM users WHERE id = {author}
            """).SingleAsync();
        profile.Should().Be("-|-|true|-", "cột tạo lại rỗng, community_prompts_enabled lấy mặc định true");
        (await db.Database.SqlQuery<int?>($"""SELECT community_consent_version AS "Value" FROM users WHERE id = {author}""").SingleAsync())
            .Should().Be(1, "hai cột đồng ý không bị Down đụng tới");

        await migrator.MigrateAsync(ThisMigration);

        foreach (var table in Tables)
        {
            (await TableExistsAsync(db, table)).Should().BeFalse($"Up chạy lại vẫn drop {table}");
        }
    }
}
