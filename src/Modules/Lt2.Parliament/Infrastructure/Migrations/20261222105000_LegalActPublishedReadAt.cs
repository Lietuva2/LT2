using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LegalActPublishedReadAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "published_read_at",
                schema: "parliament",
                table: "legal_act",
                type: "timestamp with time zone",
                nullable: true);

            // The acts read already count from their publication day, so their descriptions are not all due a check again.
            migrationBuilder.Sql(
                "UPDATE parliament.legal_act SET published_read_at = published_on::timestamp AT TIME ZONE 'Europe/Vilnius' WHERE published_on IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "published_read_at",
                schema: "parliament",
                table: "legal_act");
        }
    }
}
