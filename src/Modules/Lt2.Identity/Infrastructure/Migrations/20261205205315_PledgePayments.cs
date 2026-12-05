using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payment_callback",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_callback", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pledge_payment",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    order_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reference = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    cents = table.Column<long>(type: "bigint", nullable: false),
                    paid_cents = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_payment", x => x.id);
                    table.CheckConstraint("ck_pledge_payment_cents", "cents >= 1");
                    table.CheckConstraint("ck_pledge_payment_paid_cents", "paid_cents >= 0");
                    table.ForeignKey(
                        name: "fk_pledge_payment_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_callback_received_at",
                schema: "identity",
                table: "payment_callback",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_payment_campaign_id",
                schema: "identity",
                table: "pledge_payment",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_payment_order_id",
                schema: "identity",
                table: "pledge_payment",
                column: "order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_payment_payment_reference",
                schema: "identity",
                table: "pledge_payment",
                column: "payment_reference",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_callback",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "pledge_payment",
                schema: "identity");
        }
    }
}
