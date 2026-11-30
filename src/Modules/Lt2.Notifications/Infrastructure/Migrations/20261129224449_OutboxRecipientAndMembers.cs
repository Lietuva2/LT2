using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OutboxRecipientAndMembers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "about_members",
                schema: "notify",
                table: "outbox",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<string>(
                name: "recipient",
                schema: "notify",
                table: "outbox",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_about_members",
                schema: "notify",
                table: "outbox",
                column: "about_members")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_recipient",
                schema: "notify",
                table: "outbox",
                column: "recipient");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_about_members",
                schema: "notify",
                table: "outbox");

            migrationBuilder.DropIndex(
                name: "ix_outbox_recipient",
                schema: "notify",
                table: "outbox");

            migrationBuilder.DropColumn(
                name: "about_members",
                schema: "notify",
                table: "outbox");

            migrationBuilder.DropColumn(
                name: "recipient",
                schema: "notify",
                table: "outbox");
        }
    }
}
