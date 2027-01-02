using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillPackageRead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "related_read_at",
                schema: "appeals",
                table: "bill_record",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "related_tried_at",
                schema: "appeals",
                table: "bill_record",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "related_read_at",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "related_tried_at",
                schema: "appeals",
                table: "bill_record");
        }
    }
}
