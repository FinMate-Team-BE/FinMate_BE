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
            // Thứ tự cố định (Greptile PR #55): CHECK NOT VALID vẫn được kiểm ở mọi UPDATE, nên dọn và điền dữ liệu cũ TRƯỚC khi thêm hai CHECK.
            //
            // 1. Giao dịch ĐÃ XÁC NHẬN vượt trần (0, 100 tỷ]: đã tác động số dư, không tự sửa tiền. Dừng deploy kèm số dòng; xử lý tay rồi chạy lại.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE n bigint;
                BEGIN
                    SELECT count(*) INTO n FROM transactions
                    WHERE status = 'confirmed' AND (amount_cents <= 0 OR amount_cents > 100000000000);
                    IF n > 0 THEN
                        RAISE EXCEPTION 'FinMate: % giao dịch đã xác nhận có số tiền ngoài (0, 100 tỷ]. Xử lý tay trước khi deploy (xem mô tả PR #55, "Việc cần làm khi deploy").', n;
                    END IF;
                END $$;
                """);

            // 2. NHÁP vượt trần: chưa tác động số dư, nên xoá mềm (không đụng ví). Ghi số dòng ra log migration.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE n bigint;
                BEGIN
                    UPDATE transactions SET deleted_at = now(), updated_at = now()
                    WHERE status = 'draft' AND deleted_at IS NULL AND (amount_cents <= 0 OR amount_cents > 100000000000);
                    GET DIAGNOSTICS n = ROW_COUNT;
                    RAISE NOTICE 'FinMate: đã xoá mềm % nháp có số tiền ngoài (0, 100 tỷ].', n;
                END $$;
                """);

            // 3. Dòng notification cũ chưa có khoá (không có log, nên backfill của AddBankEventKey bỏ qua): khoá = transacted_at. Vị từ "đã gồm" đọc
            //    đúng giá trị này ở nhánh dòng cũ (BankTransactedAt ?? TransactedAt, không có lúc nhận → so nghiêm), nên hành vi không đổi.
            migrationBuilder.Sql(
                "UPDATE transactions SET bank_transacted_at = transacted_at WHERE source = 'notification' AND bank_transacted_at IS NULL;");

            // 4. Hai CHECK, NOT VALID: dòng mới bị kiểm ngay; VALIDATE sau khi đếm trên DB thật.
            migrationBuilder.Sql(
                "ALTER TABLE transactions ADD CONSTRAINT chk_transactions_amount_range CHECK (amount_cents > 0 AND amount_cents <= 100000000000) NOT VALID;");
            migrationBuilder.Sql(
                "ALTER TABLE transactions ADD CONSTRAINT chk_transactions_bank_event_key CHECK (source <> 'notification' OR bank_transacted_at IS NOT NULL) NOT VALID;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_transactions_bank_event_key",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "chk_transactions_amount_range",
                table: "transactions");
        }
    }
}
