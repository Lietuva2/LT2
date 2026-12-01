using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SittingPlannedTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "starts_at",
                schema: "parliament",
                table: "sitting",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "planned_ends_at",
                schema: "parliament",
                table: "sitting",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "planned_starts_at",
                schema: "parliament",
                table: "sitting",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "listed",
                schema: "parliament",
                table: "agenda_item",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "planned_ends_at",
                schema: "parliament",
                table: "sitting");

            migrationBuilder.DropColumn(
                name: "planned_starts_at",
                schema: "parliament",
                table: "sitting");

            migrationBuilder.DropColumn(
                name: "listed",
                schema: "parliament",
                table: "agenda_item");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "starts_at",
                schema: "parliament",
                table: "sitting",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }
    }
}
