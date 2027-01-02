using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PastCommittees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bill_committee",
                schema: "parliament",
                columns: table => new
                {
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    main = table.Column<bool>(type: "boolean", nullable: false),
                    sitting_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_committee", x => new { x.bill_id, x.body_id });
                    table.ForeignKey(
                        name: "fk_bill_committee_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bill_committee_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "past_committee_sitting",
                schema: "parliament",
                columns: table => new
                {
                    seimas_id = table.Column<long>(type: "bigint", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_past_committee_sitting", x => new { x.seimas_id, x.body_id });
                    table.ForeignKey(
                        name: "fk_past_committee_sitting_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_committee_body_id",
                schema: "parliament",
                table: "bill_committee",
                column: "body_id");

            migrationBuilder.CreateIndex(
                name: "ix_past_committee_sitting_body_id",
                schema: "parliament",
                table: "past_committee_sitting",
                column: "body_id");

            migrationBuilder.CreateIndex(
                name: "ix_past_committee_sitting_starts_at",
                schema: "parliament",
                table: "past_committee_sitting",
                column: "starts_at",
                filter: "read_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bill_committee",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "past_committee_sitting",
                schema: "parliament");
        }
    }
}
