using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Greptile PR #55: hai CHECK <c>NOT VALID</c> (trần 100 tỷ, khoá sự kiện) vẫn được kiểm ở mọi UPDATE, nên migration phải dọn dữ liệu cũ TRƯỚC khi thêm
/// chúng, theo thứ tự: dừng nếu có giao dịch đã xác nhận vượt trần (không tự sửa tiền) → xoá mềm nháp vượt trần → điền khoá sự kiện → thêm hai CHECK.
/// DB ở trạng thái <c>main</c> (tới <c>AddBankBalanceAsOf</c>).
/// </summary>
public class TransactionChecksMigrationTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string MainState = "20261130135614_AddBankBalanceAsOf";
    private const long Cap = 100_000_000_000;

    private readonly ReceiptScanDbFixture _fixture;

    public TransactionChecksMigrationTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    private sealed record Row(Guid Id, DateTimeOffset? DeletedAt, DateTimeOffset? BankTransactedAt, DateTimeOffset TransactedAt);

    private async Task<(DbContext Db, IMigrator Migrator, Guid User, Guid Account)> MainStateAsync()
    {
        var db = _fixture.NewContext(_fixture.ConnectionStringFor($"checks_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MainState);
        var (user, account) = (Guid.NewGuid(), Guid.NewGuid());
        await FinMate.Tests.Integration.RawUserSeed.InsertAsync((FinMate.Infrastructure.Persistence.FinMateDbContext)db, user, $"{user:N}@finmate.local", "Checks");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO financial_accounts (id, user_id, account_name, account_type, package_name, created_at, updated_at)
            VALUES ({account}, {user}, 'VCB', 'bank', 'com.VCB', now(), now())
            """);
        return (db, migrator, user, account);
    }

    private static async Task<Guid> InsertAsync(DbContext db, Guid user, Guid account, long amount, string status, string source = "notification")
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO transactions (id, user_id, financial_account_id, amount_cents, transaction_type, source, status, transacted_at, created_at, updated_at)
            VALUES ({id}, {user}, {account}, {amount}, 'debit', {source}, {status}, now() - interval '3 days', now(), now())
            """);
        return id;
    }

    [Fact]
    public async Task AnOverCapDraftIsSoftDeleted_AKeylessNotificationGetsAKey_AndBothChecksExist()
    {
        var (db, migrator, user, account) = await MainStateAsync();
        await using var _ = db;
        var overCapDraft = await InsertAsync(db, user, account, Cap + 1, "draft");
        var keyless = await InsertAsync(db, user, account, 50_000, "confirmed");

        await migrator.MigrateAsync();

        var rows = await db.Database.SqlQuery<Row>($"""
            SELECT id AS "Id", deleted_at AS "DeletedAt", bank_transacted_at AS "BankTransactedAt", transacted_at AS "TransactedAt" FROM transactions
            """).ToDictionaryAsync(r => r.Id);
        rows[overCapDraft].DeletedAt.Should().NotBeNull("nháp vượt trần bị xoá mềm, không đụng số dư");
        rows[keyless].BankTransactedAt.Should().Be(rows[keyless].TransactedAt, "khoá của dòng notification cũ không log = transacted_at");
        (await db.Database.SqlQuery<string>($"""
            SELECT conname AS "Value" FROM pg_constraint WHERE conname IN ('chk_transactions_amount_range', 'chk_transactions_bank_event_key') ORDER BY 1
            """).ToListAsync()).Should().Equal("chk_transactions_amount_range", "chk_transactions_bank_event_key");

        // Sau đó: sửa một dòng hợp lệ và xoá hẳn nháp vượt trần (như xoá cứng tài khoản) không vấp CHECK.
        await db.Database.ExecuteSqlAsync($"UPDATE transactions SET description = 'sửa' WHERE id = {keyless}");
        await db.Database.ExecuteSqlAsync($"DELETE FROM transactions WHERE id = {overCapDraft}");
    }

    [Fact]
    public async Task AConfirmedOverCapTransaction_StopsTheMigration_WithACount()
    {
        var (db, migrator, user, account) = await MainStateAsync();
        await using var _ = db;
        await InsertAsync(db, user, account, Cap + 1, "confirmed", source: "manual");

        var act = () => migrator.MigrateAsync();

        (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("1").And.Contain("100");
    }
}
