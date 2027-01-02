using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillInitiatorNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "person_id",
                schema: "parliament",
                table: "bill_initiator",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "name",
                schema: "parliament",
                table: "bill_initiator",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_bill_initiator_named",
                schema: "parliament",
                table: "bill_initiator",
                sql: "(person_id IS NULL) <> (name IS NULL)");

            // Only MPs were kept until now: a bill without any is read again for the institutions its page names.
            migrationBuilder.Sql(
                """
                UPDATE parliament.bill b SET initiators_read_at = NULL, initiators_sought_at = NULL
                WHERE NOT EXISTS (SELECT 1 FROM parliament.bill_initiator i WHERE i.bill_id = b.id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_bill_initiator_named",
                schema: "parliament",
                table: "bill_initiator");

            migrationBuilder.Sql("DELETE FROM parliament.bill_initiator WHERE person_id IS NULL;");

            migrationBuilder.DropColumn(
                name: "name",
                schema: "parliament",
                table: "bill_initiator");

            migrationBuilder.AlterColumn<Guid>(
                name: "person_id",
                schema: "parliament",
                table: "bill_initiator",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
