using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataSubjectRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "data_subject_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ack_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    complete_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rule_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    assignee_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: true),
                    deletion_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    export_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ack_due_soon_notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ack_overdue_notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    complete_due_soon_notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    complete_overdue_notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_data_subject_requests", x => x.id);
                    table.CheckConstraint("ck_data_subject_requests_closed", "(status = 'open') = (completed_at IS NULL)");
                    table.CheckConstraint("ck_data_subject_requests_outcome", "outcome IS NULL OR outcome IN ('fulfilled','unverifiable','not_a_request','duplicate','customer_withdrew','deletion_cancelled')");
                    table.CheckConstraint("ck_data_subject_requests_outcome_when_closed", "(status = 'open') = (outcome IS NULL)");
                    table.CheckConstraint("ck_data_subject_requests_source", "source IN ('app_export','app_deletion','ticket','staff','backfill')");
                    table.CheckConstraint("ck_data_subject_requests_status", "status IN ('open','completed','rejected','withdrawn')");
                    table.CheckConstraint("ck_data_subject_requests_type", "type IN ('access','erasure','other')");
                    table.ForeignKey(
                        name: "FK_data_subject_requests_data_deletion_requests_deletion_reque~",
                        column: x => x.deletion_request_id,
                        principalTable: "data_deletion_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_data_subject_requests_personal_data_exports_export_id",
                        column: x => x.export_id,
                        principalTable: "personal_data_exports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_data_subject_requests_support_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "support_tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_data_subject_requests_users_assignee_user_id",
                        column: x => x.assignee_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_data_subject_requests_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "data_subject_request_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    detail = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_data_subject_request_events", x => x.id);
                    table.CheckConstraint("ck_data_subject_request_events_kind", "kind IN ('received','acknowledged','claimed','assigned','type_changed','linked','completed','rejected','withdrawn','rescheduled')");
                    table.ForeignKey(
                        name: "FK_data_subject_request_events_data_subject_requests_request_id",
                        column: x => x.request_id,
                        principalTable: "data_subject_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_data_subject_request_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_data_subject_request_events_actor_user_id",
                table: "data_subject_request_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_data_subject_request_events_request_at",
                table: "data_subject_request_events",
                columns: new[] { "request_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_data_subject_requests_assignee_user_id",
                table: "data_subject_requests",
                column: "assignee_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_data_subject_requests_created_by_user_id",
                table: "data_subject_requests",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_data_subject_requests_export",
                table: "data_subject_requests",
                column: "export_id",
                filter: "export_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_data_subject_requests_status_due",
                table: "data_subject_requests",
                columns: new[] { "status", "complete_due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_data_subject_requests_ticket",
                table: "data_subject_requests",
                column: "ticket_id",
                filter: "ticket_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_data_subject_requests_user_received",
                table: "data_subject_requests",
                columns: new[] { "user_id", "received_at" });

            migrationBuilder.CreateIndex(
                name: "ux_data_subject_requests_deletion_request",
                table: "data_subject_requests",
                column: "deletion_request_id",
                unique: true,
                filter: "deletion_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_data_subject_requests_user_open",
                table: "data_subject_requests",
                columns: new[] { "user_id", "type" },
                unique: true,
                filter: "status = 'open' AND user_id IS NOT NULL AND type IN ('access','erasure')");

            // Phase 98 (D11): RolePermissionSeeder không đụng dòng đã có, nên thêm bit vào dòng đang có ở đây.
            // HandleDataRequests = 1 << 23 = 8388608 (Staff, OpsManager); ViewDataRequestCompliance = 1 << 24 = 16777216 (OpsManager). Admin không có dòng.
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities | 8388608, updated_at = now() WHERE role_id = 2;");
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities | 25165824, updated_at = now() WHERE role_id = 3;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities & ~8388608, updated_at = now() WHERE role_id = 2;");
            migrationBuilder.Sql("UPDATE role_permissions SET capabilities = capabilities & ~25165824, updated_at = now() WHERE role_id = 3;");

            migrationBuilder.DropTable(
                name: "data_subject_request_events");

            migrationBuilder.DropTable(
                name: "data_subject_requests");
        }
    }
}
