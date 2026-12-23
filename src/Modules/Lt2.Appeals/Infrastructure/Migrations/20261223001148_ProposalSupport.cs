using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProposalSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "proposal_support",
                schema: "appeals",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_support", x => new { x.proposal_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_proposal_support_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_proposal_support_record_id_user_id",
                schema: "appeals",
                table: "proposal_support",
                columns: new[] { "record_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proposal_support_user_id",
                schema: "appeals",
                table: "proposal_support",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "proposal_support",
                schema: "appeals");
        }
    }
}
