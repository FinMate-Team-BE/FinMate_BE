using FinMate.Tests.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// Ví đã lấy số ngân hàng TRƯỚC khi có cột <c>bank_balance_as_of</c> phải được điền mốc, nếu không nháp cũ vẫn bị trừ hai lần. Chỉ điền khi có
/// bằng chứng: giao dịch đã xác nhận mới nhất của ví là thông báo ngân hàng và số dư nó báo đúng bằng số dư ví.
/// </summary>
public class UpgradeBackfillsBankBalanceAsOfTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string Before = "20261130091301_MoveAgentContentCapabilityBit";

    private readonly ReceiptScanDbFixture _fixture;

    public UpgradeBackfillsBankBalanceAsOfTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task OnlyWalletsThatProvablyShowTheBankNumberGetTheMark()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"asof_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        // taken: số ví = số ngân hàng của giao dịch mới nhất (nháp mới hơn không tính). manualAfter: có khoản nhập tay mới hơn. differs: số không khớp.
        await db.Database.ExecuteSqlRawAsync(
            """
            SET session_replication_role = replica;
            INSERT INTO financial_accounts (id, user_id, account_type, account_name, balance_cents, created_at, updated_at) VALUES
              ('00000000-0000-0000-0000-00000000000a', gen_random_uuid(), 'bank', 'taken', 700, now(), now()),
              ('00000000-0000-0000-0000-00000000000b', gen_random_uuid(), 'bank', 'manualAfter', 700, now(), now()),
              ('00000000-0000-0000-0000-00000000000c', gen_random_uuid(), 'bank', 'differs', 800, now(), now());
            INSERT INTO transactions (id, user_id, financial_account_id, amount_cents, transaction_type, source, status, transacted_at, balance_after_cents, created_at, updated_at)
            SELECT gen_random_uuid(), gen_random_uuid(), w::uuid, 100, 'debit', src, st, at::timestamptz, bal, now(), now()
            FROM (VALUES
              ('00000000-0000-0000-0000-00000000000a', 'notification', 'confirmed', '2026-11-01 10:00+07', 700::bigint),
              ('00000000-0000-0000-0000-00000000000a', 'notification', 'draft',     '2026-11-03 10:00+07', 600::bigint),
              ('00000000-0000-0000-0000-00000000000b', 'notification', 'confirmed', '2026-11-01 10:00+07', 700::bigint),
              ('00000000-0000-0000-0000-00000000000b', 'manual',       'confirmed', '2026-11-02 10:00+07', NULL::bigint),
              ('00000000-0000-0000-0000-00000000000c', 'notification', 'confirmed', '2026-11-01 10:00+07', 700::bigint)
            ) AS rows(w, src, st, at, bal);
            SET session_replication_role = DEFAULT;
            """);

        await migrator.MigrateAsync();

        var marks = await db.Database.SqlQuery<string>(
            $"""SELECT account_name || '=' || coalesce(to_char(bank_balance_as_of AT TIME ZONE 'Asia/Ho_Chi_Minh', 'MM-DD HH24:MI'), 'null') AS "Value" FROM financial_accounts ORDER BY account_name""")
            .ToListAsync();
        marks.Should().Equal("differs=null", "manualAfter=null", "taken=11-01 10:00");
    }
}
