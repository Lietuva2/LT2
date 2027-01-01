using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MpMentions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long[]>(
                name: "mp_ids",
                schema: "appeals",
                table: "reason",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);

            migrationBuilder.AddColumn<long[]>(
                name: "mp_ids",
                schema: "appeals",
                table: "comment",
                type: "bigint[]",
                nullable: false,
                defaultValue: new long[0]);

            migrationBuilder.CreateIndex(
                name: "ix_reason_mp_ids",
                schema: "appeals",
                table: "reason",
                column: "mp_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_comment_mp_ids",
                schema: "appeals",
                table: "comment",
                column: "mp_ids")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_reason_mp_ids",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropIndex(
                name: "ix_comment_mp_ids",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropColumn(
                name: "mp_ids",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropColumn(
                name: "mp_ids",
                schema: "appeals",
                table: "comment");
        }
    }
}
