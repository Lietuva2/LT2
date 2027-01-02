using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "related_bills",
                schema: "appeals",
                table: "bill_record",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<List<string>>(
                name: "tags",
                schema: "appeals",
                table: "bill_record",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "tags_by",
                schema: "appeals",
                table: "bill_record",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "tags_tried_at",
                schema: "appeals",
                table: "bill_record",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "tag_rename",
                schema: "appeals",
                columns: table => new
                {
                    from_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    to_tag = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    renamed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tag_rename", x => x.from_key);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tag_rename",
                schema: "appeals");

            migrationBuilder.DropColumn(
                name: "related_bills",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "tags",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "tags_by",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "tags_tried_at",
                schema: "appeals",
                table: "bill_record");
        }
    }
}
