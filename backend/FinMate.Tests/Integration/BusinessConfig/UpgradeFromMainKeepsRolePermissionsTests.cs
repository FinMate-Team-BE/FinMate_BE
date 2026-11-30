using FinMate.Tests.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// DB đang chạy <c>main</c> đã dùng bit 18 cho <c>ViewProductKpi</c>, bit 19 cho <c>MaintainCatalog</c> và bit 23 cho <c>HandleDataRequests</c>.
/// Khi nâng cấp, EF chạy hai migration quyền của <c>dev/tuan</c> dù mốc của chúng CŨ hơn; hai migration đó hiểu bit 18/23 theo nghĩa cũ của
/// nhánh dev (quyền tri thức), nên không được động vào quyền Admin đã chỉnh tay. DB đi theo thứ tự của nhánh dev thì giữ hành vi cũ.
/// </summary>
public class UpgradeFromMainKeepsRolePermissionsTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string GrantAgentContent = "20261123070906_GrantAgentContentCapabilities";
    private const string RealignAgentContent = "20261127154755_RealignAgentContentCapabilities";
    private const string GrantCommunity = "20261128100000_GrantCommunityAndSubscriptionCapabilities";
    private const string MoveAgentContentBit = "20261130091301_MoveAgentContentCapabilityBit";
    private const string BeforeGrantAgentContent = "20261121041731_AddGroupJoinCode";

    // Quyền mặc định của main (RolePermissionSeeder trên main 56dbfe86), đo trên DB seed thật.
    private const long MainStaff = 9977887;
    private const long MainManager = 33552383;
    private const long ModerateCommunity = 1L << 14;
    private const long ViewProductKpi = 1L << 18;
    private const long HandleDataRequests = 1L << 23;
    private const long ManageAgentContent = 1L << 25;

    private readonly ReceiptScanDbFixture _fixture;

    public UpgradeFromMainKeepsRolePermissionsTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    /// <summary>
    /// DB ở trạng thái main: mọi migration của main đã chạy, còn bốn migration quyền của dev/tuan thì chưa (EF sẽ chạy chúng theo thứ tự mốc).
    /// Các migration khác của dev/tuan chỉ thêm lược đồ, không đụng role_permissions, nên để sẵn không làm sai phép thử.
    /// </summary>
    private async Task<(Microsoft.EntityFrameworkCore.DbContext Db, IMigrator Migrator)> MainStateAsync(long staff, long manager)
    {
        var db = _fixture.NewContext(_fixture.ConnectionStringFor($"upgrade_rp_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();
        await db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" IN ({GrantAgentContent}, {RealignAgentContent}, {GrantCommunity}, {MoveAgentContentBit})""");
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO role_permissions (role_id, capabilities, updated_at) VALUES (2, {staff}, now()), (3, {manager}, now())");
        return (db, migrator);
    }

    private static Task<long> CapabilitiesOf(Microsoft.EntityFrameworkCore.DbContext db, int roleId) => db.Database
        .SqlQuery<long>($"""SELECT capabilities AS "Value" FROM role_permissions WHERE role_id = {roleId}""").SingleAsync();

    [Fact]
    public async Task WithMainDefaults_TheUpgradeOnlyAddsManageAgentContent()
    {
        var (db, migrator) = await MainStateAsync(MainStaff, MainManager);
        await using var _ = db;

        await migrator.MigrateAsync();

        (await CapabilitiesOf(db, 2)).Should().Be(MainStaff | ManageAgentContent);
        (await CapabilitiesOf(db, 3)).Should().Be(MainManager | ManageAgentContent);
    }

    [Fact]
    public async Task WithHandEditedPermissions_TheUpgradeKeepsTheAdminsChoices()
    {
        // Admin đã cấp KPI cho Staff, và gỡ quyền xử lý yêu cầu dữ liệu cá nhân cùng quyền kiểm duyệt cộng đồng của OpsManager.
        var staff = MainStaff | ViewProductKpi;
        var manager = MainManager & ~HandleDataRequests & ~ModerateCommunity;
        var (db, migrator) = await MainStateAsync(staff, manager);
        await using var _ = db;

        await migrator.MigrateAsync();

        (await CapabilitiesOf(db, 2)).Should().Be(staff | ManageAgentContent, "Staff giữ ViewProductKpi Admin đã cấp");
        var upgradedManager = await CapabilitiesOf(db, 3);
        (upgradedManager & HandleDataRequests).Should().Be(0, "không cấp lại quyền yêu cầu dữ liệu cá nhân Admin đã gỡ");
        // Đánh đổi có chủ ý (pentest #12): GrantCommunityAndSubscriptionCapabilities không phân biệt được "Admin gỡ" với "chưa từng được cấp"
        // trên DB tạo trước 6/11, nên vẫn cấp lại ModerateCommunity.
        upgradedManager.Should().Be(manager | ModerateCommunity | ManageAgentContent);
    }

    [Fact]
    public async Task InTheDevBranchOrder_TheTwoMigrationsStillGrantAsBefore()
    {
        // Môi trường đi theo thứ tự của dev/tuan (chưa có migration KPI/DSAR của main khi hai migration này chạy): hành vi cũ không đổi.
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"upgrade_rp_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeGrantAgentContent);
        const long staff = 1000, manager = 2000;
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO role_permissions (role_id, capabilities, updated_at) VALUES (2, {staff}, now()), (3, {manager}, now())");

        await migrator.MigrateAsync(GrantAgentContent);
        (await CapabilitiesOf(db, 2)).Should().Be(staff | 262144);
        (await CapabilitiesOf(db, 3)).Should().Be(manager | 786432);

        // Giữa hai migration, EF chạy AddViewProductKpiCapability (OpsManager +bit 18) và AddCatalogAndForecastConfigCapabilities
        // (Staff +1572864, OpsManager +7864320) của main. Realign vẫn phải chạy: nó gỡ bit 18 (nay là ViewProductKpi) mà Grant cấp nhầm cho Staff.
        await migrator.MigrateAsync(RealignAgentContent);
        (await CapabilitiesOf(db, 2)).Should().Be(staff | 1572864 | HandleDataRequests);
        (await CapabilitiesOf(db, 3)).Should().Be(manager | 786432 | ViewProductKpi | 7864320 | HandleDataRequests);
    }
}
