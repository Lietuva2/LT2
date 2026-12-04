using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DigestCommittees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "committee",
                schema: "notify",
                table: "digest_item",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "committee_day",
                schema: "notify",
                table: "digest_item",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "committee_name",
                schema: "notify",
                table: "digest_item",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "committee_only",
                schema: "notify",
                table: "digest_item",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "committee_starts_at",
                schema: "notify",
                table: "digest_item",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "committee",
                schema: "notify",
                table: "digest_item");

            migrationBuilder.DropColumn(
                name: "committee_day",
                schema: "notify",
                table: "digest_item");

            migrationBuilder.DropColumn(
                name: "committee_name",
                schema: "notify",
                table: "digest_item");

            migrationBuilder.DropColumn(
                name: "committee_only",
                schema: "notify",
                table: "digest_item");

            migrationBuilder.DropColumn(
                name: "committee_starts_at",
                schema: "notify",
                table: "digest_item");
        }
    }
}
