# AGENTS.md – Lietuva 2.0 (LT2)

Working notes for anyone (human or AI agent) changing this repository. `CLAUDE.md` only imports this file; edit this
file, not that one. Keep it short: it is read at the start of every session. Detail belongs in the files below, read
when the task needs them.

## Read on demand

| When you… | Read |
|---|---|
| change behaviour, a rule, a screen or wording | the design: [design/README.md](design/README.md) maps each section ("8.12", "6.2") to its file; read only the sections the change touches |
| need to find where something is | [agents/code-map.md](agents/code-map.md) |
| change a feature | its part of [agents/features.md](agents/features.md): class, route and test names, owner's decisions as built |
| change a page, component or island | [agents/interface.md](agents/interface.md) |
| touch sign-in, sessions, cookies, codes, tokens or personal data | [agents/security.md](agents/security.md) |
| write or change a test | [agents/testing.md](agents/testing.md) |
| touch the Seimas client or import | [agents/seimas-data.md](agents/seimas-data.md) |
| decide whether something is settled | [design/12-open.md](design/12-open.md) (open) and [design/12-decisions.md](design/12-decisions.md) |

When the code changes what one of these files says, correct it in the same change.

## What this is

Lietuva 2.0 (LT2) is a Seimas (Lithuanian parliament) engagement platform run by VšĮ LT2.0: MP profiles and votes from
Seimas open data; every active bill open on one page, where members say what they ask of MPs and why; the agenda,
following and emails; organisations, comments and public profiles; summaries to MPs and their responses. Voting with
delegation is not designed: do not build towards it.

## Nothing is launched yet

There is no production and there are no users (owner, 2026-11-16); the local stack and `test.lietuva2.lt` hold
invented data. Until the owner removes this section: no data is worth keeping (migrations may drop anything, no
backfill), no existing members to protect (no grandfathering, re-consent or notice), no backward compatibility (old
links, fields and stored values need not work), and no arguing from launch-time costs. The design's rules (privacy,
security, wording, tests) still hold as written, and nothing is pushed or published without the owner asking.

## The design is the source of truth

`design/` is the agreed design, one file per section. A section says what the product does today, with no history
(that is in git); what is designed and not built yet is marked "Not built". The owner's decisions that hold are in
`design/12-decisions.md`, what is still open in `design/12-open.md`. If the code and the design disagree, say so; do not
silently pick one. A rule changes by discussion with the owner first, then the design, then the code. Do not decide an
open item in code. When a change makes a section untrue, rewrite the section to what is true; do not add a dated note.

## Branches and the owner

- `master`: product code, changed only through branches with **merge commits, not squash**. `docs`: the concept website
  and discovery notes. `legacy`: the 2011–2020 platform; never modify.
- Never push, open a pull request or publish anything without the owner asking.
- Never start a subagent or background job on the Fable model; every agent names its model (no forks): Opus 5.5 for
  judgement (design, ambiguous cases, features, debugging, reviews), Sonnet 5.5 for mechanical sweeps whose brief makes
  every decision; when unsure, Opus. Fable plans, designs and reviews; the agents do the implementation.
- Discuss complex mechanics in chat first. The owner's suggestions are proposals: weigh them, say where you disagree.
  State each thing once, most important first, in plain language. Don't present undecided things as settled. Report
  what was verified and what was not; a test that did not run is not a pass.

## Stack

.NET 10, C# 14 · PostgreSQL, EF Core with Npgsql (snake_case, one `DbContext` and schema per module) · Minimal APIs under
`/api/v1` · Blazor Web App (static SSR for public pages, Interactive WebAssembly for signed-in features) · ASP.NET Core
Identity without passwords · Hangfire plus our own outbox · FluentValidation · Serilog, OpenTelemetry · xUnit,
Testcontainers, Playwright · Docker Compose behind Caddy on one EU VPS. Not used, on purpose: MediatR, MassTransit,
AutoMapper, Redis, a UI component library, any JavaScript framework.

## Commands

On Windows run every command in PowerShell, not Bash (Git Bash has broken mid-session); write multi-line scripts to a file
and run it. Commands must run unchanged on Linux too; scripts the build depends on are C# or Python.

```sh
dotnet build                                          # warnings are errors
dotnet test                                           # unit, architecture, integration (needs Docker)
dotnet test --project tests/Lt2.UnitTests             # one project (Microsoft.Testing.Platform)
python tools/run_tests.py e2e --order random          # a project in another order: default, forward, reverse, random[:SEED]
python deploy/init-secrets.py                         # once, and again when a secret is added
docker compose -f deploy/compose.yaml up --build      # full stack: https://lt2.localhost:8443, Mailpit :8025
docker exec lt2-worker-1 dotnet Lt2.Worker.dll jobs list               # the recurring jobs (design 6.3), no sign-in
docker exec lt2-worker-1 dotnet Lt2.Worker.dll jobs trigger parliament-members   # "Trigger now", audited
docker exec lt2-worker-1 dotnet Lt2.Worker.dll jobs outbox-retry       # emails that gave up are due again, audited
docker exec lt2-worker-1 dotnet Lt2.Worker.dll jobs backup-done       # a backup was made (the alert on a missed one, design 9.4)
docker exec lt2-worker-1 dotnet Lt2.Worker.dll seimas-probe           # does this server reach open data and e-seimas (IPv4, IPv6)
```

In a Claude Code cloud session, `.claude/hooks/session-start.sh` installs the pinned SDK (from the SDK image on
mcr.microsoft.com; the usual download host is blocked there) and starts Docker with `postgres:19` in the background, so
build, unit, architecture and integration tests run there too; it does nothing on a PC. If an integration test fails
to start its container, see `/tmp/lt2-session-start.log`.

If Windows has reserved port 8080, set `LT2_HTTP_PORT=8090` for every compose command. End-to-end tests run only with
`LT2_E2E_BASE_URL` set (`tools/run_tests.py e2e` sets it; `README.md` lists the variables).

**The end-to-end suite is not a merge gate (owner, 2026-11-18).** A change is checked by build, unit, architecture and
integration tests and a live look at the changed page on a running stack (Browser pane or screenshot), before merging
too. Run only the E2E classes that cover what changed, and only when it touches sign-in, codes, passkeys or sessions; how
an island starts (what a page does before WebAssembly is ready); or email flows through Mailpit. The full suite runs
before launch, or when the owner asks. An E2E test that keeps failing without finding a product fault (pixel layout
measurements, timing) is deleted, not patched again.

## Code rules

- **Modules.** Everything in a module is `internal` except its interface, DTOs and events. No module reads another
  module's tables. An effect in another module goes one of two ways, both in the caller's transaction: an outbox event
  (`IOutbox`) when it may follow after the commit (emails, notices, anything retried); or a write port in SharedKernel that
  takes the caller's `DbTransaction`, implemented by the owning module, when it must commit or roll back with the change
  and hold at once (an erasure, a withdrawn consent, a summary marked sent, a moderator's correction). The ports are listed
  in `agents/code-map.md`; a new one is added there.
- **The API is complete.** The UI uses only `/api/v1`, through client interfaces in `Lt2.Api.Contracts`: HTTP in the
  browser; on the server the clients only read, in-process. A write runs on the server only for a server-rendered form
  (feedback, sign-out, the MP mail and stop pages), with its endpoint's handler and checks; the interface itself refuses every other server
  write (`BrowserOnly`, `ServerWriteTests`). An operation's logic is one host handler that its endpoint and its server client
  both call (`agents/code-map.md`, "One handler per operation"). Every operation has an integration test over HTTP.
  **The exception, for new pages** (owner, 2026-12-28): what only a server-rendered page or form needs, with no island and
  no client in the browser, calls the module's interface directly and gets no endpoint, contract or client.
- **Public pages work without JavaScript** and are server-rendered; only signed-in features use WebAssembly. An action
  never reloads the page. UI conventions: `agents/interface.md`.
- **Counted rules are pure functions** with unit tests named as the rule (statistics, thresholds, eligibility, `GroupRules`).
- **Runtime settings** live in `config.setting`, every change audited; never hard-code a number the design calls a setting.
- **Technical names are English** (including element IDs, CSS selectors, and storage and resource keys). Public page paths
  and their query parameters may be Lithuanian. A fragment targeting an element uses its English ID. Keep the name Seimas
  and the fields in external data contracts as supplied.
- **Kinds are constants.** A closed set of string values that crosses layers (a kind, side, stage or status on the
  wire) is one `public static class` of `const string` in `src/Lt2.Vocabulary/<Area>Codes.cs` (namespace
  `Lt2.Vocabulary`, a project that references only the base library), used by the module, the pages and the client; never
  retype a value as a literal. Tests keep literals: they pin the wire format.
- **Imports are repeatable:** store every open-data response raw, parse separately, upsert by Seimas identifiers. The
  one exception: the e-seimas agenda documents (`agenda_snapshot`) are kept once per
  distinct text and deleted 90 days after their last fetch; nothing parses them again.
- A feature's parts are named alike across the solution: contract and validator in `Lt2.Api.Contracts/<Area>`, handler
  in its module's `Application/`, endpoint in `Lt2.Web/Endpoints/<Module>`, tests in the test projects (design 4).
- Times are UTC in the database; display and schedules use `Europe/Vilnius` through `VilniusTime`. Use `TimeProvider`,
  never `DateTime.Now`.
- Rules are checked where the data is written (a module service, for every caller), not only by HTTP validators.
  Limits that count rows are counted under a PostgreSQL advisory lock in the same transaction.
- Every email goes through `EmailLayout` and one `EmailRenderer<T>` per outbox kind (details: `agents/features.md`).
- User-facing text goes through `IStringLocalizer`, with literal keys (`T["Key"]`, not generated constants);
  `ResourceKeyTests` fails when a literal key is not in its `.resx`. User input is plain text, encoded on output; a typed text is shown
  through `TypedText`/`LongText` as paragraphs and lists (design 8.2, "A text's layout"), never Markdown; a new writing
  box for one carries `<TextLayoutHint>`.
- A new table goes on `DatabaseRoles.ReadableTables` or `WithheldTables` in the same change.

## Security and privacy (not negotiable in review)

A person's side on a bill is a political opinion: special-category data under GDPR. Details: `agents/security.md`.

- No endpoint, page, email, log line or admin screen reveals another person's position, administrators included. No
  per-person history of changed positions; trends come from daily aggregates.
- Logs carry no emails, positions, addresses or tokens; IPs are hashed. No real personal data in tests or fixtures; no
  secrets in the repository or images.
- Party group numbers only as `GroupRules` allows (`Digest:PartyGroupMinimum`).
- No passwords: an emailed code or a passkey. A staff role works only in a staff-passkey session; speaking for an MP
  needs a passkey session. Responses never reveal whether an email is registered.
- Session cookie only (`__Host-`, Secure, HttpOnly, SameSite=Lax), no tokens in the browser. Nothing non-essential in the
  browser, no third-party script, font, analytics or tracking (no cookie banner); a new cookie or storage key is a
  design change. No tracking in emails.
- Codes and tokens travel after the `#` of a link and in request bodies, never in addresses, except the one-click stop
  links mail programs send (MP mail, design 8.19.4; members' notices, 8.24.1): logged with the token replaced.
- Outbound requests go only to allowlisted hosts. Forwarding headers count only from `ReverseProxy:Address`. Pages for a
  signed-in session are `no-store`. CORS stays off; every write needs antiforgery and the Origin check, except those one-click stops
  and the Paysera webhook (design 8.30.5: its HMAC signature, and the order read back from Paysera).

## Wording and tone

- The interface is in **Lithuanian**; new copy is read by a native speaker before it is shown externally. Explanatory
  text follows design 8.15 (one short paragraph, the rest one click away); how: `agents/interface.md`.
- Nothing is worded as new or changed ("dabar", "nuo šiol", "nauja", "pasikeitė", "atnaujinta"): nobody has seen the site.
- Neutral-to-positive towards politicians: connection and explanation, not control; "skirtumas" over "atotrūkis";
  neutral chips, not warning colours.
- Numbers come from self-selected "Lietuva 2.0 dalyviai", never "the public" or a referendum; the bill's page, the
  summaries (page and email), the statistics page and the methodology say they are not a representative poll; lists of
  bills do not (owner, 2026-11-21). Planned Seimas dates are "Planuojama …", never a countdown.
- Dates as numbers are `yyyy-MM-dd` (`HH:mm`, Vilnius); a date in a form is a text field in that format, with a calendar
  button (`DatePick`) that fills it from the browser's own picker; the field itself is never `type="date"`.
- Terms: *dalyvis* (anyone taking part here; never *naudotojas* or *narys*, which is an MP's, a faction's or an office's), *kreipimasis* (appeal), *pozicija*, *argumentas* (reason), *atsakymas* (an MP's response), *suvestinė*
  (summary), "Man svarbu", *sritis*, *patikėtinis* (delegate, stage 4). Names are not declined: put an MP's name after a colon.
- Never promise that the service is free or ad-free, release dates, a public API, municipal councils (other than as part
  of the stage 2 idea, design 8.31) or the European Parliament, or a licence. Never name the 2013 referendum initiative.

## Test and example data

All fictional and the same everywhere: bill **XVP-0412** "Gyventojų pajamų mokesčio įstatymo pataisa", for 6 800, against
4 280; MP **Jonas Petraitis** (Reformų partija), "prieš" on it; MP **Ona Jonaitienė** (Pilietinė sąjunga); expert **Rūta
Mockutė**. Recorded Seimas responses in fixtures are real public data; everything about users is invented. Addresses end
in `@pavyzdys.test`, hosts are under `.test`; only rules about public mail services name real providers.
