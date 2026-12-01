using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Review 2026-12-01, G7: migration <c>UniqueNotificationContentHash</c> trên DB đã có hai log cùng hash (dấu vết của chính cuộc đua đang sửa). Không xoá
/// log nào; log tạo sớm nhất giữ hash, log sau nhận hash khác, và unique index được tạo. Log Ignored trùng hash thì giữ nguyên.
/// </summary>
public class UniqueNotificationContentHashMigrationTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string Before = "20261201060034_AddTransactionAmountRange";

    private readonly ReceiptScanDbFixture _fixture;

    public UniqueNotificationContentHashMigrationTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    private sealed record Row(Guid Id, string Hash);

    [Fact]
    public async Task ExistingDuplicates_AreSeparated_AndTheIndexIsCreated()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"uq_hash_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);

        var user = Guid.NewGuid();
        await FinMate.Tests.Integration.RawUserSeed.InsertAsync(db, user, $"{user:N}@finmate.local", "Hash Test");
        var hash = new string('a', 64);
        var (first, second, ignoredA, ignoredB) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO notification_logs (id, user_id, package_name, content_hash, received_at, status, created_at) VALUES
              ({first},    {user}, 'com.VCB', {hash}, now(), 'processed', now() - interval '2 minutes'),
              ({second},   {user}, 'com.VCB', {hash}, now(), 'processed', now() - interval '1 minute'),
              ({ignoredA}, {user}, 'com.VCB', {new string('b', 64)}, now(), 'ignored', now()),
              ({ignoredB}, {user}, 'com.VCB', {new string('b', 64)}, now(), 'ignored', now());
            """);

        await migrator.MigrateAsync();

        var rows = await db.Database.SqlQuery<Row>($"""SELECT id AS "Id", content_hash AS "Hash" FROM notification_logs""").ToDictionaryAsync(r => r.Id);
        rows.Should().HaveCount(4, "không log nào bị xoá");
        rows[first].Hash.Should().Be(hash);
        rows[second].Hash.Should().NotBe(hash).And.HaveLength(64);
        rows[ignoredA].Hash.Should().Be(rows[ignoredB].Hash, "log Ignored không nằm trong ràng buộc");
    }
}
