using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CommitteeAgendasFromOpenData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The sittings read from the events list have no identifier: the next import reads them again from the list of
            // committee sittings. The events answers are no longer asked for.
            migrationBuilder.Sql("DELETE FROM parliament.committee_sitting;");
            migrationBuilder.Sql("DELETE FROM parliament.fetch_state WHERE request = 'p2b.ad_seimo_renginiai';");

            migrationBuilder.DropIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.AddColumn<int>(
                name: "agenda_items",
                schema: "parliament",
                table: "committee_sitting",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "agenda_lines",
                schema: "parliament",
                table: "committee_sitting",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "cancelled",
                schema: "parliament",
                table: "committee_sitting",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "seimas_id",
                schema: "parliament",
                table: "committee_sitting",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AlterColumn<Guid>(
                name: "entered_by",
                schema: "parliament",
                table: "committee_entry",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "body_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_seimas_id_body_id",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "seimas_id", "body_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.DropIndex(
                name: "ix_committee_sitting_seimas_id_body_id",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.DropColumn(
                name: "agenda_items",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.DropColumn(
                name: "agenda_lines",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.DropColumn(
                name: "cancelled",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.DropColumn(
                name: "seimas_id",
                schema: "parliament",
                table: "committee_sitting");

            migrationBuilder.AlterColumn<Guid>(
                name: "entered_by",
                schema: "parliament",
                table: "committee_entry",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "body_id", "starts_at" },
                unique: true);
        }
    }
}
