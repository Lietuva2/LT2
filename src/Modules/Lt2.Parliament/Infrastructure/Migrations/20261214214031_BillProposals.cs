using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bill_proposal",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    registered_on = table.Column<DateOnly>(type: "date", nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    withdrawn = table.Column<bool>(type: "boolean", nullable: false),
                    institution = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_proposal", x => x.id);
                    table.ForeignKey(
                        name: "fk_bill_proposal_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "bill_proposal_author",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_proposal_author", x => new { x.proposal_id, x.position });
                    table.ForeignKey(
                        name: "fk_bill_proposal_author_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bill_proposal_author_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_bill_id_registered_on",
                schema: "parliament",
                table: "bill_proposal",
                columns: new[] { "bill_id", "registered_on" });

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_author_person_id",
                schema: "parliament",
                table: "bill_proposal_author",
                column: "person_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bill_proposal_author",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "bill_proposal",
                schema: "parliament");
        }
    }
}
