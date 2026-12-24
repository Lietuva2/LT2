using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PersonConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "person_confirmation",
                schema: "identity",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by_administrator = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_person_confirmation", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_person_confirmation_user_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "person_confirmation_attempt",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purpose = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proven_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    state_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    nonce = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    code_verifier = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_person_confirmation_attempt", x => x.id);
                    table.ForeignKey(
                        name: "fk_person_confirmation_attempt_user_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_person_confirmation_person_hash",
                schema: "identity",
                table: "person_confirmation",
                column: "person_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_person_confirmation_attempt_created_at",
                schema: "identity",
                table: "person_confirmation_attempt",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_person_confirmation_attempt_state_hash",
                schema: "identity",
                table: "person_confirmation_attempt",
                column: "state_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_person_confirmation_attempt_user_id",
                schema: "identity",
                table: "person_confirmation_attempt",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "person_confirmation",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "person_confirmation_attempt",
                schema: "identity");
        }
    }
}
