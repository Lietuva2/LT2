using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConclusionOpinions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "day",
                schema: "parliament",
                table: "conclusion_document",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "opinions_version",
                schema: "parliament",
                table: "conclusion_document",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "conclusions_sought_at",
                schema: "parliament",
                table: "bill",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "conclusion_opinion",
                schema: "parliament",
                columns: table => new
                {
                    document_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    makers = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    proposed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    part = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    opinion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conclusion_opinion", x => new { x.document_id, x.position });
                    table.ForeignKey(
                        name: "fk_conclusion_opinion_conclusion_document_document_id",
                        column: x => x.document_id,
                        principalSchema: "parliament",
                        principalTable: "conclusion_document",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conclusion_document_bill_number",
                schema: "parliament",
                table: "conclusion_document",
                column: "bill_number");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conclusion_opinion",
                schema: "parliament");

            migrationBuilder.DropIndex(
                name: "ix_conclusion_document_bill_number",
                schema: "parliament",
                table: "conclusion_document");

            migrationBuilder.DropColumn(
                name: "day",
                schema: "parliament",
                table: "conclusion_document");

            migrationBuilder.DropColumn(
                name: "opinions_version",
                schema: "parliament",
                table: "conclusion_document");

            migrationBuilder.DropColumn(
                name: "conclusions_sought_at",
                schema: "parliament",
                table: "bill");
        }
    }
}
