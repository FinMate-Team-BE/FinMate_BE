using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireBankEventKeyOnNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dòng notification cũ chưa có khoá (không có log thông báo, nên backfill của AddBankEventKey bỏ qua): khoá = transacted_at. Vị từ
            // "đã gồm" đọc đúng giá trị này ở nhánh dòng cũ (BankTransactedAt ?? TransactedAt, không có lúc nhận → so nghiêm), nên hành vi không đổi.
            // Bắt buộc làm TRƯỚC: Postgres kiểm CHECK NOT VALID ở mọi UPDATE, nên một dòng cũ thiếu khoá sẽ làm mọi lần sửa nó lỗi.
            migrationBuilder.Sql(
                "UPDATE transactions SET bank_transacted_at = transacted_at WHERE source = 'notification' AND bank_transacted_at IS NULL;");
            migrationBuilder.Sql(
                "ALTER TABLE transactions ADD CONSTRAINT chk_transactions_bank_event_key CHECK (source <> 'notification' OR bank_transacted_at IS NOT NULL) NOT VALID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_transactions_bank_event_key",
                table: "transactions");
        }
    }
}
