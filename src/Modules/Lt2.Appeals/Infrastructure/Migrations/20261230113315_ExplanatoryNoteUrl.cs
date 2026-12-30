using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ExplanatoryNoteUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "explanatory_note_url",
                schema: "appeals",
                table: "bill_record",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "explanatory_note_url",
                schema: "appeals",
                table: "ai_draft_request",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // The summary job's descriptions made before this column: the only "TAK" document it ever reads is the explanatory note, and
            // its entry in the history has no person. An address a person gave stays unknown.
            migrationBuilder.Sql("""
                UPDATE appeals.bill_record AS b
                SET explanatory_note_url = r.new_value
                FROM (
                    SELECT DISTINCT ON (entity_id) entity_id, new_value
                    FROM appeals.revision
                    WHERE entity_kind = 'record' AND field = 'description_url' AND changed_by_user_id IS NULL
                      AND new_value LIKE 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/%'
                    ORDER BY entity_id, changed_at DESC
                ) AS r
                WHERE b.id = r.entity_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "explanatory_note_url",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropColumn(
                name: "explanatory_note_url",
                schema: "appeals",
                table: "ai_draft_request");
        }
    }
}
