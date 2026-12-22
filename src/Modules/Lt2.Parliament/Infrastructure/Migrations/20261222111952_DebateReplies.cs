using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DebateReplies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "replied_by",
                schema: "parliament",
                table: "debate_speaker",
                type: "character varying(220)",
                maxLength: 220,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reply",
                schema: "parliament",
                table: "debate_speaker",
                type: "character varying(600)",
                maxLength: 600,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "replied_by",
                schema: "parliament",
                table: "debate_speaker");

            migrationBuilder.DropColumn(
                name: "reply",
                schema: "parliament",
                table: "debate_speaker");
        }
    }
}
