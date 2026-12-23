using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReviewedLookUps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "moderator_changes",
                schema: "parliament",
                table: "proposal_attempt",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "conclusions_tried_at",
                schema: "parliament",
                table: "bill",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "moderator_changes",
                schema: "parliament",
                table: "proposal_attempt");

            migrationBuilder.DropColumn(
                name: "conclusions_tried_at",
                schema: "parliament",
                table: "bill");
        }
    }
}
