using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankBalanceAsOf : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "bank_balance_as_of",
                table: "financial_accounts",
                type: "timestamp with time zone",
                nullable: true);

            // Ví đã lấy số ngân hàng trước khi có cột này: chỉ điền khi có bằng chứng (giao dịch đã xác nhận mới nhất chạm ví là thông báo
            // ngân hàng của chính ví đó và số dư nó báo đúng bằng số dư ví). Không chắc thì để trống, giữ cách tính cũ.
            migrationBuilder.Sql(
                """
                UPDATE financial_accounts a
                SET bank_balance_as_of = latest.transacted_at
                FROM (
                    SELECT DISTINCT ON (w.id)
                           w.id AS wallet_id, t.transacted_at, t.financial_account_id, t.source, t.balance_after_cents
                    FROM financial_accounts w
                    JOIN transactions t ON t.financial_account_id = w.id OR t.counter_account_id = w.id
                    WHERE t.status = 'confirmed' AND t.deleted_at IS NULL
                    ORDER BY w.id, t.transacted_at DESC
                ) latest
                WHERE a.id = latest.wallet_id
                  AND latest.financial_account_id = a.id
                  AND latest.source = 'notification'
                  AND latest.balance_after_cents = a.balance_cents;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bank_balance_as_of",
                table: "financial_accounts");
        }
    }
}
