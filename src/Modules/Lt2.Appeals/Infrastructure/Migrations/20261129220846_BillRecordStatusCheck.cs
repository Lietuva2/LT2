using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BillRecordStatusCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_bill_record_bill_number",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.CreateIndex(
                name: "ix_bill_record_bill_number",
                schema: "appeals",
                table: "bill_record",
                column: "bill_number",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_bill_record_status",
                schema: "appeals",
                table: "bill_record",
                sql: "status IN ('open', 'closed', 'rejected')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_bill_record_bill_number",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bill_record_status",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.CreateIndex(
                name: "ix_bill_record_bill_number",
                schema: "appeals",
                table: "bill_record",
                column: "bill_number",
                unique: true,
                filter: "status IN ('open', 'closed', 'rejected')");
        }
    }
}
