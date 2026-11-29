using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgendaSnapshotLastFetched : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_agenda_snapshot_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.Sql("UPDATE parliament.agenda_snapshot SET last_fetched_at = fetched_at;");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_snapshot_last_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot",
                column: "last_fetched_at");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_snapshot_synthetic",
                schema: "parliament",
                table: "agenda_snapshot",
                column: "synthetic",
                filter: "synthetic");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_agenda_snapshot_last_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot");

            migrationBuilder.DropIndex(
                name: "ix_agenda_snapshot_synthetic",
                schema: "parliament",
                table: "agenda_snapshot");

            migrationBuilder.DropColumn(
                name: "last_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_snapshot_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot",
                column: "fetched_at");
        }
    }
}
