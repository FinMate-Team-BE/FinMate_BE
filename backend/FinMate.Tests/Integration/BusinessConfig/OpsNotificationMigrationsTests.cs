using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Review dev/tuan 2026-12-04. (1) <c>AddOpsNotificationMarks</c> lấy dấu "đã báo" từ chuông đã gửi theo cách cũ, để môi trường đã chạy hai job
/// không báo lại. (2) <c>Down</c> của ba migration nới danh sách loại chuông phải chạy được khi đã có dòng mang loại mới (trước đây lỗi vi phạm CHECK).
/// </summary>
public class OpsNotificationMigrationsTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string BeforeMarks = "20261204032820_AddOpsNotificationWave3Types";
    private const string BeforeWaves = "20261203163516_GroupB2ReviewFixes";

    private static readonly DateTimeOffset At = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);

    private readonly ReceiptScanDbFixture _fixture;

    public OpsNotificationMigrationsTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    private sealed record Mark(string Kind, Guid EntityId, DateTimeOffset MarkedAt);

    private static Task NotifyAsync(DbContext db, Guid user, string type, Guid? entity, DateTimeOffset at)
        => db.Database.ExecuteSqlAsync($"""
            INSERT INTO ops_notifications (id, user_id, type, title, body, related_entity_type, related_entity_id, created_at)
            VALUES ({Guid.NewGuid()}, {user}, {type}, 'x', 'x', 'x', {entity}, {at})
            """);

    [Fact]
    public async Task Marks_AreBackfilledFromTheNotificationsTheOldJobsSent()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"ops_marks_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeMarks);

        var staff = Guid.NewGuid();
        await FinMate.Tests.Integration.RawUserSeed.InsertAsync(db, staff, $"{staff:N}@finmate.local", "Ops Marks Test");
        var (ticket, expired, failed) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO ops_approval_requests (id, type, target_id, reason, requested_by_user_id, status, expires_at, created_at) VALUES
              ({expired}, 'unlock_user', {Guid.NewGuid()}, 'x', {staff}, 'pending', {At}, {At.AddDays(-7)}),
              ({failed},  'unlock_user', {Guid.NewGuid()}, 'x', {staff}, 'failed',  {At.AddDays(3)}, {At.AddDays(-4)});
            """);
        // Ca: báo hai lần (trễ phản hồi đầu rồi trễ giải quyết) → dấu là lần sau. Đề xuất hết hạn: báo sau mốc. Đề xuất "duyệt mà lỗi": báo TRƯỚC mốc
        // hết hạn, không phải lần báo hết hạn, nên không được thành dấu.
        await NotifyAsync(db, staff, "ticket_overdue", ticket, At);
        await NotifyAsync(db, staff, "ticket_overdue", ticket, At.AddHours(5));
        await NotifyAsync(db, staff, "approval_problem", expired, At.AddMinutes(10));
        await NotifyAsync(db, staff, "approval_problem", failed, At);

        await migrator.MigrateAsync();

        var marks = await db.Database.SqlQuery<Mark>($"""SELECT kind AS "Kind", entity_id AS "EntityId", marked_at AS "MarkedAt" FROM ops_notification_marks""").ToListAsync();
        marks.Should().BeEquivalentTo(new[]
        {
            new Mark("ticket_overdue", ticket, At.AddHours(5)),
            new Mark("approval_expired", expired, At.AddMinutes(10)),
        });
    }

    [Fact]
    public async Task RollingBackTheThreeTypeWaves_WorksWithRowsOfTheNewTypes_AndKeepsTheOldOnes()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"ops_waves_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();

        var staff = Guid.NewGuid();
        await FinMate.Tests.Integration.RawUserSeed.InsertAsync(db, staff, $"{staff:N}@finmate.local", "Ops Waves Test");
        foreach (var type in new[] { "ticket_new", "ticket_overdue", "approval_problem", "low_rating" })
        {
            await NotifyAsync(db, staff, type, Guid.NewGuid(), At);
        }

        await migrator.MigrateAsync(BeforeWaves);

        (await db.Database.SqlQuery<string>($"SELECT type AS \"Value\" FROM ops_notifications").ToListAsync())
            .Should().Equal("ticket_new");
    }
}
