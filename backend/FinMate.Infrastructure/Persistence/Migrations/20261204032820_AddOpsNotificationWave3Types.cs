using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpsNotificationWave3Types : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_ops_notifications_type",
                table: "ops_notifications");

            migrationBuilder.AddCheckConstraint(
                name: "chk_ops_notifications_type",
                table: "ops_notifications",
                sql: "type IN ('ticket_new','ticket_assigned','ticket_escalated','approval_pending','approval_decided','incident_opened','community_report','community_image_pending','data_deletion_requested','ticket_customer_reply','access_request_decided','ticket_overdue','draft_pending_review','draft_decided','emergency_lock','ticket_escalation_handled','draft_stale','legal_draft_ready','staff_access_changed','approval_problem','data_request_due','order_needs_review','incident_resolved','maintenance_on','low_rating')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Thu hẹp danh sách loại sẽ lỗi nếu còn dòng mang loại của đợt này. Đây chỉ là chuông nội bộ (không phải dữ liệu khách hay sổ sách),
            // nên rollback xoá các dòng đó thay vì đổi sang một loại khác mang nghĩa sai.
            migrationBuilder.Sql("DELETE FROM ops_notifications WHERE type IN ('order_needs_review','incident_resolved','maintenance_on','low_rating');");

            migrationBuilder.DropCheckConstraint(
                name: "chk_ops_notifications_type",
                table: "ops_notifications");

            migrationBuilder.AddCheckConstraint(
                name: "chk_ops_notifications_type",
                table: "ops_notifications",
                sql: "type IN ('ticket_new','ticket_assigned','ticket_escalated','approval_pending','approval_decided','incident_opened','community_report','community_image_pending','data_deletion_requested','ticket_customer_reply','access_request_decided','ticket_overdue','draft_pending_review','draft_decided','emergency_lock','ticket_escalation_handled','draft_stale','legal_draft_ready','staff_access_changed','approval_problem','data_request_due')");
        }
    }
}
