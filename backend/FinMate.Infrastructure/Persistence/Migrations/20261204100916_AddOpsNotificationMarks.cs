using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpsNotificationMarks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ops_notification_marks",
                columns: table => new
                {
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    marked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ops_notification_marks", x => new { x.kind, x.entity_id });
                });

            // Môi trường đã chạy hai job theo cách cũ (dò hộp thư chuông): lấy lần báo gần nhất làm dấu, để không báo lại ca và đề xuất đã báo.
            // Với đề xuất chỉ lấy thông báo tạo sau mốc hết hạn: approval_problem còn dùng cho "đã duyệt mà không chạy được".
            migrationBuilder.Sql("""
                INSERT INTO ops_notification_marks (kind, entity_id, marked_at)
                SELECT 'ticket_overdue', n.related_entity_id, max(n.created_at)
                FROM ops_notifications n
                WHERE n.type = 'ticket_overdue' AND n.related_entity_id IS NOT NULL
                GROUP BY n.related_entity_id;

                INSERT INTO ops_notification_marks (kind, entity_id, marked_at)
                SELECT 'approval_expired', a.id, max(n.created_at)
                FROM ops_notifications n
                JOIN ops_approval_requests a ON a.id = n.related_entity_id
                WHERE n.type = 'approval_problem' AND n.created_at >= a.expires_at
                GROUP BY a.id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ops_notification_marks");
        }
    }
}
