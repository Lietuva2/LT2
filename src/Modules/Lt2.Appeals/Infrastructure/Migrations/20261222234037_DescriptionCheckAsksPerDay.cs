using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DescriptionCheckAsksPerDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_description_check_attempt_tried_at",
                schema: "appeals",
                table: "description_check_attempt");

            migrationBuilder.AddColumn<DateOnly>(
                name: "asked_on",
                schema: "appeals",
                table: "description_check_attempt",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "asks",
                schema: "appeals",
                table: "description_check_attempt",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // The provider was asked: that day's number stays used, so a deploy does not give the day a second one.
            migrationBuilder.Sql(
                """
                UPDATE appeals.description_check_attempt
                SET asked_on = (tried_at AT TIME ZONE 'Europe/Vilnius')::date, asks = 1
                WHERE asked_provider;
                """);

            migrationBuilder.DropColumn(
                name: "asked_provider",
                schema: "appeals",
                table: "description_check_attempt");

            migrationBuilder.CreateIndex(
                name: "ix_description_check_attempt_asked_on",
                schema: "appeals",
                table: "description_check_attempt",
                column: "asked_on");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_description_check_attempt_asked_on",
                schema: "appeals",
                table: "description_check_attempt");

            migrationBuilder.DropColumn(
                name: "asked_on",
                schema: "appeals",
                table: "description_check_attempt");

            migrationBuilder.DropColumn(
                name: "asks",
                schema: "appeals",
                table: "description_check_attempt");

            migrationBuilder.AddColumn<bool>(
                name: "asked_provider",
                schema: "appeals",
                table: "description_check_attempt",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_description_check_attempt_tried_at",
                schema: "appeals",
                table: "description_check_attempt",
                column: "tried_at");
        }
    }
}
