using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MentionedMembers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "profile_ids",
                schema: "appeals",
                table: "reason",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<string[]>(
                name: "profile_ids",
                schema: "appeals",
                table: "comment",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.CreateIndex(
                name: "ix_reason_profile_ids",
                schema: "appeals",
                table: "reason",
                column: "profile_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_comment_profile_ids",
                schema: "appeals",
                table: "comment",
                column: "profile_ids")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_reason_profile_ids",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropIndex(
                name: "ix_comment_profile_ids",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropColumn(
                name: "profile_ids",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropColumn(
                name: "profile_ids",
                schema: "appeals",
                table: "comment");
        }
    }
}
