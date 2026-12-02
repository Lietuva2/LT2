using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgeReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "payment_details",
                schema: "identity",
                table: "pledge_campaign",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "keep_until",
                schema: "identity",
                table: "pledge",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reminded_at",
                schema: "identity",
                table: "pledge",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_keep_until",
                schema: "identity",
                table: "pledge",
                column: "keep_until");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pledge_keep_until",
                schema: "identity",
                table: "pledge");

            migrationBuilder.DropColumn(
                name: "payment_details",
                schema: "identity",
                table: "pledge_campaign");

            migrationBuilder.DropColumn(
                name: "keep_until",
                schema: "identity",
                table: "pledge");

            migrationBuilder.DropColumn(
                name: "reminded_at",
                schema: "identity",
                table: "pledge");
        }
    }
}
