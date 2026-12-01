using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionAmountRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // NOT VALID (review 2026-12-01, G3): dòng mới bị kiểm ngay, dòng cũ thì chưa, để migration không hỏng trên DB có dữ liệu cũ vượt trần.
            // Sau khi đếm trên DB thật ra 0 dòng vi phạm: ALTER TABLE transactions VALIDATE CONSTRAINT chk_transactions_amount_range;
            migrationBuilder.Sql(
                "ALTER TABLE transactions ADD CONSTRAINT chk_transactions_amount_range CHECK (amount_cents > 0 AND amount_cents <= 100000000000) NOT VALID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_transactions_amount_range",
                table: "transactions");
        }
    }
}
