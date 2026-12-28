using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lt2.Parliament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The column defaults come from the migrations this one replaced; the code writes every value itself.
            migrationBuilder.EnsureSchema(
                name: "parliament");

            migrationBuilder.CreateTable(
                name: "agenda_entry",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned_date = table.Column<DateOnly>(type: "date", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: true),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    added = table.Column<int>(type: "integer", nullable: false),
                    changed = table.Column<int>(type: "integer", nullable: false),
                    removed = table.Column<int>(type: "integer", nullable: false),
                    created_bills = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agenda_entry", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "agenda_snapshot",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<byte[]>(type: "bytea", nullable: false),
                    synthetic = table.Column<bool>(type: "boolean", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0))),
                    failure = table.Column<string>(type: "text", nullable: true),
                    rows = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agenda_snapshot", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "conclusion_document",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    found_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    body = table.Column<byte[]>(type: "bytea", nullable: true),
                    day = table.Column<DateOnly>(type: "date", nullable: true),
                    opinions_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    problem = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conclusion_document", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "debate_attempt",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate_attempt", x => x.agenda_item_id);
                });

            migrationBuilder.CreateTable(
                name: "fetch_state",
                schema: "parliament",
                columns: table => new
                {
                    request = table.Column<string>(type: "text", nullable: false),
                    raw_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    parsed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    parser_version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fetch_state", x => x.request);
                });

            migrationBuilder.CreateTable(
                name: "import_run",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    synthetic = table.Column<bool>(type: "boolean", nullable: false),
                    requests = table.Column<int>(type: "integer", nullable: false),
                    changes = table.Column<int>(type: "integer", nullable: false),
                    changed_answers = table.Column<int>(type: "integer", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_run", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "legal_act",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    adopted_on = table.Column<DateOnly>(type: "date", nullable: false),
                    published_on = table.Column<DateOnly>(type: "date", nullable: true),
                    published_read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tar_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    in_force_on = table.Column<DateOnly>(type: "date", nullable: true),
                    in_force_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    repealed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_legal_act", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "person",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: false),
                    first_name = table.Column<string>(type: "text", nullable: false),
                    last_name = table.Column<string>(type: "text", nullable: false),
                    slug = table.Column<string>(type: "text", nullable: false),
                    gender = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_person", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "planned_item",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    planned_date = table.Column<DateOnly>(type: "date", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: true),
                    source_url = table.Column<string>(type: "text", nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_planned_item", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "raw_document",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    request = table.Column<string>(type: "text", nullable: false),
                    service = table.Column<string>(type: "text", nullable: false),
                    url = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<byte[]>(type: "bytea", nullable: false),
                    synthetic = table.Column<bool>(type: "boolean", nullable: false),
                    import_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_raw_document", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reading_problem",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    address = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: true),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    detail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    first_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    times = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_problem", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "term",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_term", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "conclusion_opinion",
                schema: "parliament",
                columns: table => new
                {
                    document_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    makers = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    proposed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    part = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    opinion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conclusion_opinion", x => new { x.document_id, x.position });
                    table.ForeignKey(
                        name: "fk_conclusion_opinion_conclusion_document_document_id",
                        column: x => x.document_id,
                        principalSchema: "parliament",
                        principalTable: "conclusion_document",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "import_change",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    import_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    subject = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_import_change", x => x.id);
                    table.ForeignKey(
                        name: "fk_import_change_import_run_import_run_id",
                        column: x => x.import_run_id,
                        principalSchema: "parliament",
                        principalTable: "import_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "contact",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contact", x => x.id);
                    table.ForeignKey(
                        name: "fk_contact_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "body",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seimas_id = table.Column<long>(type: "bigint", nullable: false),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    slug = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_body", x => x.id);
                    table.ForeignKey(
                        name: "fk_body_term_term_id",
                        column: x => x.term_id,
                        principalSchema: "parliament",
                        principalTable: "term",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mandate",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: true),
                    nominating_party = table.Column<string>(type: "text", nullable: true),
                    elected_how = table.Column<string>(type: "text", nullable: true),
                    constituency = table.Column<string>(type: "text", nullable: true),
                    terms_served = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mandate", x => x.id);
                    table.ForeignKey(
                        name: "fk_mandate_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_mandate_term_term_id",
                        column: x => x.term_id,
                        principalSchema: "parliament",
                        principalTable: "term",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mp_stat",
                schema: "parliament",
                columns: table => new
                {
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    votes_held = table.Column<int>(type: "integer", nullable: false),
                    votes_taken_part = table.Column<int>(type: "integer", nullable: false),
                    votes_with_faction_position = table.Column<int>(type: "integer", nullable: false),
                    voted_with_faction = table.Column<int>(type: "integer", nullable: false),
                    free_votes = table.Column<int>(type: "integer", nullable: false),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mp_stat", x => new { x.person_id, x.term_id });
                    table.ForeignKey(
                        name: "fk_mp_stat_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_mp_stat_term_term_id",
                        column: x => x.term_id,
                        principalSchema: "parliament",
                        principalTable: "term",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "session",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_session", x => x.id);
                    table.ForeignKey(
                        name: "fk_session_term_term_id",
                        column: x => x.term_id,
                        principalSchema: "parliament",
                        principalTable: "term",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bill",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    e_seimas_url = table.Column<string>(type: "text", nullable: true),
                    lead_committee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    conclusions_sought_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    conclusions_tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill", x => x.id);
                    table.ForeignKey(
                        name: "fk_bill_body_lead_committee_id",
                        column: x => x.lead_committee_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "committee_entry",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: true),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    added = table.Column<int>(type: "integer", nullable: false),
                    changed = table.Column<int>(type: "integer", nullable: false),
                    removed = table.Column<int>(type: "integer", nullable: false),
                    created_bills = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_entry", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_entry_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_sitting",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    seimas_id = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    room = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    title = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    closed = table.Column<bool>(type: "boolean", nullable: false),
                    remote = table.Column<bool>(type: "boolean", nullable: false),
                    extraordinary = table.Column<bool>(type: "boolean", nullable: false),
                    cancelled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    agenda_items = table.Column<int>(type: "integer", nullable: true),
                    agenda_lines = table.Column<string>(type: "text", nullable: true),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_sitting", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_sitting_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "membership",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership", x => x.id);
                    table.ForeignKey(
                        name: "fk_membership_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_membership_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sitting",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    session_id = table.Column<long>(type: "bigint", nullable: false),
                    number = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    planned_starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    planned_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    stenogram_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sitting", x => x.id);
                    table.ForeignKey(
                        name: "fk_sitting_session_session_id",
                        column: x => x.session_id,
                        principalSchema: "parliament",
                        principalTable: "session",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bill_outcome",
                schema: "parliament",
                columns: table => new
                {
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    decided_on = table.Column<DateOnly>(type: "date", nullable: true),
                    act_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    found_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_outcome", x => x.bill_id);
                    table.ForeignKey(
                        name: "fk_bill_outcome_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "bill_proposal",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    registered_on = table.Column<DateOnly>(type: "date", nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    withdrawn = table.Column<bool>(type: "boolean", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    institution = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_proposal", x => x.id);
                    table.ForeignKey(
                        name: "fk_bill_proposal_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_conclusion",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    consensus = table.Column<bool>(type: "boolean", nullable: false),
                    votes_for = table.Column<int>(type: "integer", nullable: true),
                    votes_against = table.Column<int>(type: "integer", nullable: true),
                    votes_abstain = table.Column<int>(type: "integer", nullable: true),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    entered_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_conclusion", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_conclusion_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_conclusion_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "committee_item",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_committee_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_committee_item_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_item_body_body_id",
                        column: x => x.body_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_committee_item_committee_entries_entry_id",
                        column: x => x.entry_id,
                        principalSchema: "parliament",
                        principalTable: "committee_entry",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agenda_item",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    sitting_id = table.Column<long>(type: "bigint", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    number = table.Column<string>(type: "text", nullable: true),
                    title = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: true),
                    position = table.Column<int>(type: "integer", nullable: true),
                    listed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_agenda_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_agenda_item_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_agenda_item_sitting_sitting_id",
                        column: x => x.sitting_id,
                        principalSchema: "parliament",
                        principalTable: "sitting",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bill_proposal_author",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_proposal_author", x => new { x.proposal_id, x.position });
                    table.ForeignKey(
                        name: "fk_bill_proposal_author_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bill_proposal_author_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "proposal_attempt",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    asked_provider = table.Column<bool>(type: "boolean", nullable: false),
                    next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    moderator_changes = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_attempt", x => x.proposal_id);
                    table.ForeignKey(
                        name: "fk_proposal_attempt_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "proposal_description",
                schema: "parliament",
                columns: table => new
                {
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                    text = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_description", x => x.proposal_id);
                    table.CheckConstraint("ck_proposal_description_source", "source IN ('ai', 'moderator')");
                    table.ForeignKey(
                        name: "fk_proposal_description_bill_proposal_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "parliament",
                        principalTable: "bill_proposal",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "debate",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    stenogram_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    written_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate", x => x.agenda_item_id);
                    table.ForeignKey(
                        name: "fk_debate_agenda_item_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "agenda_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "speech",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    seimas_person_id = table.Column<long>(type: "bigint", nullable: true),
                    person_id = table.Column<Guid>(type: "uuid", nullable: true),
                    speaker_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    speaker_role = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_speech", x => x.id);
                    table.ForeignKey(
                        name: "fk_speech_agenda_item_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "agenda_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_speech_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "vote",
                schema: "parliament",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false),
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    held_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    wording = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    kind_override = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    stage_override = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    overridden_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    overridden_by = table.Column<Guid>(type: "uuid", nullable: true),
                    override_statement = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_consensus = table.Column<bool>(type: "boolean", nullable: false),
                    has_result = table.Column<bool>(type: "boolean", nullable: false),
                    @for = table.Column<int>(name: "for", type: "integer", nullable: true),
                    against = table.Column<int>(type: "integer", nullable: true),
                    abstain = table.Column<int>(type: "integer", nullable: true),
                    voted = table.Column<int>(type: "integer", nullable: true),
                    seats = table.Column<int>(type: "integer", nullable: true),
                    adopted_by_status = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    official_note = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vote", x => x.id);
                    table.ForeignKey(
                        name: "fk_vote_agenda_item_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "agenda_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vote_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "debate_speaker",
                schema: "parliament",
                columns: table => new
                {
                    agenda_item_id = table.Column<long>(type: "bigint", nullable: false),
                    speaker_key = table.Column<string>(type: "character varying(220)", maxLength: 220, nullable: false),
                    text = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    motive = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reply = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    replied_by = table.Column<string>(type: "character varying(220)", maxLength: 220, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_debate_speaker", x => new { x.agenda_item_id, x.speaker_key });
                    table.ForeignKey(
                        name: "fk_debate_speaker_debate_agenda_item_id",
                        column: x => x.agenda_item_id,
                        principalSchema: "parliament",
                        principalTable: "debate",
                        principalColumn: "agenda_item_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ballot",
                schema: "parliament",
                columns: table => new
                {
                    vote_id = table.Column<long>(type: "bigint", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    faction_label = table.Column<string>(type: "text", nullable: true),
                    faction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    choice = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ballot", x => new { x.vote_id, x.person_id });
                    table.ForeignKey(
                        name: "fk_ballot_body_faction_id",
                        column: x => x.faction_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_ballot_person_person_id",
                        column: x => x.person_id,
                        principalSchema: "parliament",
                        principalTable: "person",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ballot_vote_vote_id",
                        column: x => x.vote_id,
                        principalSchema: "parliament",
                        principalTable: "vote",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "faction_position",
                schema: "parliament",
                columns: table => new
                {
                    vote_id = table.Column<long>(type: "bigint", nullable: false),
                    faction_label = table.Column<string>(type: "text", nullable: false),
                    faction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    position = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    @for = table.Column<int>(name: "for", type: "integer", nullable: false),
                    against = table.Column<int>(type: "integer", nullable: false),
                    abstain = table.Column<int>(type: "integer", nullable: false),
                    did_not_vote = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_faction_position", x => new { x.vote_id, x.faction_label });
                    table.ForeignKey(
                        name: "fk_faction_position_body_faction_id",
                        column: x => x.faction_id,
                        principalSchema: "parliament",
                        principalTable: "body",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_faction_position_vote_vote_id",
                        column: x => x.vote_id,
                        principalSchema: "parliament",
                        principalTable: "vote",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "vote_bill",
                schema: "parliament",
                columns: table => new
                {
                    vote_id = table.Column<long>(type: "bigint", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vote_bill", x => new { x.vote_id, x.bill_id });
                    table.ForeignKey(
                        name: "fk_vote_bill_bill_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "parliament",
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_vote_bill_vote_vote_id",
                        column: x => x.vote_id,
                        principalSchema: "parliament",
                        principalTable: "vote",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_agenda_entry_planned_date_entered_at",
                schema: "parliament",
                table: "agenda_entry",
                columns: new[] { "planned_date", "entered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_agenda_item_bill_id",
                schema: "parliament",
                table: "agenda_item",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_item_sitting_id",
                schema: "parliament",
                table: "agenda_item",
                column: "sitting_id");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_snapshot_last_fetched_at",
                schema: "parliament",
                table: "agenda_snapshot",
                column: "last_fetched_at");

            migrationBuilder.CreateIndex(
                name: "ix_agenda_snapshot_synthetic",
                schema: "parliament",
                table: "agenda_snapshot",
                column: "synthetic",
                filter: "synthetic");

            migrationBuilder.CreateIndex(
                name: "ix_ballot_faction_id",
                schema: "parliament",
                table: "ballot",
                column: "faction_id");

            migrationBuilder.CreateIndex(
                name: "ix_ballot_person_id",
                schema: "parliament",
                table: "ballot",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_lead_committee_id",
                schema: "parliament",
                table: "bill",
                column: "lead_committee_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_number",
                schema: "parliament",
                table: "bill",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_bill_id_registered_on",
                schema: "parliament",
                table: "bill_proposal",
                columns: new[] { "bill_id", "registered_on" });

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_source_id",
                schema: "parliament",
                table: "bill_proposal",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_proposal_author_person_id",
                schema: "parliament",
                table: "bill_proposal_author",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_body_term_id_seimas_id",
                schema: "parliament",
                table: "body",
                columns: new[] { "term_id", "seimas_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_body_term_id_slug",
                schema: "parliament",
                table: "body",
                columns: new[] { "term_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_conclusion_bill_id_body_id_day",
                schema: "parliament",
                table: "committee_conclusion",
                columns: new[] { "bill_id", "body_id", "day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_conclusion_body_id_day",
                schema: "parliament",
                table: "committee_conclusion",
                columns: new[] { "body_id", "day" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_entry_body_id_day_entered_at",
                schema: "parliament",
                table: "committee_entry",
                columns: new[] { "body_id", "day", "entered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_entry_entered_at",
                schema: "parliament",
                table: "committee_entry",
                column: "entered_at");

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_bill_id_gone_at",
                schema: "parliament",
                table: "committee_item",
                columns: new[] { "bill_id", "gone_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_body_id_day_gone_at",
                schema: "parliament",
                table: "committee_item",
                columns: new[] { "body_id", "day", "gone_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_day",
                schema: "parliament",
                table: "committee_item",
                column: "day");

            migrationBuilder.CreateIndex(
                name: "ix_committee_item_entry_id",
                schema: "parliament",
                table: "committee_item",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_body_id_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "body_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_seimas_id_body_id",
                schema: "parliament",
                table: "committee_sitting",
                columns: new[] { "seimas_id", "body_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_committee_sitting_starts_at",
                schema: "parliament",
                table: "committee_sitting",
                column: "starts_at");

            migrationBuilder.CreateIndex(
                name: "ix_conclusion_document_bill_number",
                schema: "parliament",
                table: "conclusion_document",
                column: "bill_number");

            migrationBuilder.CreateIndex(
                name: "ix_conclusion_document_status",
                schema: "parliament",
                table: "conclusion_document",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_contact_person_id_kind_value",
                schema: "parliament",
                table: "contact",
                columns: new[] { "person_id", "kind", "value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_debate_attempt_tried_at",
                schema: "parliament",
                table: "debate_attempt",
                column: "tried_at");

            migrationBuilder.CreateIndex(
                name: "ix_faction_position_faction_id",
                schema: "parliament",
                table: "faction_position",
                column: "faction_id");

            migrationBuilder.CreateIndex(
                name: "ix_import_change_import_run_id",
                schema: "parliament",
                table: "import_change",
                column: "import_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_import_run_started_at",
                schema: "parliament",
                table: "import_run",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_legal_act_adopted_on",
                schema: "parliament",
                table: "legal_act",
                column: "adopted_on");

            migrationBuilder.CreateIndex(
                name: "ix_mandate_person_id_term_id",
                schema: "parliament",
                table: "mandate",
                columns: new[] { "person_id", "term_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mandate_term_id",
                schema: "parliament",
                table: "mandate",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_membership_body_id",
                schema: "parliament",
                table: "membership",
                column: "body_id");

            migrationBuilder.CreateIndex(
                name: "ix_membership_person_id_body_id_from",
                schema: "parliament",
                table: "membership",
                columns: new[] { "person_id", "body_id", "from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mp_stat_term_id",
                schema: "parliament",
                table: "mp_stat",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_person_seimas_person_id",
                schema: "parliament",
                table: "person",
                column: "seimas_person_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_person_slug",
                schema: "parliament",
                table: "person",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_planned_item_bill_number_gone_at",
                schema: "parliament",
                table: "planned_item",
                columns: new[] { "bill_number", "gone_at" });

            migrationBuilder.CreateIndex(
                name: "ix_proposal_attempt_tried_at",
                schema: "parliament",
                table: "proposal_attempt",
                column: "tried_at");

            migrationBuilder.CreateIndex(
                name: "ix_raw_document_request_sha256",
                schema: "parliament",
                table: "raw_document",
                columns: new[] { "request", "sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_raw_document_synthetic",
                schema: "parliament",
                table: "raw_document",
                column: "synthetic",
                filter: "synthetic");

            migrationBuilder.CreateIndex(
                name: "ix_reading_problem_first_at",
                schema: "parliament",
                table: "reading_problem",
                column: "first_at");

            migrationBuilder.CreateIndex(
                name: "ix_reading_problem_last_at",
                schema: "parliament",
                table: "reading_problem",
                column: "last_at");

            migrationBuilder.CreateIndex(
                name: "ix_session_term_id",
                schema: "parliament",
                table: "session",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_sitting_session_id",
                schema: "parliament",
                table: "sitting",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_sitting_starts_at",
                schema: "parliament",
                table: "sitting",
                column: "starts_at");

            migrationBuilder.CreateIndex(
                name: "ix_speech_agenda_item_id",
                schema: "parliament",
                table: "speech",
                column: "agenda_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_speech_person_id",
                schema: "parliament",
                table: "speech",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_vote_agenda_item_id",
                schema: "parliament",
                table: "vote",
                column: "agenda_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_vote_bill_id",
                schema: "parliament",
                table: "vote",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_vote_held_at",
                schema: "parliament",
                table: "vote",
                column: "held_at");

            migrationBuilder.CreateIndex(
                name: "ix_vote_bill_bill_id",
                schema: "parliament",
                table: "vote_bill",
                column: "bill_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agenda_entry",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "agenda_snapshot",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "ballot",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "bill_outcome",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "bill_proposal_author",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_conclusion",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_item",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_sitting",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "conclusion_opinion",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "contact",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "debate_attempt",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "debate_speaker",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "faction_position",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "fetch_state",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "import_change",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "legal_act",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "mandate",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "membership",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "mp_stat",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "planned_item",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "proposal_attempt",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "proposal_description",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "raw_document",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "reading_problem",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "speech",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "vote_bill",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "committee_entry",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "conclusion_document",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "debate",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "import_run",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "bill_proposal",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "person",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "vote",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "agenda_item",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "bill",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "sitting",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "body",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "session",
                schema: "parliament");

            migrationBuilder.DropTable(
                name: "term",
                schema: "parliament");
        }
    }
}
