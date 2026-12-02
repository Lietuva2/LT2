using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Pledges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pledge_campaign",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    goal = table.Column<int>(type: "integer", nullable: false),
                    last_day = table.Column<DateOnly>(type: "date", nullable: true),
                    transfer_details = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    closed_sum = table.Column<int>(type: "integer", nullable: false),
                    closed_count = table.Column<int>(type: "integer", nullable: false),
                    received = table.Column<int>(type: "integer", nullable: true),
                    received_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_campaign", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pledge",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    reference = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    paid = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge", x => x.id);
                    table.CheckConstraint("ck_pledge_amount", "amount >= 1");
                    table.CheckConstraint("ck_pledge_months", "months >= 1");
                    table.CheckConstraint("ck_pledge_paid", "paid >= 0");
                    table.ForeignKey(
                        name: "fk_pledge_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pledge_user_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pledge_bank_line",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reference = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    euros = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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

            migrationBuilder.CreateTable(
                name: "pledge_milestone",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_milestone", x => x.id);
                    table.ForeignKey(
                        name: "fk_pledge_milestone_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pledge_request",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false),
                    withdraw = table.Column<bool>(type: "boolean", nullable: false),
                    code_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    failed_attempts = table.Column<int>(type: "integer", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pledge_request", x => x.id);
                    table.ForeignKey(
                        name: "fk_pledge_request_pledge_campaign_campaign_id",
                        column: x => x.campaign_id,
                        principalSchema: "identity",
                        principalTable: "pledge_campaign",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pledge_campaign_id_normalized_email",
                schema: "identity",
                table: "pledge",
                columns: new[] { "campaign_id", "normalized_email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_campaign_id_reference",
                schema: "identity",
                table: "pledge",
                columns: new[] { "campaign_id", "reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_user_id",
                schema: "identity",
                table: "pledge",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_bank_line_campaign_id_key_hash",
                schema: "identity",
                table: "pledge_bank_line",
                columns: new[] { "campaign_id", "key_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_campaign_created_at",
                schema: "identity",
                table: "pledge_campaign",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_milestone_campaign_id_amount",
                schema: "identity",
                table: "pledge_milestone",
                columns: new[] { "campaign_id", "amount" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pledge_request_campaign_id",
                schema: "identity",
                table: "pledge_request",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_request_created_at",
                schema: "identity",
                table: "pledge_request",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_pledge_request_normalized_email_created_at",
                schema: "identity",
                table: "pledge_request",
                columns: new[] { "normalized_email", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pledge",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "pledge_bank_line",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "pledge_milestone",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "pledge_request",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "pledge_campaign",
                schema: "identity");
        }
    }
}
