using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Review 2026-12-01: migration <c>AddBankEventKey</c> trên DB ở trạng thái <c>main</c> (tới <c>AddBankBalanceAsOf</c>) có thông báo, có ví đã
/// có mốc. Backfill phải điền khoá sự kiện từ log, chép sang giao dịch lãi tách, và tìm lại giao dịch tạo mốc khi chắc chắn; không chắc thì để trống.
/// </summary>
public class AddBankEventKeyMigrationTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string MainState = "20261130135614_AddBankBalanceAsOf";

    private static readonly DateTimeOffset At = new(2026, 11, 20, 3, 0, 0, TimeSpan.Zero);   // 10:00 giờ VN; Npgsql chỉ ghi offset 0

    private readonly ReceiptScanDbFixture _fixture;

    public AddBankEventKeyMigrationTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    private sealed record Row(Guid Id, DateTimeOffset? BankTransactedAt, DateTimeOffset? BankReceivedAt, string? BankPackageName);
    private sealed record Wallet(Guid Id, DateTimeOffset? AsOf, DateTimeOffset? ReceivedAt, Guid? TransactionId);

    [Fact]
    public async Task Backfill_FillsTheEventKey_TheSplitInterest_AndTheAnchor()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"bank_event_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(MainState);

        var user = Guid.NewGuid();
        var (anchored, unsure, cash) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await FinMate.Tests.Integration.RawUserSeed.InsertAsync(db, user, $"{user:N}@finmate.local", "Bank Event Test");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO financial_accounts (id, user_id, account_name, account_type, package_name, balance_cents, bank_balance_as_of, created_at, updated_at) VALUES
              ({anchored}, {user}, 'VCB', 'bank', 'com.vcb', 850000, {At}, now(), now()),
              ({unsure},   {user}, 'TCB', 'bank', 'com.tcb', 500000, {At.AddHours(1)}, now(), now()),
              ({cash},     {user}, 'Cash', 'cash', NULL, 1000000, NULL, now(), now());
            """);

        // Hai thông báo cùng thời điểm ở ví có mốc (G6): N2 nhận sau, số dư của nó bằng số dư ví. AI đọc thời điểm 10:00; người dùng sau đó sửa
        // ngày hiển thị của N1 nên transacted_at của N1 đã khác (khoá sự kiện vẫn phải lấy thời điểm gốc).
        var n1 = await NotificationAsync(db, user, anchored, "com.vcb", received: At.AddSeconds(5), aiAt: At, transactedAt: At.AddHours(2), balance: 900_000);
        var n2 = await NotificationAsync(db, user, anchored, "com.vcb", received: At.AddSeconds(40), aiAt: At, transactedAt: At, balance: 850_000);
        // Ví "unsure" có mốc nhưng không thông báo nào khớp đúng mốc: phải để trống.
        var other = await NotificationAsync(db, user, unsure, "com.tcb", received: At.AddMinutes(3), aiAt: null, transactedAt: At.AddMinutes(3), balance: 500_000);
        var manual = await TransactionAsync(db, user, cash, "manual", At, logId: null, balance: null);
        // Dòng notification cũ không có log (chèn tay, hoặc dữ liệu trước khi có log): migration RequireBankEventKeyOnNotifications điền khoá = transacted_at.
        var orphan = await TransactionAsync(db, user, anchored, "notification", At.AddDays(-1), logId: null, balance: null);

        // Khoản vay: gốc là n2-like thông báo riêng, lãi tách ra mang nguồn notification, không có log.
        var principal = await NotificationAsync(db, user, anchored, "com.vcb", received: At.AddMinutes(-30), aiAt: At.AddMinutes(-31), transactedAt: At.AddMinutes(-31), balance: null);
        var interest = await TransactionAsync(db, user, anchored, "notification", At.AddMinutes(-31), logId: null, balance: null);
        var loan = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO loans (id, user_id, title, counterparty, direction, principal_cents, repaid_cents, interest_rate_percent_year, start_date, status, created_at, updated_at)
            VALUES ({loan}, {user}, 'Loan', 'Someone', 'borrowed', 1000000, 100000, 12, {DateOnly.FromDateTime(At.Date)}, 'open', now(), now());
            INSERT INTO loan_repayments (id, loan_id, kind, amount_cents, paid_at, transaction_id, interest_transaction_id, created_at)
            VALUES ({Guid.NewGuid()}, {loan}, 'repayment', 100000, {At}, {principal}, {interest}, now());
            """);

        await migrator.MigrateAsync();

        var rows = await db.Database.SqlQuery<Row>($"""
            SELECT id AS "Id", bank_transacted_at AS "BankTransactedAt", bank_received_at AS "BankReceivedAt", bank_package_name AS "BankPackageName" FROM transactions
            """).ToDictionaryAsync(r => r.Id);
        rows[n1].Should().Be(new Row(n1, At, At.AddSeconds(5), "com.vcb"), "thời điểm gốc lấy của AI, không lấy ngày người dùng đã sửa");
        rows[n2].Should().Be(new Row(n2, At, At.AddSeconds(40), "com.vcb"));
        rows[other].Should().Be(new Row(other, At.AddMinutes(3), At.AddMinutes(3), "com.tcb"), "AI không đọc được thời điểm thì lùi về lúc nhận");
        rows[manual].Should().Be(new Row(manual, null, null, null));
        rows[orphan].Should().Be(new Row(orphan, At.AddDays(-1), null, null), "khoá của dòng notification cũ không log = transacted_at");
        rows[interest].Should().Be(new Row(interest, At.AddMinutes(-31), At.AddMinutes(-30), "com.vcb"), "lãi tách chép khoá của giao dịch gốc");

        var wallets = await db.Database.SqlQuery<Wallet>($"""
            SELECT id AS "Id", bank_balance_as_of AS "AsOf", bank_balance_received_at AS "ReceivedAt", bank_balance_transaction_id AS "TransactionId" FROM financial_accounts
            """).ToDictionaryAsync(w => w.Id);
        wallets[anchored].Should().Be(new Wallet(anchored, At, At.AddSeconds(40), n2), "mốc là thông báo có số dư bằng số dư ví, nhận sau cùng");
        wallets[unsure].Should().Be(new Wallet(unsure, At.AddHours(1), null, null), "không chắc thì giữ mốc cũ, không đoán giao dịch tạo mốc");
        wallets[cash].Should().Be(new Wallet(cash, null, null, null));
    }

    private static async Task<Guid> NotificationAsync(
        DbContext db, Guid user, Guid account, string package, DateTimeOffset received, DateTimeOffset? aiAt, DateTimeOffset transactedAt, long? balance)
    {
        var log = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO notification_logs (id, user_id, financial_account_id, package_name, content_hash, received_at, status, created_at)
            VALUES ({log}, {user}, {account}, {package}, {log.ToString("N")}, {received}, 'processed', now());
            INSERT INTO ai_results (id, notification_log_id, pipeline_result, transacted_at, created_at) VALUES ({Guid.NewGuid()}, {log}, 'financial', {aiAt}, now());
            """);
        return await TransactionAsync(db, user, account, "notification", transactedAt, log, balance);
    }

    private static async Task<Guid> TransactionAsync(DbContext db, Guid user, Guid account, string source, DateTimeOffset at, Guid? logId, long? balance)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO transactions (id, user_id, financial_account_id, amount_cents, transaction_type, source, status, transacted_at, notification_log_id, balance_after_cents, created_at, updated_at)
            VALUES ({id}, {user}, {account}, 100000, 'debit', {source}, 'confirmed', {at}, {logId}, {balance}, now(), now());
            """);
        return id;
    }
}
