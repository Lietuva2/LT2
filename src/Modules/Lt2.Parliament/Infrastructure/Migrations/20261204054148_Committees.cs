using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Committees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "lead_committee_id",
                schema: "parliament",
                table: "bill",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "committee_conclusion",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    consensus = table.Column<bool>(type: "boolean", nullable: false),
                    votes_for = table.Column<int>(type: "integer", nullable: true),
                    votes_against = table.Column<int>(type: "integer", nullable: true),
                    votes_abstain = table.Column<int>(type: "integer", nullable: true),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_conclusion", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_conclusion_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_conclusion_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_entry",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: false),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    added = table.Column<int>(type: "integer", nullable: false),
                    changed = table.Column<int>(type: "integer", nullable: false),
                    removed = table.Column<int>(type: "integer", nullable: false),
                    created_bills = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_entry", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_entry_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_sitting",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    room = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    closed = table.Column<bool>(type: "boolean", nullable: false),
                    remote = table.Column<bool>(type: "boolean", nullable: false),
                    extraordinary = table.Column<bool>(type: "boolean", nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_sitting", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_sitting_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_item",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_item_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_item_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_item_committee_entries_entry_id",
                        column: x => x.entry_id,
                        principalSchema: "parliament",
                        principalTable: "committee_entry",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_lead_committee_id",
                schema: "parliament",
                table: "bill",
                column: "lead_committee_id");

            migrationBuilder.CreateIndex(
                name: "ix_committee_conclusion_bill_id_body_id_day",
                schema: "parliament",
                table: "committee_conclusion",
                columns: new[] { "bill_id", "body_id", "day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_conclusion_body_id_day",
                schema: "parliament",
                table: "committee_conclusion",
                columns: new[] { "body_id", "day" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_entry_body_id_day_entered_at",
                schema: "parliament",
                table: "committee_entry",
                columns: new[] { "body_id", "day", "entered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_entry_entered_at",
                schema: "parliament",
                table: "committee_entry",
                column: "entered_at");

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_bill_id_gone_at",
                schema: "parliament",
                table: "committee_item",
                columns: new[] { "bill_id", "gone_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_body_id_day_gone_at",
                schema: "parliament",
                table: "committee_item",
                columns: new[] { "body_id", "day", "gone_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_day",
                schema: "parliament",
                table: "committee_item",
                column: "day");

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_entry_id",
                schema: "parliament",
                table: "committee_item",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "body_id", "starts_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                column: "starts_at");

            migrationBuilder.AddForeignKey(
                name: "fk_bill_body_lead_committee_id",
                schema: "parliament",
                table: "bill",
                column: "lead_committee_id",
                principalSchema: "parliament",
                principalTable: "body",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_bill_body_lead_committee_id",
                schema: "parliament",
                table: "bill");

            migrationBuilder.DropTable(
                name: "committee_conclusion",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_item",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_sitting",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_entry",
                schema: "parliament");

            migrationBuilder.DropIndex(
                name: "ix_bill_lead_committee_id",
                schema: "parliament",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "lead_committee_id",
                schema: "parliament",
                table: "bill");
        }
    }
}
