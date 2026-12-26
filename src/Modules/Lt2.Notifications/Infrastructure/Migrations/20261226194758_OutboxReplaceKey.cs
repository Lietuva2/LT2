using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OutboxReplaceKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "replace_key",
                schema: "notify",
                table: "outbox",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_replace_key",
                schema: "notify",
                table: "outbox",
                column: "replace_key",
                filter: "replace_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_replace_key",
                schema: "notify",
                table: "outbox");

            migrationBuilder.DropColumn(
                name: "replace_key",
                schema: "notify",
                table: "outbox");
        }
    }
}
