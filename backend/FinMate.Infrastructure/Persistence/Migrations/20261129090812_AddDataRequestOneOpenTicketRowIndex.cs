using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataRequestOneOpenTicketRowIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ux_data_subject_requests_user_open_ticket",
                table: "data_subject_requests",
                column: "user_id",
                unique: true,
                filter: "status = 'open' AND source = 'ticket' AND user_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_data_subject_requests_user_open_ticket",
                table: "data_subject_requests");
        }
    }
}
