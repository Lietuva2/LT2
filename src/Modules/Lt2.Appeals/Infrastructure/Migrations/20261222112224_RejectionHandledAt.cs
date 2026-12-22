using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RejectionHandledAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_automatic_rejection_vote_id",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_automatic_rejection_at",
                schema: "appeals",
                table: "bill_record",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_automatic_rejection_at",
                schema: "appeals",
                table: "bill_record");

            migrationBuilder.AddColumn<long>(
                name: "last_automatic_rejection_vote_id",
                schema: "appeals",
                table: "bill_record",
                type: "bigint",
                nullable: true);
        }
    }
}
