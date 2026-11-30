using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Gộp main vào dev/tuan: hai nhánh cùng lấy bit 23. Main giữ bit 23 (HandleDataRequests) và 24 (đã cấp ở AddDataSubjectRequests);
    /// ManageAgentContent chuyển sang bit 25 (33554432). Không bỏ bit 23: sau gộp nó là HandleDataRequests mà hai vai trò này đều có mặc định.
    /// </summary>
    public partial class MoveAgentContentCapabilityBit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities | 33554432, updated_at = now() WHERE role_id IN (2, 3);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities & ~33554432, updated_at = now() WHERE role_id IN (2, 3);");
        }
    }
}
