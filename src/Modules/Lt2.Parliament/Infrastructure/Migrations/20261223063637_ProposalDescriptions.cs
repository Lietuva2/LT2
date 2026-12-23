using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProposalDescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "gone_at",
                schema: "parliament",
                table: "bill_proposal",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_id",
                schema: "parliament",
                table: "bill_proposal",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "proposal_attempt",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_attempt", x => x.proposal_id);
                    table.ForeignKey(
                        name: "fk_proposal_attempt_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "proposal_description",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                    text = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_description", x => x.proposal_id);
                    table.CheckConstraint("ck_proposal_description_source", "source IN ('ai', 'moderator')");
                    table.ForeignKey(
                        name: "fk_proposal_description_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_source_id",
                schema: "parliament",
                table: "bill_proposal",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_attempt_tried_at",
                schema: "parliament",
                table: "proposal_attempt",
                column: "tried_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "proposal_attempt",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "proposal_description",
                schema: "parliament");

            migrationBuilder.DropIndex(
                name: "ix_bill_proposal_source_id",
                schema: "parliament",
                table: "bill_proposal");

            migrationBuilder.DropColumn(
                name: "gone_at",
                schema: "parliament",
                table: "bill_proposal");

            migrationBuilder.DropColumn(
                name: "source_id",
                schema: "parliament",
                table: "bill_proposal");
        }
    }
}
