using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GroupB2ReviewFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Phase 105 (#10): đếm dòng vi phạm trước khi thêm ràng buộc. Khác 0 thì dừng và rollback cả migration, không sửa dữ liệu
            // tự động: ai đó phải xem từng dòng. Câu đếm chỉ-đọc tương ứng nằm trong TASKS Phase 105 để chạy trên production trước khi deploy.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    self_settlements bigint;
                    duplicate_splits bigint;
                    duplicate_results bigint;
                BEGIN
                    SELECT count(*) INTO self_settlements FROM group_settlements WHERE from_user_id = to_user_id;
                    SELECT count(*) INTO duplicate_splits FROM (
                        SELECT 1 FROM group_bill_splits WHERE user_id IS NOT NULL GROUP BY bill_id, user_id HAVING count(*) > 1) d;
                    SELECT count(*) INTO duplicate_results FROM (
                        SELECT 1 FROM group_approvals WHERE result_id IS NOT NULL GROUP BY result_id HAVING count(*) > 1) d;
                    IF self_settlements + duplicate_splits + duplicate_results > 0 THEN
                        RAISE EXCEPTION 'GroupB2ReviewFixes: % self settlement(s), % duplicate bill split(s), % duplicate approval result(s); fix the data first',
                            self_settlements, duplicate_splits, duplicate_results;
                    END IF;
                END $$;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                table: "group_settlements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "uq_group_settlements_client_request",
                table: "group_settlements",
                columns: new[] { "group_id", "from_user_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "chk_group_settlements_parties",
                table: "group_settlements",
                sql: "from_user_id IS NULL OR to_user_id IS NULL OR from_user_id <> to_user_id");

            migrationBuilder.CreateIndex(
                name: "uq_group_bill_splits_bill_user",
                table: "group_bill_splits",
                columns: new[] { "bill_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_group_approvals_result_id",
                table: "group_approvals",
                column: "result_id",
                unique: true,
                filter: "result_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_group_settlements_client_request",
                table: "group_settlements");

            migrationBuilder.DropCheckConstraint(
                name: "chk_group_settlements_parties",
                table: "group_settlements");

            migrationBuilder.DropIndex(
                name: "uq_group_bill_splits_bill_user",
                table: "group_bill_splits");

            migrationBuilder.DropIndex(
                name: "uq_group_approvals_result_id",
                table: "group_approvals");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "group_settlements");
        }
    }
}
