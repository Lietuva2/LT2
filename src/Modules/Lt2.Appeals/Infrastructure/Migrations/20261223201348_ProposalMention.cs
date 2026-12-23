using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProposalMention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "proposal_id",
                schema: "appeals",
                table: "reason",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "proposal_id",
                schema: "appeals",
                table: "comment",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_reason_proposal_id",
                schema: "appeals",
                table: "reason",
                column: "proposal_id",
                filter: "proposal_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_comment_proposal_id",
                schema: "appeals",
                table: "comment",
                column: "proposal_id",
                filter: "proposal_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_reason_proposal_id",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropIndex(
                name: "ix_comment_proposal_id",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropColumn(
                name: "proposal_id",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropColumn(
                name: "proposal_id",
                schema: "appeals",
                table: "comment");
        }
    }
}
