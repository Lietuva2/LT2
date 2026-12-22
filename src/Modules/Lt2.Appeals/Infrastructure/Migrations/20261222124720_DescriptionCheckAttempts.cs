using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DescriptionCheckAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "description_check_attempt",
                schema: "appeals",
                columns: table => new
                {
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    retry_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    findings = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_description_check_attempt", x => x.bill_number);
                });

            migrationBuilder.CreateIndex(
                name: "ix_description_check_attempt_tried_at",
                schema: "appeals",
                table: "description_check_attempt",
                column: "tried_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "description_check_attempt",
                schema: "appeals");
        }
    }
}
