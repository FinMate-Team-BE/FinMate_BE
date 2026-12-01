using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankEventKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bank_package_name",
                table: "transactions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "bank_received_at",
                table: "transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "bank_transacted_at",
                table: "transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "bank_balance_received_at",
                table: "financial_accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "bank_balance_transaction_id",
                table: "financial_accounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(BackfillSql);
        }

        /// <summary>
        /// Backfill (review 2026-12-01, vị từ "số ngân hàng đã gồm"). Chạy lại được: mọi bước chỉ đọc dữ liệu có sẵn. Không có CHECK
        /// <c>source &lt;&gt; 'notification' OR bank_transacted_at IS NOT NULL</c>: dữ liệu cũ và các bộ test chèn thẳng giao dịch nguồn
        /// notification không kèm log, nên ràng buộc đó không giữ được (ghi là giới hạn đã biết).
        /// </summary>
        internal const string BackfillSql =
            """
            -- 2. Khoá sự kiện của mọi giao dịch còn trỏ tới log thông báo. Thời điểm gốc = thời điểm AI đọc được, lùi về lúc nhận khi không có
            --    (đúng như lúc tạo nháp: aiResult.TransactedAt ?? ReceivedAt).
            UPDATE transactions t
            SET bank_transacted_at = COALESCE(ai.transacted_at, n.received_at),
                bank_received_at   = n.received_at,
                bank_package_name  = n.package_name
            FROM notification_logs n
            LEFT JOIN ai_results ai ON ai.notification_log_id = n.id
            WHERE t.notification_log_id = n.id;

            -- 3. Giao dịch lãi tách ra lúc gắn khoản vay mang nguồn của giao dịch gốc: chép khoá sự kiện của gốc.
            UPDATE transactions i
            SET bank_transacted_at = p.bank_transacted_at,
                bank_received_at   = p.bank_received_at,
                bank_package_name  = p.bank_package_name
            FROM loan_repayments r
            JOIN transactions p ON p.id = r.transaction_id
            WHERE i.id = r.interest_transaction_id
              AND i.bank_transacted_at IS NULL
              AND p.bank_transacted_at IS NOT NULL;

            -- 4. Ví đã có mốc: tìm giao dịch đã tạo mốc (thông báo đã xác nhận của chính ví, transacted_at đúng bằng mốc, có số dư ngân hàng).
            --    Trùng thời điểm thì ưu tiên dòng có số dư bằng số dư ví, rồi dòng nhận sau cùng (mốc theo cặp phủ cả các dòng nhận trước).
            --    Không tìm được thì để NULL: vị từ lui về so sánh nghiêm như trước.
            UPDATE financial_accounts a
            SET bank_balance_transaction_id = pick.id,
                bank_balance_received_at    = pick.bank_received_at,
                bank_balance_as_of          = pick.bank_transacted_at
            FROM (
                SELECT DISTINCT ON (w.id) w.id AS wallet_id, t.id, t.bank_received_at, t.bank_transacted_at
                FROM financial_accounts w
                JOIN transactions t ON t.financial_account_id = w.id
                WHERE w.bank_balance_as_of IS NOT NULL
                  AND t.status = 'confirmed' AND t.deleted_at IS NULL
                  AND t.source = 'notification'
                  AND t.balance_after_cents IS NOT NULL
                  AND t.bank_transacted_at IS NOT NULL
                  AND t.transacted_at = w.bank_balance_as_of
                ORDER BY w.id, (t.balance_after_cents = w.balance_cents) DESC, t.bank_received_at DESC
            ) pick
            WHERE a.id = pick.wallet_id;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bank_package_name",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "bank_received_at",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "bank_transacted_at",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "bank_balance_received_at",
                table: "financial_accounts");

            migrationBuilder.DropColumn(
                name: "bank_balance_transaction_id",
                table: "financial_accounts");
        }
    }
}
