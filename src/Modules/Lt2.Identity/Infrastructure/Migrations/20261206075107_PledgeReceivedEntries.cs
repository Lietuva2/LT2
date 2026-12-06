using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgeReceivedEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pledge_bank_line",
                schema: "identity");

            migrationBuilder.CreateTable(
                name: "pledge_received",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    euros = table.Column<int>(type: "integer", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_received", x => x.id);
                    table.CheckConstraint("ck_pledge_received_euros", "euros <> 0");
                    table.ForeignKey(
                        name: "fk_pledge_received_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pledge_received_campaign_id_created_at",
                schema: "identity",
                table: "pledge_received",
                columns: new[] { "campaign_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pledge_received",
                schema: "identity");

            migrationBuilder.CreateTable(
                name: "pledge_bank_line",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    euros = table.Column<int>(type: "integer", nullable: false),
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reference = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_bank_line", x => x.id);
                    table.ForeignKey(
                        name: "fk_pledge_bank_line_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pledge_bank_line_campaign_id_key_hash",
                schema: "identity",
                table: "pledge_bank_line",
                columns: new[] { "campaign_id", "key_hash" },
                unique: true);
        }
    }
}
