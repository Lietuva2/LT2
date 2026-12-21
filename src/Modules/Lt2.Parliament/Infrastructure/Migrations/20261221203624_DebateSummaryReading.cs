using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DebateSummaryReading : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "stenogram_url",
                schema: "parliament",
                table: "sitting",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "debate_attempt",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate_attempt", x => x.agenda_item_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_debate_attempt_tried_at",
                schema: "parliament",
                table: "debate_attempt",
                column: "tried_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "debate_attempt",
                schema: "parliament");

            migrationBuilder.DropColumn(
                name: "stenogram_url",
                schema: "parliament",
                table: "sitting");
        }
    }
}
