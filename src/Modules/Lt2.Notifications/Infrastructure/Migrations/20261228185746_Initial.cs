using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The column defaults come from the migrations this one replaced; the code writes every value itself.
            migrationBuilder.EnsureSchema(
                name: "notify");

            migrationBuilder.CreateTable(
                name: "alert",
                schema: "notify",
                columns: table => new
                {
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    told_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    good_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert", x => x.kind);
                });

            migrationBuilder.CreateTable(
                name: "alert_receiver",
                schema: "notify",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kinds = table.Column<string[]>(type: "text[]", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_receiver", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "bill_event",
                schema: "notify",
                columns: table => new
                {
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    daily_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    weekly_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    early_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    pushed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_event", x => new { x.bill_number, x.kind, x.key });
                });

            migrationBuilder.CreateTable(
                name: "digest_run",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    run_date = table.Column<DateOnly>(type: "date", nullable: false),
                    sitting_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    mp_count = table.Column<int>(type: "integer", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    letter_version = table.Column<int>(type: "integer", nullable: true),
                    proposal_minimum = table.Column<int>(type: "integer", nullable: true),
                    proposal_side_minimum = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_run", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "follow",
                schema: "notify",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)))
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_follow", x => new { x.user_id, x.kind, x.key });
                });

            migrationBuilder.CreateTable(
                name: "introduction_letter",
                schema: "notify",
                columns: table => new
                {
                    version = table.Column<int>(type: "integer", nullable: false),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    text = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    signer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    signer_role = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    written_by = table.Column<Guid>(type: "uuid", nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_introduction_letter", x => x.version);
                });

            migrationBuilder.CreateTable(
                name: "mailbox_refusal_run",
                schema: "notify",
                columns: table => new
                {
                    stream = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    refusals = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mailbox_refusal_run", x => x.stream);
                });

            migrationBuilder.CreateTable(
                name: "member_mail_token",
                schema: "notify",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    generation = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_member_mail_token", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "mp_email_pref",
                schema: "notify",
                columns: table => new
                {
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    extra_address = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    extra_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    token_generation = table.Column<int>(type: "integer", nullable: false),
                    extra_generation = table.Column<int>(type: "integer", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mp_email_pref", x => x.seimas_person_id);
                });

            migrationBuilder.CreateTable(
                name: "mp_mail_token",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mp_mail_token", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notice_setting",
                schema: "notify",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned = table.Column<bool>(type: "boolean", nullable: false),
                    voted = table.Column<bool>(type: "boolean", nullable: false),
                    statements = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    responses = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    members = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "immediate"),
                    frequency_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    previous_frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    previous_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    comments = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    proposals = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notice_setting", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "office_copy",
                schema: "notify",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    generation = table.Column<int>(type: "integer", nullable: false),
                    stop_token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_office_copy", x => new { x.user_id, x.seimas_person_id });
                });

            migrationBuilder.CreateTable(
                name: "outbox",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    recipient = table.Column<string>(type: "text", nullable: true),
                    about_members = table.Column<List<string>>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    replace_key = table.Column<string>(type: "text", nullable: true),
                    useful_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    claimed_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pulse",
                schema: "notify",
                columns: table => new
                {
                    name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    good_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failures = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pulse", x => x.name);
                });

            migrationBuilder.CreateTable(
                name: "push_device",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    endpoint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    p256dh = table.Column<byte[]>(type: "bytea", nullable: false),
                    auth = table.Column<byte[]>(type: "bytea", nullable: false),
                    service = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    refused_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_push_device", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rhythm_pass",
                schema: "notify",
                columns: table => new
                {
                    pass = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    made_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rhythm_pass", x => new { x.pass, x.period });
                });

            migrationBuilder.CreateTable(
                name: "stream_send",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stream = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stream_send", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "suppression",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    address_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    added_by = table.Column<Guid>(type: "uuid", nullable: true),
                    statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_suppression", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "digest_choice",
                schema: "notify",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    place = table.Column<int>(type: "integer", nullable: false),
                    replacement = table.Column<bool>(type: "boolean", nullable: false),
                    left_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_choice", x => new { x.run_id, x.reason_id });
                    table.ForeignKey(
                        name: "fk_digest_choice_digest_run_run_id",
                        column: x => x.run_id,
                        principalSchema: "notify",
                        principalTable: "digest_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "digest_delivery",
                schema: "notify",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mp_slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recipient = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "official"),
                    office_user_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValue: new Guid("00000000-0000-0000-0000-000000000000")),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    party_numbers = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_delivery", x => new { x.run_id, x.mp_slug, x.recipient, x.office_user_id });
                    table.ForeignKey(
                        name: "fk_digest_delivery_digest_run_run_id",
                        column: x => x.run_id,
                        principalSchema: "notify",
                        principalTable: "digest_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "digest_item",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    bill_title = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    planned_date = table.Column<DateOnly>(type: "date", nullable: true),
                    for_count = table.Column<int>(type: "integer", nullable: false),
                    for_older_than30days = table.Column<int>(type: "integer", nullable: false),
                    against_count = table.Column<int>(type: "integer", nullable: false),
                    against_older_than30days = table.Column<int>(type: "integer", nullable: false),
                    for_confirmed = table.Column<int>(type: "integer", nullable: true),
                    against_confirmed = table.Column<int>(type: "integer", nullable: true),
                    surge_share_percent = table.Column<int>(type: "integer", nullable: true),
                    surge_window_hours = table.Column<int>(type: "integer", nullable: true),
                    for_reason_count = table.Column<int>(type: "integer", nullable: true),
                    against_reason_count = table.Column<int>(type: "integer", nullable: true),
                    reasons = table.Column<string>(type: "jsonb", nullable: false),
                    organisations = table.Column<string>(type: "jsonb", nullable: true),
                    proposals = table.Column<string>(type: "jsonb", nullable: true),
                    committee = table.Column<string>(type: "text", nullable: true),
                    committee_name = table.Column<string>(type: "text", nullable: true),
                    committee_day = table.Column<DateOnly>(type: "date", nullable: true),
                    committee_starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    committee_only = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_digest_item_digest_run_run_id",
                        column: x => x.run_id,
                        principalSchema: "notify",
                        principalTable: "digest_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "push_message",
                schema: "notify",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "character varying(64)", nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_push_message", x => x.id);
                    table.ForeignKey(
                        name: "fk_push_message_push_device_device_id",
                        column: x => x.device_id,
                        principalSchema: "notify",
                        principalTable: "push_device",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bill_event_kind_first_seen",
                schema: "notify",
                table: "bill_event",
                columns: new[] { "kind", "first_seen" });

            migrationBuilder.CreateIndex(
                name: "ix_bill_event_outcome",
                schema: "notify",
                table: "bill_event",
                column: "outcome",
                filter: "outcome = 'waiting'");

            migrationBuilder.CreateIndex(
                name: "ix_digest_choice_run_id_record_id",
                schema: "notify",
                table: "digest_choice",
                columns: new[] { "run_id", "record_id" });

            migrationBuilder.CreateIndex(
                name: "ix_digest_delivery_office_user_id",
                schema: "notify",
                table: "digest_delivery",
                column: "office_user_id",
                filter: "recipient = 'office'");

            migrationBuilder.CreateIndex(
                name: "ix_digest_delivery_seimas_person_id_status",
                schema: "notify",
                table: "digest_delivery",
                columns: new[] { "seimas_person_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_digest_item_record_id",
                schema: "notify",
                table: "digest_item",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_digest_item_run_id",
                schema: "notify",
                table: "digest_item",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_digest_run_due_at",
                schema: "notify",
                table: "digest_run",
                column: "due_at",
                filter: "status = 'prepared'");

            migrationBuilder.CreateIndex(
                name: "ix_digest_run_run_date",
                schema: "notify",
                table: "digest_run",
                column: "run_date");

            migrationBuilder.CreateIndex(
                name: "ix_follow_kind_key",
                schema: "notify",
                table: "follow",
                columns: new[] { "kind", "key" });

            migrationBuilder.CreateIndex(
                name: "ix_member_mail_token_token_hash",
                schema: "notify",
                table: "member_mail_token",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mp_mail_token_seimas_person_id_kind",
                schema: "notify",
                table: "mp_mail_token",
                columns: new[] { "seimas_person_id", "kind" });

            migrationBuilder.CreateIndex(
                name: "ix_mp_mail_token_token_hash",
                schema: "notify",
                table: "mp_mail_token",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_office_copy_seimas_person_id",
                schema: "notify",
                table: "office_copy",
                column: "seimas_person_id");

            migrationBuilder.CreateIndex(
                name: "ix_office_copy_stop_token_hash",
                schema: "notify",
                table: "office_copy",
                column: "stop_token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_about_members",
                schema: "notify",
                table: "outbox",
                column: "about_members")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_claimed_until",
                schema: "notify",
                table: "outbox",
                column: "claimed_until",
                filter: "claimed_until IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_due_at",
                schema: "notify",
                table: "outbox",
                column: "due_at",
                filter: "failed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_recipient",
                schema: "notify",
                table: "outbox",
                column: "recipient");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_replace_key",
                schema: "notify",
                table: "outbox",
                column: "replace_key",
                filter: "replace_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_useful_until",
                schema: "notify",
                table: "outbox",
                column: "useful_until",
                filter: "useful_until IS NOT NULL AND failed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_push_device_user_id",
                schema: "notify",
                table: "push_device",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_push_message_device_id",
                schema: "notify",
                table: "push_message",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "ix_push_message_due_at",
                schema: "notify",
                table: "push_message",
                column: "due_at");

            migrationBuilder.CreateIndex(
                name: "ix_stream_send_stream_sent_at",
                schema: "notify",
                table: "stream_send",
                columns: new[] { "stream", "sent_at" });

            migrationBuilder.CreateIndex(
                name: "ix_suppression_address_hash",
                schema: "notify",
                table: "suppression",
                column: "address_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "alert_receiver",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "bill_event",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "digest_choice",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "digest_delivery",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "digest_item",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "follow",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "introduction_letter",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "mailbox_refusal_run",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "member_mail_token",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "mp_email_pref",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "mp_mail_token",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "notice_setting",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "office_copy",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "outbox",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "pulse",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "push_message",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "rhythm_pass",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "stream_send",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "suppression",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "digest_run",
                schema: "notify");

            migrationBuilder.DropTable(
                name: "push_device",
                schema: "notify");
        }
    }
}
