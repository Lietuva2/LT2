using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DigestProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "proposal_minimum",
                schema: "notify",
                table: "digest_run",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "proposal_side_minimum",
                schema: "notify",
                table: "digest_run",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "proposals",
                schema: "notify",
                table: "digest_item",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "proposal_minimum",
                schema: "notify",
                table: "digest_run");

            migrationBuilder.DropColumn(
                name: "proposal_side_minimum",
                schema: "notify",
                table: "digest_run");

            migrationBuilder.DropColumn(
                name: "proposals",
                schema: "notify",
                table: "digest_item");
        }
    }
}
