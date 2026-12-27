using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OutboxUsefulUntil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "useful_until",
                schema: "notify",
                table: "outbox",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_useful_until",
                schema: "notify",
                table: "outbox",
                column: "useful_until",
                filter: "useful_until IS NOT NULL AND failed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_useful_until",
                schema: "notify",
                table: "outbox");

            migrationBuilder.DropColumn(
                name: "useful_until",
                schema: "notify",
                table: "outbox");
        }
    }
}
