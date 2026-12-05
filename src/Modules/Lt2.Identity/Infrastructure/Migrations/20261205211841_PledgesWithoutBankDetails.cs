using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PledgesWithoutBankDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "payment_details",
                schema: "identity",
                table: "pledge_campaign");

            migrationBuilder.DropColumn(
                name: "transfer_details",
                schema: "identity",
                table: "pledge_campaign");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "payment_details",
                schema: "identity",
                table: "pledge_campaign",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "transfer_details",
                schema: "identity",
                table: "pledge_campaign",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }
    }
}
