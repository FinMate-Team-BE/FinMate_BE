using FinMate.Tests.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinMate.Tests.Integration.BusinessConfig;

/// <summary>
/// DB đang chạy <c>main</c> đã có <c>AddLoanReminders</c> (cho phép và tạo cảnh báo <c>loan_due</c>). Khi nâng cấp, EF chạy các migration còn
/// thiếu của nhánh này dù mốc thời gian của chúng CŨ hơn, nên <c>AddGoldPricesAndGoalMarketTopic</c> đặt lại CHECK trên dữ liệu đã có <c>loan_due</c>.
/// Test dựng DB mới từ đầu không bắt được vì khi đó migration này chạy trước.
/// </summary>
public class UpgradeFromMainKeepsAlertKindsTests : IClassFixture<ReceiptScanDbFixture>
{
    private const string Before = "20261123082334_AddFuelReleaseSourceAndNullableRegion2";
    private const string GoldPrices = "20261123092916_AddGoldPricesAndGoalMarketTopic";

    private readonly ReceiptScanDbFixture _fixture;

    public UpgradeFromMainKeepsAlertKindsTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task ADatabaseThatAlreadyHasALoanReminder_CanApplyAndRevertTheGoldPriceMigration()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"upgrade_{Guid.NewGuid():N}"));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        // Đúng danh sách của main sau AddLoanReminders, kèm một nhắc khoản vay đã tạo. Bỏ kiểm khóa ngoại để khỏi dựng người dùng ở lược đồ cũ.
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE forecast_alerts DROP CONSTRAINT chk_forecast_alerts_kind;
            ALTER TABLE forecast_alerts ADD CONSTRAINT chk_forecast_alerts_kind CHECK (kind IN ('low_balance','budget_risk','bill_due','bill_status_check','income_late','price_change','anomaly','group_budget','group_goal','market_change','listener_health','group_fund_negative','group_fund_removed','purchase_reminder','weekly_digest','group_debt_reminder','group_approval_req','group_approval_res','loan_due'));
            SET session_replication_role = replica;
            INSERT INTO forecast_alerts (id, user_id, kind, dedup_key, title, body, data, status, scheduled_for, created_at)
            VALUES (gen_random_uuid(), gen_random_uuid(), 'loan_due', 'loan_due:test', 't', 'b', '{{}}', 'pending', now(), now());
            SET session_replication_role = DEFAULT;
            """);

        Task<int> LoanReminders() => db.Database
            .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM forecast_alerts WHERE kind = 'loan_due'""").SingleAsync();

        await migrator.MigrateAsync(GoldPrices);
        (await LoanReminders()).Should().Be(1);

        await migrator.MigrateAsync(Before);
        (await LoanReminders()).Should().Be(1);
    }
}
