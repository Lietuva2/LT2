using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillInitiator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "initiators_read_at",
                schema: "parliament",
                table: "bill",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "initiators_sought_at",
                schema: "parliament",
                table: "bill",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bill_initiator",
                schema: "parliament",
                columns: table => new
                {
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_initiator", x => new { x.bill_id, x.position });
                    table.ForeignKey(
                        name: "fk_bill_initiator_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bill_initiator_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_initiator_person_id",
                schema: "parliament",
                table: "bill_initiator",
                column: "person_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bill_initiator",
                schema: "parliament");

            migrationBuilder.DropColumn(
                name: "initiators_read_at",
                schema: "parliament",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "initiators_sought_at",
                schema: "parliament",
                table: "bill");
        }
    }
}
