using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConfirmedPersons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "confirmed_against",
                schema: "appeals",
                table: "bill_record",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "confirmed_for",
                schema: "appeals",
                table: "bill_record",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "confirmed_person",
                schema: "appeals",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_person", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "confirmed_state",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    left = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_state", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "confirmed_support",
                schema: "appeals",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supporters = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_support", x => x.proposal_id);
                    table.ForeignKey(
                        name: "fk_confirmed_support_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_confirmed_support_record_id",
                schema: "appeals",
                table: "confirmed_support",
                column: "record_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "confirmed_person",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "confirmed_state",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "confirmed_support",
                schema: "appeals");

            migrationBuilder.DropColumn(
                name: "confirmed_against",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "confirmed_for",
                schema: "appeals",
                table: "bill_record");
        }
    }
}
