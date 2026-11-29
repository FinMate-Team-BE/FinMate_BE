using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserCostDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_cost_declarations",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debt_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    fixed_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    irregular_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    saving_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    saving_amount_cents = table.Column<long>(type: "bigint", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_cost_declarations", x => x.user_id);
                    table.CheckConstraint("chk_user_cost_declarations_saving", "saving_amount_cents IS NULL OR saving_amount_cents >= 0");
                    table.ForeignKey(
                        name: "FK_user_cost_declarations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_cost_declarations");
        }
    }
}
