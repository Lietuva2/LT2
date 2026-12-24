using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgeEstimate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "estimate_note",
                schema: "identity",
                table: "pledge_campaign",
                type: "character varying(600)",
                maxLength: 600,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estimate_title",
                schema: "identity",
                table: "pledge_campaign",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "pledge_cost",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    milestone = table.Column<int>(type: "integer", nullable: true),
                    amount = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_cost", x => x.id);
                    table.CheckConstraint("ck_pledge_cost_amount", "amount >= 1");
                    table.CheckConstraint("ck_pledge_cost_months", "months >= 1");
                    table.ForeignKey(
                        name: "fk_pledge_cost_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pledge_cost_campaign_id",
                schema: "identity",
                table: "pledge_cost",
                column: "campaign_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pledge_cost",
                schema: "identity");

            migrationBuilder.DropColumn(
                name: "estimate_note",
                schema: "identity",
                table: "pledge_campaign");

            migrationBuilder.DropColumn(
                name: "estimate_title",
                schema: "identity",
                table: "pledge_campaign");
        }
    }
}
