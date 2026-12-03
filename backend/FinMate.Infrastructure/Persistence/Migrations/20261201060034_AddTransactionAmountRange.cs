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
            // Cố ý để trống (Greptile PR #55): CHECK chk_transactions_amount_range chuyển sang RequireBankEventKeyOnNotifications, sau bước dọn dòng
            // vượt trần và điền khoá sự kiện. CHECK NOT VALID vẫn được kiểm ở mọi UPDATE, nên thêm nó ở đây làm UPDATE điền khoá ở migration sau vấp
            // vào nháp cũ vượt trần. Giữ migration (rỗng) để thứ tự và model snapshot không đổi.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
