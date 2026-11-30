using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataRequestTicketClosedEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_request_events_kind",
                table: "data_subject_request_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_request_events_kind",
                table: "data_subject_request_events",
                sql: "kind IN ('received','acknowledged','claimed','assigned','type_changed','linked','completed','rejected','withdrawn','rescheduled','ticket_closed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_data_subject_request_events_kind",
                table: "data_subject_request_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_data_subject_request_events_kind",
                table: "data_subject_request_events",
                sql: "kind IN ('received','acknowledged','claimed','assigned','type_changed','linked','completed','rejected','withdrawn','rescheduled')");
        }
    }
}
