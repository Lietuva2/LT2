using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhoneNoticeKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "about_members",
                schema: "notify",
                table: "push_message",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<List<string>>(
                name: "kinds",
                schema: "notify",
                table: "push_message",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<bool>(
                name: "phone_comments",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_members",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_new_proposals",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_planned",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_proposals",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_responses",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_statements",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "phone_voted",
                schema: "notify",
                table: "notice_setting",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "about_members",
                schema: "notify",
                table: "push_message");

            migrationBuilder.DropColumn(
                name: "kinds",
                schema: "notify",
                table: "push_message");

            migrationBuilder.DropColumn(
                name: "phone_comments",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_members",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_new_proposals",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_planned",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_proposals",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_responses",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_statements",
                schema: "notify",
                table: "notice_setting");

            migrationBuilder.DropColumn(
                name: "phone_voted",
                schema: "notify",
                table: "notice_setting");
        }
    }
}
