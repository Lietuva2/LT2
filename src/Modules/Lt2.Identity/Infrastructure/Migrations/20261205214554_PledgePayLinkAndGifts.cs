using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgePayLinkAndGifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "user_id",
                schema: "identity",
                table: "pledge_payment",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pay_link_sent_at",
                schema: "identity",
                table: "pledge_campaign",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_payment_user_id",
                schema: "identity",
                table: "pledge_payment",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pledge_payment_user_id",
                schema: "identity",
                table: "pledge_payment");

            migrationBuilder.DropColumn(
                name: "user_id",
                schema: "identity",
                table: "pledge_payment");

            migrationBuilder.DropColumn(
                name: "pay_link_sent_at",
                schema: "identity",
                table: "pledge_campaign");
        }
    }
}
