using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Lt2.Appeals.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The column defaults come from the migrations this one replaced; the code writes every value itself.
            migrationBuilder.EnsureSchema(
                name: "appeals");

            // For the bills' search index (bill_card): pg_trgm is a trusted extension, so the migrator may create it.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm SCHEMA appeals;");

            migrationBuilder.CreateTable(
                name: "ai_draft_request",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    moderator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_draft_request", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bill_card",
                schema: "appeals",
                columns: table => new
                {
                    bill_number = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    plain_title = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: true),
                    title_folded = table.Column<string>(type: "text", nullable: false),
                    plain_title_folded = table.Column<string>(type: "text", nullable: true),
                    search_folded = table.Column<string>(type: "text", nullable: false, computedColumnSql: "title_folded || ' ' || coalesce(plain_title_folded, '')", stored: true),
                    search_vector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false, computedColumnSql: "to_tsvector('lithuanian'::regconfig, bill_number || ' ' || title || ' ' || coalesce(plain_title, ''))", stored: true),
                    search_vector_folded = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false, computedColumnSql: "to_tsvector('lithuanian'::regconfig, title_folded || ' ' || coalesce(plain_title_folded, ''))", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_card", x => x.bill_number);
                });

            migrationBuilder.CreateTable(
                name: "bill_record",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    description = table.Column<string>(type: "character varying(3000)", maxLength: 3000, nullable: false),
                    plain_title = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: true),
                    description_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    description_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    description_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    description_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    broad_interest = table.Column<bool>(type: "boolean", nullable: true),
                    broad_interest_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    broad_interest_by = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    broad_interest_tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closing_vote_id = table.Column<long>(type: "bigint", nullable: true),
                    closed_reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    closed_decided_on = table.Column<DateOnly>(type: "date", nullable: true),
                    closed_source_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    last_automatic_rejection_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_for = table.Column<int>(type: "integer", nullable: true),
                    closed_for_older_than30days = table.Column<int>(type: "integer", nullable: true),
                    closed_against = table.Column<int>(type: "integer", nullable: true),
                    closed_against_older_than30days = table.Column<int>(type: "integer", nullable: true),
                    confirmed_for = table.Column<int>(type: "integer", nullable: true),
                    confirmed_against = table.Column<int>(type: "integer", nullable: true),
                    sending = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    agenda_kept_for = table.Column<DateOnly>(type: "date", nullable: true),
                    agenda_kept_stage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    agenda_kept_participants = table.Column<int>(type: "integer", nullable: true),
                    surge_kept_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    threshold = table.Column<int>(type: "integer", nullable: true),
                    threshold_set_by = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    threshold_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    first_summarised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_record", x => x.id);
                    table.CheckConstraint("ck_bill_record_status", "status IN ('open', 'closed', 'rejected')");
                    table.CheckConstraint("ck_bill_record_threshold_positive", "threshold > 0");
                });

            migrationBuilder.CreateTable(
                name: "comment",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    speaks_as = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    organisation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: true),
                    author_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    text = table.Column<string>(type: "text", nullable: false),
                    proposal_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValue: new Guid[0]),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    hidden_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_comment", x => x.id);
                    table.CheckConstraint("ck_comment_status", "status IN ('published', 'hidden')");
                    table.CheckConstraint("ck_comment_target_kind", "target_kind IN ('reason', 'statement', 'response')");
                    table.CheckConstraint("ck_comment_voice", "(speaks_as = 'person' AND organisation_id IS NULL AND seimas_person_id IS NULL) OR (speaks_as = 'organisation' AND organisation_id IS NOT NULL AND target_kind = 'statement') OR (speaks_as = 'mp' AND seimas_person_id IS NOT NULL AND target_kind = 'response')");
                });

            migrationBuilder.CreateTable(
                name: "confirmed_person",
                schema: "appeals",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_person", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "confirmed_state",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    left = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_state", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "description_ask",
                schema: "appeals",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    asked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_description_ask", x => new { x.user_id, x.bill_number });
                });

            migrationBuilder.CreateTable(
                name: "description_check_attempt",
                schema: "appeals",
                columns: table => new
                {
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    asked_on = table.Column<DateOnly>(type: "date", nullable: true),
                    asks = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    retry_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    findings = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_description_check_attempt", x => x.bill_number);
                });

            migrationBuilder.CreateTable(
                name: "moderation_action",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    moderator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_moderation_action", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mp_response",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false),
                    stance = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    screening_flags = table.Column<string[]>(type: "text[]", nullable: false),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    announced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0))),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    hidden_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    hide_statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    written_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mp_response", x => x.id);
                    table.CheckConstraint("ck_mp_response_stance", "stance IN ('for', 'against', 'undecided')");
                    table.CheckConstraint("ck_mp_response_status", "status IN ('published', 'withdrawn', 'hidden')");
                });

            migrationBuilder.CreateTable(
                name: "organisation",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(68)", maxLength: 68, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    name_key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    website = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    legal_code = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    declared_lobbyist = table.Column<bool>(type: "boolean", nullable: false),
                    registered_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    confirmed_by = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    confirmed_domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmation_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    domain_barred = table.Column<bool>(type: "boolean", nullable: false),
                    blocked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    blocked_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    block_statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    kept_out_of_summaries_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    kept_out_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kept_out_statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    screening_flags = table.Column<string[]>(type: "text[]", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organisation", x => x.id);
                    table.CheckConstraint("ck_organisation_confirmed_by", "confirmed_by IS NULL OR confirmed_by IN ('domain', 'moderator')");
                    table.CheckConstraint("ck_organisation_status", "status IN ('active', 'blocked', 'closed')");
                });

            migrationBuilder.CreateTable(
                name: "report",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reporter_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ground = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_report", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "revision",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    field = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    old_value = table.Column<string>(type: "text", nullable: true),
                    new_value = table.Column<string>(type: "text", nullable: true),
                    changed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_revision", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "summary_attempt",
                schema: "appeals",
                columns: table => new
                {
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    retry_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_summary_attempt", x => x.bill_number);
                });

            migrationBuilder.CreateTable(
                name: "writing_restriction",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    set_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lifted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lifted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lift_statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_writing_restriction", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "confirmed_support",
                schema: "appeals",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supporters = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_confirmed_support", x => x.proposal_id);
                    table.ForeignKey(
                        name: "fk_confirmed_support_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "daily_stat",
                schema: "appeals",
                columns: table => new
                {
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    for_count = table.Column<int>(type: "integer", nullable: false),
                    against_count = table.Column<int>(type: "integer", nullable: false),
                    for_older_than30days = table.Column<int>(type: "integer", nullable: false),
                    against_older_than30days = table.Column<int>(type: "integer", nullable: false),
                    new_account_share = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_stat", x => new { x.record_id, x.day });
                    table.ForeignKey(
                        name: "fk_daily_stat_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "flag",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    link = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    proposed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    reporter_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_flag", x => x.id);
                    table.ForeignKey(
                        name: "fk_flag_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "position",
                schema: "appeals",
                columns: table => new
                {
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    member_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_position", x => new { x.record_id, x.user_id });
                    table.CheckConstraint("ck_position_side", "side IN ('for', 'against')");
                    table.ForeignKey(
                        name: "fk_position_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "proposal_support",
                schema: "appeals",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_support", x => new { x.proposal_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_proposal_support_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reason",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    author_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    proposal_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValue: new Guid[0]),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    merged_into_id = table.Column<Guid>(type: "uuid", nullable: true),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    screening_flags = table.Column<string[]>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_public_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reason", x => x.id);
                    table.CheckConstraint("ck_reason_side", "side IN ('for', 'against')");
                    table.ForeignKey(
                        name: "fk_reason_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_reason_reason_merged_into_id",
                        column: x => x.merged_into_id,
                        principalSchema: "appeals",
                        principalTable: "reason",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "comment_agreement",
                schema: "appeals",
                columns: table => new
                {
                    comment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_comment_agreement", x => new { x.comment_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_comment_agreement_comment_comment_id",
                        column: x => x.comment_id,
                        principalSchema: "appeals",
                        principalTable: "comment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "organisation_code",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organisation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    code_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    failed_attempts = table.Column<int>(type: "integer", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organisation_code", x => x.id);
                    table.ForeignKey(
                        name: "fk_organisation_code_organisation_organisation_id",
                        column: x => x.organisation_id,
                        principalSchema: "appeals",
                        principalTable: "organisation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "organisation_invite",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organisation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organisation_invite", x => x.id);
                    table.ForeignKey(
                        name: "fk_organisation_invite_organisation_organisation_id",
                        column: x => x.organisation_id,
                        principalSchema: "appeals",
                        principalTable: "organisation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "organisation_representative",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organisation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    granted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    granted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organisation_representative", x => x.id);
                    table.ForeignKey(
                        name: "fk_organisation_representative_organisation_organisation_id",
                        column: x => x.organisation_id,
                        principalSchema: "appeals",
                        principalTable: "organisation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "organisation_statement",
                schema: "appeals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organisation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    stance = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    link = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    goal = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    screening_flags = table.Column<string[]>(type: "text[]", nullable: false),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_public_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    written_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organisation_statement", x => x.id);
                    table.CheckConstraint("ck_organisation_statement_goal", "goal IS NULL OR (goal BETWEEN 1 AND 1000000 AND stance <> 'remarks')");
                    table.CheckConstraint("ck_organisation_statement_stance", "stance IN ('for', 'against', 'remarks')");
                    table.ForeignKey(
                        name: "fk_organisation_statement_organisation_organisation_id",
                        column: x => x.organisation_id,
                        principalSchema: "appeals",
                        principalTable: "organisation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "endorsement",
                schema: "appeals",
                columns: table => new
                {
                    reason_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_endorsement", x => new { x.reason_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_endorsement_bill_record_record_id",
                        column: x => x.record_id,
                        principalSchema: "appeals",
                        principalTable: "bill_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_endorsement_reason_reason_id",
                        column: x => x.reason_id,
                        principalSchema: "appeals",
                        principalTable: "reason",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ai_draft_request_moderator_user_id_requested_at",
                schema: "appeals",
                table: "ai_draft_request",
                columns: new[] { "moderator_user_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bill_card_search_folded",
                schema: "appeals",
                table: "bill_card",
                column: "search_folded")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "appeals.gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_bill_card_search_vector",
                schema: "appeals",
                table: "bill_card",
                column: "search_vector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_bill_card_search_vector_folded",
                schema: "appeals",
                table: "bill_card",
                column: "search_vector_folded")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_bill_record_bill_number",
                schema: "appeals",
                table: "bill_record",
                column: "bill_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bill_record_status",
                schema: "appeals",
                table: "bill_record",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_comment_author_user_id",
                schema: "appeals",
                table: "comment",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_comment_bill_number",
                schema: "appeals",
                table: "comment",
                column: "bill_number");

            migrationBuilder.CreateIndex(
                name: "ix_comment_created_at",
                schema: "appeals",
                table: "comment",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_comment_proposal_ids",
                schema: "appeals",
                table: "comment",
                column: "proposal_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_comment_target_kind_target_id_created_at",
                schema: "appeals",
                table: "comment",
                columns: new[] { "target_kind", "target_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_comment_agreement_user_id",
                schema: "appeals",
                table: "comment_agreement",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_confirmed_support_record_id",
                schema: "appeals",
                table: "confirmed_support",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_description_ask_bill_number",
                schema: "appeals",
                table: "description_ask",
                column: "bill_number");

            migrationBuilder.CreateIndex(
                name: "ix_description_check_attempt_asked_on",
                schema: "appeals",
                table: "description_check_attempt",
                column: "asked_on");

            migrationBuilder.CreateIndex(
                name: "ix_endorsement_record_id_user_id",
                schema: "appeals",
                table: "endorsement",
                columns: new[] { "record_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_endorsement_user_id",
                schema: "appeals",
                table: "endorsement",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_flag_record_id_reporter_user_id",
                schema: "appeals",
                table: "flag",
                columns: new[] { "record_id", "reporter_user_id" },
                unique: true,
                filter: "status = 'open'");

            migrationBuilder.CreateIndex(
                name: "ix_flag_record_id_status",
                schema: "appeals",
                table: "flag",
                columns: new[] { "record_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_moderation_action_target_kind_target_id",
                schema: "appeals",
                table: "moderation_action",
                columns: new[] { "target_kind", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ix_mp_response_announced_at",
                schema: "appeals",
                table: "mp_response",
                column: "announced_at");

            migrationBuilder.CreateIndex(
                name: "ix_mp_response_bill_number",
                schema: "appeals",
                table: "mp_response",
                column: "bill_number");

            migrationBuilder.CreateIndex(
                name: "ix_mp_response_one_per_bill",
                schema: "appeals",
                table: "mp_response",
                columns: new[] { "seimas_person_id", "bill_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mp_response_written_by_user_id",
                schema: "appeals",
                table: "mp_response",
                column: "written_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_name_key_active",
                schema: "appeals",
                table: "organisation",
                column: "name_key",
                unique: true,
                filter: "status = 'active'");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_registered_by_user_id",
                schema: "appeals",
                table: "organisation",
                column: "registered_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_slug",
                schema: "appeals",
                table: "organisation",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organisation_code_organisation_id_created_at",
                schema: "appeals",
                table: "organisation_code",
                columns: new[] { "organisation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_organisation_invite_organisation_id",
                schema: "appeals",
                table: "organisation_invite",
                column: "organisation_id");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_invite_token_hash",
                schema: "appeals",
                table: "organisation_invite",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organisation_representative_current",
                schema: "appeals",
                table: "organisation_representative",
                columns: new[] { "organisation_id", "user_id" },
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_representative_user_id",
                schema: "appeals",
                table: "organisation_representative",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_statement_bill_number_status",
                schema: "appeals",
                table: "organisation_statement",
                columns: new[] { "bill_number", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_organisation_statement_one_per_bill",
                schema: "appeals",
                table: "organisation_statement",
                columns: new[] { "organisation_id", "bill_number" },
                unique: true,
                filter: "status IN ('pending', 'published', 'hidden')");

            migrationBuilder.CreateIndex(
                name: "ix_organisation_statement_organisation_id_first_public_at",
                schema: "appeals",
                table: "organisation_statement",
                columns: new[] { "organisation_id", "first_public_at" });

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

            migrationBuilder.CreateIndex(
                name: "ix_position_user_id",
                schema: "appeals",
                table: "position",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_support_record_id_user_id",
                schema: "appeals",
                table: "proposal_support",
                columns: new[] { "record_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_proposal_support_user_id",
                schema: "appeals",
                table: "proposal_support",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reason_merged_into_id",
                schema: "appeals",
                table: "reason",
                column: "merged_into_id");

            migrationBuilder.CreateIndex(
                name: "ix_reason_proposal_ids",
                schema: "appeals",
                table: "reason",
                column: "proposal_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_reason_record_id_author_user_id",
                schema: "appeals",
                table: "reason",
                columns: new[] { "record_id", "author_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reason_record_id_status",
                schema: "appeals",
                table: "reason",
                columns: new[] { "record_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_report_target_id_reporter_user_id",
                schema: "appeals",
                table: "report",
                columns: new[] { "target_id", "reporter_user_id" },
                unique: true,
                filter: "status = 'open'");

            migrationBuilder.CreateIndex(
                name: "ix_report_target_kind_target_id_status",
                schema: "appeals",
                table: "report",
                columns: new[] { "target_kind", "target_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_revision_entity_kind_entity_id",
                schema: "appeals",
                table: "revision",
                columns: new[] { "entity_kind", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_summary_attempt_tried_at",
                schema: "appeals",
                table: "summary_attempt",
                column: "tried_at");

            migrationBuilder.CreateIndex(
                name: "ix_writing_restriction_user_id",
                schema: "appeals",
                table: "writing_restriction",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_draft_request",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "bill_card",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "comment_agreement",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "confirmed_person",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "confirmed_state",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "confirmed_support",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "daily_stat",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "description_ask",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "description_check_attempt",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "endorsement",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "flag",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "moderation_action",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "mp_response",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "organisation_code",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "organisation_invite",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "organisation_representative",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "organisation_statement",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "position",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "proposal_support",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "report",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "revision",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "summary_attempt",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "writing_restriction",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "comment",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "reason",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "organisation",
                schema: "appeals");

            migrationBuilder.DropTable(
                name: "bill_record",
                schema: "appeals");
        }
    }
}
