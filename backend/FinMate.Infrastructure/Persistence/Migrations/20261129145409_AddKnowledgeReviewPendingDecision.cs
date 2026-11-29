using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeReviewPendingDecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pending_at",
                table: "knowledge_reviews",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pending_by",
                table: "knowledge_reviews",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pending_note",
                table: "knowledge_reviews",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pending_status",
                table: "knowledge_reviews",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "knowledge_reviews",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddCheckConstraint(
                name: "chk_knowledge_reviews_pending",
                table: "knowledge_reviews",
                sql: "pending_status IS NULL OR (pending_status IN ('approved','rejected','retired') AND pending_by IS NOT NULL AND pending_at IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_knowledge_reviews_pending",
                table: "knowledge_reviews");

            migrationBuilder.DropColumn(
                name: "pending_at",
                table: "knowledge_reviews");

            migrationBuilder.DropColumn(
                name: "pending_by",
                table: "knowledge_reviews");

            migrationBuilder.DropColumn(
                name: "pending_note",
                table: "knowledge_reviews");

            migrationBuilder.DropColumn(
                name: "pending_status",
                table: "knowledge_reviews");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "knowledge_reviews");
        }
    }
}
