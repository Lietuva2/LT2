using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DebateSpeeches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "debate",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    stenogram_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    written_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate", x => x.agenda_item_id);
                    table.ForeignKey(
                        name: "fk_debate_agenda_item_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "agenda_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "speech",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: true),
                    person_id = table.Column<Guid>(type: "uuid", nullable: true),
                    speaker_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    speaker_role = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_speech", x => x.id);
                    table.ForeignKey(
                        name: "fk_speech_agenda_item_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "agenda_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_speech_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "debate_speaker",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    speaker_key = table.Column<string>(type: "character varying(220)", maxLength: 220, nullable: false),
                    text = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    motive = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate_speaker", x => new { x.agenda_item_id, x.speaker_key });
                    table.ForeignKey(
                        name: "fk_debate_speaker_debate_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "debate",
                        principalColumn: "agenda_item_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_speech_agenda_item_id",
                schema: "parliament",
                table: "speech",
                column: "agenda_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_speech_person_id",
                schema: "parliament",
                table: "speech",
                column: "person_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "debate_speaker",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "speech",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "debate",
                schema: "parliament");
        }
    }
}
