using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FeedIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_comment_author_user_id",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropIndex(
                name: "ix_comment_bill_number",
                schema: "appeals",
                table: "comment");

            migrationBuilder.CreateIndex(
                name: "ix_reason_author_user_id_first_public_at",
                schema: "appeals",
                table: "reason",
                columns: new[] { "author_user_id", "first_public_at" });

            migrationBuilder.CreateIndex(
                name: "ix_comment_author_user_id_created_at",
                schema: "appeals",
                table: "comment",
                columns: new[] { "author_user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_comment_bill_number_created_at",
                schema: "appeals",
                table: "comment",
                columns: new[] { "bill_number", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_comment_target_id",
                schema: "appeals",
                table: "comment",
                column: "target_id")
                .Annotation("Npgsql:IndexInclude", new[] { "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_reason_author_user_id_first_public_at",
                schema: "appeals",
                table: "reason");

            migrationBuilder.DropIndex(
                name: "ix_comment_author_user_id_created_at",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropIndex(
                name: "ix_comment_bill_number_created_at",
                schema: "appeals",
                table: "comment");

            migrationBuilder.DropIndex(
                name: "ix_comment_target_id",
                schema: "appeals",
                table: "comment");

            migrationBuilder.CreateIndex(
                name: "ix_comment_author_user_id",
                schema: "appeals",
                table: "comment",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_comment_bill_number",
                schema: "appeals",
                table: "comment",
                column: "bill_number");
        }
    }
}
