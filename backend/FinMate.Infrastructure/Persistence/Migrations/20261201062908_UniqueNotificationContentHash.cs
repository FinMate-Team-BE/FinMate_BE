using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UniqueNotificationContentHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Review 2026-12-01 (G7): dữ liệu cũ có thể đã có hai log cùng hash (chính cuộc đua đang sửa). Không xoá log nào (giao dịch còn trỏ tới
            // log): giữ hash thật ở log tạo sớm nhất, các log sau nhận một chuỗi 64 ký tự rút từ id của chính nó, nên không còn trùng và không
            // còn khớp lần gửi lại nào. Đếm trước trên DB thật (mô tả PR, "Việc cần làm khi deploy").
            migrationBuilder.Sql(
                """
                UPDATE notification_logs n
                SET content_hash = md5(n.id::text) || md5(n.id::text || n.content_hash)
                WHERE n.status <> 'ignored'
                  AND EXISTS (
                      SELECT 1 FROM notification_logs e
                      WHERE e.user_id = n.user_id AND e.content_hash = n.content_hash AND e.status <> 'ignored'
                        AND (e.created_at, e.id) < (n.created_at, n.id));
                """);

            migrationBuilder.CreateIndex(
                name: "uq_notification_logs_user_content_hash",
                table: "notification_logs",
                columns: new[] { "user_id", "content_hash" },
                unique: true,
                filter: "status <> 'ignored'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_notification_logs_user_content_hash",
                table: "notification_logs");
        }
    }
}
