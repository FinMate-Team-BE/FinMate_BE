using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankEventExpressionIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // F7: HasConfirmedNewerAsync so COALESCE(bank_transacted_at, transacted_at) trên vế nguồn HOẶC vế đích. Index cũ theo cột trần chỉ
            // dùng được cột đầu; hai index theo đúng biểu thức cho Postgres gộp hai nhánh bằng BitmapOr. EF không mô tả được index theo biểu
            // thức nên chúng không có trong model (TransactionConfiguration ghi lại điều này).
            migrationBuilder.DropIndex(
                name: "ix_transactions_account_bank_event",
                table: "transactions");

            migrationBuilder.Sql("""
                CREATE INDEX ix_transactions_account_bank_event
                    ON transactions (financial_account_id, (COALESCE(bank_transacted_at, transacted_at)))
                    WHERE status = 'confirmed' AND deleted_at IS NULL;
                CREATE INDEX ix_transactions_counter_bank_event
                    ON transactions (counter_account_id, (COALESCE(bank_transacted_at, transacted_at)))
                    WHERE status = 'confirmed' AND deleted_at IS NULL AND counter_account_id IS NOT NULL;
                """);

            // F8: index thường cũ trùng cột với uq_notification_logs_user_content_hash (status <> 'ignored'); giờ chỉ còn phần log Ignored.
            migrationBuilder.DropIndex(
                name: "idx_notification_logs_user_content_hash",
                table: "notification_logs");

            migrationBuilder.CreateIndex(
                name: "idx_notification_logs_user_content_hash",
                table: "notification_logs",
                columns: new[] { "user_id", "content_hash" },
                filter: "status = 'ignored'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "idx_notification_logs_user_content_hash",
                table: "notification_logs");

            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS ix_transactions_counter_bank_event;
                DROP INDEX IF EXISTS ix_transactions_account_bank_event;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_transactions_account_bank_event",
                table: "transactions",
                columns: new[] { "financial_account_id", "bank_transacted_at", "bank_received_at" },
                filter: "status = 'confirmed' AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "idx_notification_logs_user_content_hash",
                table: "notification_logs",
                columns: new[] { "user_id", "content_hash" });
        }
    }
}
