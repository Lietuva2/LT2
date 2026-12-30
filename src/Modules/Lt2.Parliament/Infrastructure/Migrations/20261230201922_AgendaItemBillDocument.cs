using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgendaItemBillDocument : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bill_document_id",
                schema: "parliament",
                table: "agenda_item",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            // The items stored before this column count as having given the bill's current document, as every listed item did: otherwise
            // an earlier sitting's agenda read again would bring an older version back before the later one is read.
            migrationBuilder.Sql("""
                UPDATE parliament.agenda_item AS i
                SET bill_document_id = lower(substring(b.e_seimas_url FROM '(?i)/legalAct/lt/TAP/([0-9a-f]{32})(?:[/?#]|$)'))
                FROM parliament.bill AS b
                WHERE b.id = i.bill_id AND i.listed;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bill_document_id",
                schema: "parliament",
                table: "agenda_item");
        }
    }
}
