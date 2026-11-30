using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GrantAgentContentCapabilities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // DB đang chạy main (đã có AddDataSubjectRequests) dùng bit 18/19/23 theo nghĩa của main (ViewProductKpi, MaintainCatalog,
            // HandleDataRequests) và đã có đủ quyền mặc định; chạy migration này ở đó chỉ ghi đè quyền Admin chỉnh tay. EF chạy nó dù mốc cũ hơn,
            // nên tự bỏ qua. DB đi theo thứ tự mốc (dev, DB mới) chạy nó TRƯỚC AddDataSubjectRequests nên giữ hành vi cũ.
            // Quyền mới ManageAgentContent (1 << 18 = 262144) mặc định cho Staff (role_id 2) và OpsManager (3); ApproveAgentContent (1 << 19 = 524288) chỉ OpsManager.
            // RolePermissionSeeder không ghi đè hàng đã có, nên không cấp ở đây thì người đang soạn/duyệt tri thức bị 403 âm thầm cho tới khi Admin tick tay.
            // Số viết cứng để migration không đổi nghĩa nếu enum đổi về sau.
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities | 262144, updated_at = now() WHERE role_id = 2 AND NOT EXISTS (SELECT 1 FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '20261128095124_AddDataSubjectRequests');");
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities | 786432, updated_at = now() WHERE role_id = 3 AND NOT EXISTS (SELECT 1 FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '20261128095124_AddDataSubjectRequests');");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities & ~786432, updated_at = now() WHERE role_id IN (2, 3);");

        }
    }
}
