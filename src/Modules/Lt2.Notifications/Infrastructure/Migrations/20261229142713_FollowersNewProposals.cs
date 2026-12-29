using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FollowersNewProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "new_proposals",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            // Whoever turned every email off (the stop link does) stays without any.
            migrationBuilder.Sql("UPDATE notify.notice_setting SET new_proposals = false WHERE NOT (planned OR voted OR statements OR responses OR members OR comments OR proposals)");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "arguments_told_at",
                schema: "notify",
                table: "follow",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "new_proposals",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "arguments_told_at",
                schema: "notify",
                table: "follow");
        }
    }
}
