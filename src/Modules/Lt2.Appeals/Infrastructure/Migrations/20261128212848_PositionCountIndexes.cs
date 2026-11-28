using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PositionCountIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_position_record_id_created_at",
                schema: "appeals",
                table: "position",
                columns: new[] { "record_id", "created_at" })
                .Annotation("Npgsql:IndexInclude", new[] { "member_since" });

            migrationBuilder.CreateIndex(
                name: "ix_position_record_id_side_member_since",
                schema: "appeals",
                table: "position",
                columns: new[] { "record_id", "side", "member_since" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_position_record_id_created_at",
                schema: "appeals",
                table: "position");

            migrationBuilder.DropIndex(
                name: "ix_position_record_id_side_member_since",
                schema: "appeals",
                table: "position");
        }
    }
}
