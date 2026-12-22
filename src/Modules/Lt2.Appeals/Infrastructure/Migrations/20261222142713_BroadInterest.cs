using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BroadInterest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "broad_interest",
                schema: "appeals",
                table: "bill_record",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "broad_interest_by",
                schema: "appeals",
                table: "bill_record",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "broad_interest_reason",
                schema: "appeals",
                table: "bill_record",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "broad_interest_tried_at",
                schema: "appeals",
                table: "bill_record",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "broad_interest",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "broad_interest_by",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "broad_interest_reason",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "broad_interest_tried_at",
                schema: "appeals",
                table: "bill_record");
        }
    }
}
