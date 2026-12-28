# 9. Hosting and operations

## 9.1 Layout

One EU VPS running Docker Compose (`deploy/compose.yaml`, project `lt2`). At least 2 vCPU and 8 GB RAM; 4 vCPU and
16 GB is comfortable. The data-centre location is inside the EU.

| Container | Role |
|---|---|
| `caddy` | The published HTTP and HTTPS ports (HTTP/3 too), certificates (ACME, or Caddy's own CA locally), compression, the 1 MB request limit, no `Server` header; forwards to `web`. Its logs drop client addresses and headers and replace invitation codes and the tokens of MPs' and members' mail links. |
| `web` | API and Blazor host, with the Hangfire dashboard. One instance. |
| `worker` | Hangfire servers: imports, agenda documents, summaries, follow emails, outbox, phone notifications (8.34, a loop of its own that looks every three seconds). One instance. The Seimas import (scheduled and by hand, 7.2) has its own queue and two workers of its own, so however long it runs the other jobs keep their two; a job that finds its earlier run still running (aggregates, agenda documents, summaries, follow emails, AI summaries) skips that run at once, saying so on its job page ("Skipped"), and its next run does the work. |
| `migrator` | Creates roles, applies migrations and grants, then exits; `web` and `worker` start after it succeeds. |
| `postgres` | PostgreSQL 19, reachable only on the internal network. |
| `mailpit` | Profiles `local` and `mailpit`: catches every email. |
| `seimas-standin` | Profile `local` only: the stand-in for the Seimas open data, with invented answers; never built by `deploy/Dockerfile` nor sent to a server. |

The .NET containers run with a read-only file system, all capabilities dropped and `no-new-privileges`. Secrets are files
(`deploy/secrets/`, or `LT2_SECRETS_DIR`), made by `deploy/init-secrets.py`, mounted under `/run/secrets` and never
committed. Per-client request limits are the application's (6.4), not Caddy's.

**Not built.** Two `web` instances behind Caddy so a deploy does not drop requests; a `backup` container (pgBackRest:
continuous WAL archiving and scheduled full backups to EU object storage, encrypted); an `otel-collector` container;
host hardening (SSH by key only on a non-default port for a named deploy user, firewall closed except 80 and 443,
automatic security updates, CrowdSec or fail2ban, Docker with user namespaces); a CDN with DDoS protection in front of
Caddy. A single VPS is a single point of failure, acceptable only with rehearsed recovery: at most a few minutes of data
lost (WAL archiving) and back on a fresh VPS within a few hours from backups and the compose files.

## 9.2 Environments

`local`: Docker Compose with real Seimas open data and Mailpit (`deploy/.env`, profile `mailpit`), at
`https://lt2.localhost:8443`. The stand-in is opt-in for demonstrations and end-to-end tests
(`deploy/standin.env`, profile `local`, a separate Compose project). The trial below is a staging environment.
There is no production.

**The trial on the owner's VPS.** It deploys `master` as an isolated Compose project (`lt2`) on the owner's Hostinger
VPS, which also runs the owner's other sites:

- **Data and emails.** The parliament data is the real Seimas open data (owner, 2026-11-25); the members' activity on
  it is invented (`--demo-activity`, 8.26.5) and every page says so; emails are caught by Mailpit and never delivered.
  Registration needs an invitation code made for this server, not the one in `deploy/.env`. The request limits are the
  code's defaults.
- **Behind the server's proxy.** Ports 80 and 443 belong to the Caddy that already serves the other sites. LT2 does
  not start its own Caddy there: that Caddy gets one site block for LT2's hostname and reaches `web` over its Docker
  network (`deploy/compose.shared-proxy.yaml`, `deploy/shared-proxy.Caddyfile`). The block keeps what LT2's own
  Caddyfile does (compression, the 1 MB request limit, no `Server` header, the forwarded scheme), writes no access log
  for the site, and adds `X-Robots-Tag: noindex, nofollow` and a `/robots.txt` that disallows everything except the
  link-preview fetchers (Facebook and Messenger, X, LinkedIn, Slack, Telegram, WhatsApp, Discord; owner, 2026-11-26), since a
  trial must be neither indexed nor crawled (the robots file also keeps out crawlers that collect pages for purposes
  other than search, which `noindex` does not) while a shared link still shows its preview (8.22.5): those fetchers read
  only the page shared and index nothing.
  Forwarding headers count only from that Caddy (`LT2_PROXY_HOST`). Errors that Caddy itself logs for LT2 (a 502 while
  `web` restarts) are written without the client's address, headers and the page's address, which can hold a link's token
  (6.8): log options at the top of its file, for logger names only LT2's blocks use. They touch the other sites in one
  thing: Caddy's line about an answer that broke off half-way has one name for all sites and loses those fields for all. Nothing else on the server is changed: no other site's block, container, volume, port or firewall rule.
- **Reading the caught emails.** Whoever reads Mailpit reads every sign-in code and can sign in to any account (a staff
  account only as an ordinary member, 6.2), so it is never open. Its web interface has its own hostname, served by the
  server's Caddy over HTTPS only and marked `noindex`, and Mailpit itself asks for a name and password (its own password
  file, `mailpit_ui_auth`, generated on the server). The password is in a root-only file on the server and in one copy
  that the owner keeps in their own private storage, to read the emails from another device. It is nowhere else: in no
  repository and on no developer's machine. Whoever changes the password replaces the owner's copy too. Its own
  hostname, not a path of the site: the viewer shows the HTML of emails and must not share the site's origin. No port
  is opened for it; the SMTP port stays on the internal network. The newest 500 emails are kept on the server's disk (a
  Docker volume) and survive a deploy (owner, 2026-12-27); older ones are deleted as new ones come. Locally Mailpit stays
  without a password and keeps nothing over a restart.
- **Delivery.** Images are built from the deployed commit, tagged with it (`LT2_IMAGE_TAG`), and copied to the server
  over SSH; nothing is pushed to a registry. They are built either on the developer's machine or by the `deploy-trial`
  GitHub Actions workflow, which only the owner approves (owner, 2026-11-28); its key can run nothing on the server but
  the deploy command (`deploy/trial-deploy.sh`), which also rolls back to the version before. The workflow keeps the
  built files with its run for 7 days, so a failed deploy is repeated without building; they hold only what is built
  from the public repository, no secrets. A machine of GitHub's that cannot connect to the server leaves the deploy to
  another one, up to four; a deploy that fails on the server is not repeated by itself. The migrator runs once
  per deploy, after a copy of the database (`pg_dump`, custom format) is written to a root-only directory on the server,
  the last five kept; when the copy fails, nothing is deployed. After the restart the deploy fails unless `/health/ready`
  answers and the worker, which has no health address, is running and has not restarted 20 seconds on; a failed deploy
  leaves going back to the `rollback` command (the database stays as migrated).
- **Not built there:** the host hardening, two `web` instances, backups, telemetry, the alerts that 9.4
  lists as not built, real email.

**Not built.** A separate staging and production pair: staging on its own small VPS or isolated project, synthetic
data only, emails captured and never delivered, never receiving production data.

## 9.3 Delivery

GitHub Actions (`.github/workflows/ci.yml`) on every push to `master` and every pull request: restore, build (warnings
are errors), a NuGet audit of direct and transitive packages, unit, architecture and integration tests; then a second
job, only when the workflow is started by hand (the end-to-end suite is not a merge gate), starts the compose stack and
runs the end-to-end tests against it. Pull requests do not build the images; an architecture test
(`DockerfileRestoreTests`) holds `deploy/Dockerfile`'s hand-written restore layer to the projects the web, worker and
migrator reference, the image build's usual fault.

The migrator holds a PostgreSQL advisory lock from its first step to its last, so a second copy started at the same
time (a hand run during a deploy) waits for the first instead of changing roles and grants alongside it.

**Not built.** An image per commit in a container registry and a manual, approved deploy step: pull by digest, run
`Lt2.Migrator`, start the new `web` instances, check health, stop the old ones, with schema changes following
expand-then-contract so the old and new versions can run side by side.

## 9.4 Watching it

- Health endpoints: `/health/live` (liveness), `/health/ready` (readiness) and `/health/email` (whether emails go).
- **The alert about email comes from outside.** An email of ours cannot say that our emails have stopped, so the site only
  answers whether they go, and a monitoring service outside our server asks every few minutes and tells the owner through
  its own channels. The same service watches `/health/ready`, which covers a server or a site that is down. `/health/email`
  is open to anyone, like the other two; it answers 200 with `ok`, or 503 with the words below, separated by spaces: no
  number, time or address. It is no part of readiness: the site serves its pages while emails wait. An answer is kept for
  10 seconds, so however often the address is asked, the outbox is read at most that often.

  | Word | What has stopped | When |
  |---|---|---|
  | `worker` | The worker is not looking for due emails, so nothing goes | Its pulse (`notify.pulse`, `outbox`, written every 30 seconds) is 5 minutes old, or there is none |
  | `codes` | Sign-in codes and account security emails | One has been due for 3 minutes, whatever the reason, a reached ceiling included: a code is good for 10. A code between two failed tries has waited since it was first due. Codes that ran out, or were replaced by a newer one, unsent in the last 24 hours keep it on until one goes |
  | `notices`, `mp`, `alerts` | The members' and the team's notices; the MPs' emails; the alerts below | Emails are due and none has gone on that stream for 30 minutes, so a long batch that is going is no alert; a stream at its daily ceiling (8.19.3) waits on purpose, and counts only when one email has waited 24 hours |
  | `failed` | Emails that gave up after their retries; an address refused for good is not one (8.19.6) | Five or more in the last 24 hours; it ends when they are due again (`jobs outbox-retry`, 6.3) or a day later |
  | `unknown` | The outbox could not be read | The database did not answer |

  Why a stream has stopped is in the worker's log (8.19.6: refused, or the mail server not reached). The limits are
  constants, tied to the pauses and to how long a code is good for (`OutboxAlertRules`).
- **The site's own alerts** go by email to the moderators and administrators, each choosing for themselves which ones to get;
  until they tick one they get none. Every five minutes the worker (the job `alerts`) looks at each:

  | Alert | Raised when |
  |---|---|
  | `emails-stopped` | `/health/email` would name anything but `worker`: a silent worker sends no alert either, so only the outside monitor can tell of it |
  | `bounces` | In 24 hours at least 3 MPs' addresses were refused by their mail server, and that is at least 5 % of the emails to MPs. Plain SMTP tells only of a refusal at once, not of a later bounce (8.19.6) |
  | `import-late` | The last import that succeeded ended more than 6 hours ago, or none has in 6 hours of trying |
  | `agenda-failing` | The reader of the draft agenda documents (8.4) failed 3 runs in a row; while it is switched off nothing is looked at, and the page says "Netikrinama: ši dalis išjungta" |
  | `backup-missed` | The backup script last said `jobs backup-done` more than 26 hours ago; before the first time nothing is expected |
  | `certificate` | The certificate the site serves at its own address ends in less than 10 days; Caddy renews it a month before. Read at most once an hour, over a connection to the site's own address and nowhere else, refused once the date is seen; not on a local address |
  | `registrations` | At least 50 registrations in 24 hours, and at least 3 times the usual day of the 14 days before |

  Who chose an alert gets an email when an alert is raised, one a day while it stays raised, and one when it is over: 30 minutes
  after the readings turned good, or what is watched was switched off, so what comes and goes is one alert. What cannot be looked at (`unknown`) neither raises
  an alert nor ends one. A later email about an alert takes the place of an earlier one still waiting. The emails hold what
  was seen, in one sentence, and what to look at: never a person. The limits are constants (`AlertRules`,
  `ImportAlertRules`, `RegistrationAlertRules`); what is chosen is which alerts one gets.
- **The staff's page "Įspėjimai"** (`/moderavimas/ispejimai`, linked from "Moderavimas" and from the settings; the moderators'
  policy, 6.3): every alert with a tick box for oneself, saved at once, when it is raised, what it says now, and "Šio įspėjimo
  niekas negauna" where nobody chose it; never who did. A button sends a test email to oneself. The emails go to the
  account's own address, and only while the account
  holds an activated moderator's or administrator's role, looked at when they are written and again when they are sent (so with
  the test email and the email about a summary to look through, 8.19): a choice made in a role taken away sends nothing. An alert no
  longer chosen and not yet sent is withdrawn. A changed choice is audited; the choice is in the person's export and goes
  with the account.
- **The alerts are an email stream of their own** (`alerts`, 8.19.3, 9.6), with no daily ceiling. Until it has its own SMTP
  account an alert that emails have stopped waits in the same queue as they do, and where all mail is caught it reaches
  nobody.
- Telemetry: Serilog and OpenTelemetry traces, metrics and logs go over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set;
  health requests are not traced. Failed imports and summary runs are logged as errors.

**Not built.** The monitoring service itself is not chosen or set up; one telemetry backend with EU storage (a hosted
free tier or a self-hosted single-node stack) with dashboards (request errors, import freshness, outbox age, digest runs, email bounces,
registrations per day); the backups themselves (9.1), so nothing says `jobs backup-done` yet; an own SMTP account for the alerts; runbooks in `deploy/runbooks/` (restore from backup,
rotate secrets, stop all outgoing email, respond to a data incident, including the 72-hour notification duty); a
restore drill before launch and every quarter.

## 9.5 Database connections

PostgreSQL allows a fixed number of connections; when the pools of all parts together ask for more, it refuses new ones
and every part fails at once. So the pools have a budget, set explicitly and checked by a test
(`tests/Lt2.ArchitectureTests/ConnectionBudgetTests.cs`):

| Who | Pool | Where it is set |
|---|---|---|
| PostgreSQL `max_connections` | 150, of which 3 are kept for superusers | `deploy/compose.yaml` (`command`) |
| `web`, per instance | 25; the budget allows four instances at once (two, plus two new ones during a deploy) = 100 | `src/Lt2.Web/appsettings.json` `Database:MaxPoolSize` |
| `worker` (modules, outbox, jobs) | 10 | `src/Lt2.Worker/appsettings.json` `Database:MaxPoolSize` |
| Hangfire inside the worker | 10 (its own pool) | `src/Lt2.Worker/appsettings.json` `Database:HangfireMaxPoolSize` |
| `migrator` | 5 | `src/Lt2.Migrator/appsettings.json` `Database:MaxPoolSize` |
| Left for psql, backups, the read-only role | 22 (the test requires at least 20) | |

A host that does not set a size gets 10, never Npgsql's default of 100. Each pool names its connections
(`lt2-web`, `lt2-worker`, `lt2-hangfire`, `lt2-migrator`) so `pg_stat_activity` shows who holds what. A burst larger
than a pool waits for a free connection (up to Npgsql's 15-second timeout) instead of opening more. The web host's
connections go back to its pool as they are, without the reset (`Database:NoResetOnClose`), because nothing there keeps
state in a session: its advisory locks are transaction-level and it sets nothing on a connection. The worker and the
migrator reset theirs, because the import, the jobs' single runs and the migrations take session-level advisory locks.
The web host's connections keep their statements prepared (`Database:MaxAutoPrepare`, 200 a connection): PostgreSQL
otherwise plans every statement each time, which in the load test took it four times longer than running them. The
Parliament and Appeals modules' contexts are pooled, since a page makes one for each read.

A bill's page is built from a few reads, however many arguments and marks it has: the record, the bill's catalogue entry,
its final vote, its rejection and its planned date are each read once per GET or HEAD request and shared by the page, its
islands, the summaries' lines and every module that asks (`RecordOfRequest` and the Appeals module's `RecordsOfRequest`,
the web host's `CatalogueOfRequest` and `AgendaOfRequest`; one request's, nothing kept after it; any other request reads
afresh); the arguments' order counts the bill's marks once, over that bill's positions only, and both sides' first pages
are read together, with their authors' names, profiles and comment counts read once; whether bills are finished, and an
MP's ballots at their final votes, are read for the bills asked about in one query each, never bill by bill or from the
whole list of active bills; the discussions of a list
come in one request, their targets read in one query per kind (8.23). `BillPageReadTests` holds the page's count of
database commands where it was measured. The session's staff rules (6.2) and MP link (8.5.4) are read in one statement,
once per request, and shared by every check in it; a change to them in the request makes the next check read again.

**The shared reads.** Most of what a member's page reads is the same for everyone: the bill, its counts, arguments and
comments, the lists, the votes, the MPs. The web host keeps such an answer for **5 seconds** in its memory and gives it to
every page rendered meanwhile, a member's too (`SharedReads`; `appsettings.json` `SharedReads:Seconds`, an option of the
host, 0 turns it off). The rules:

- Only the reads on the list `SharedReads.Methods`, none of which depends on who asks (`SharedReadsTests` asks each as a
  visitor, a member, a representative and a moderator); never what is the caller's own: their side, marks, follows,
  comments and "Mano" lists are read for them every time.
- Only pages take them. An API request, and any write, reads the database.
- A successful write through the API ends at once, before its answer is sent, what it may have changed: a write about one
  bill that bill's reads and every read that names no bill (the lists), any other write all of them. So a member sees
  their own side in the totals at once. An answer read while such a write was going on is not kept. What the worker changes
  shows within the 5 seconds.

**The visitors' copy.** A signed-out visitor's public page is the same for every visitor (6.8), so the web host keeps its
HTML for **10 seconds** and answers other visitors from it (ASP.NET Core's output cache in the web process's memory,
`VisitorCache`; `appsettings.json` `VisitorCache:Seconds`, an option of the host, 0 turns it off). The rules:

- Only a GET or HEAD without the session cookie and without a signed-in user reads or fills it; a member's page, even one
  whose session has ended but whose browser still sends the cookie, is always rendered.
- Only the public pages listed in `VisitorCache.Pages` (the start page, the agenda, the lists of bills, a bill's page and
  its history, votes, MPs, factions and committees, organisations, members' public profiles, statistics, summaries, the
  methodology and the rules); never the API, a private, staff, MP-link, stop-link or one-time-link page, which are also
  refused by path on every request.
- Only an answer 200 of `text/html` with no `Set-Cookie`, nothing forbidding storage, and a request that did not end early.
- A copy is per path (case kept), the whole query, and whether Blazor's enhanced navigation asked; a request for the same
  page while it is being rendered waits for that render instead of rendering it again.
- A successful write through the API evicts at once what it changed, before its answer is sent: a write about one bill
  (a side, an argument, the description, a planned date, a mark on an argument or a comment) that bill's page and history
  and the front page; any other write (a comment, a statement, a response, a moderator's action, a profile or an account)
  every copy. Sign-in, the bot check and a write that changes no page for anyone else (`ChangesNoPage`: noting that a member
  opened a bill, finishing a registration, asking for similar arguments, a staff member's choice of alerts) evict nothing. What else shows the change (the lists of bills, a member's or an
  organisation's page after a bill's write) and what the worker changes (imports, the summary and closing jobs, the
  members' emails' effects) shows within 15 seconds: the 10 of the copy and the 5 of the reads it was made from. A visitor's page that started rendering before a write and ends
  after it may be kept with the older numbers, for those seconds at most.
- A page answered from the copy still counts as a view (8.27) and still carries the security headers.

The copy and the shared reads are per web process: with one `web` instance there is one of each. Two instances would each
keep their own, and a write would end only its own instance's; the others' would show the change within the seconds.

Side counts and surge notes are counted from the sides themselves, for a list of bills at once, from two indexes on `appeals.position`
(`record_id, side, member_since` and `record_id, created_at` including `member_since`), so a count reads only the index
entries of the bills it counts, never the whole table.

**Pages under load.** The web host renders at most 8 pages at once, with 32 more waiting their turn in order; a page
beyond that is answered at once with 503, `Retry-After: 5` and a short page of its own ("Svetainė šiuo metu užimta"), and so
is a page not done within 15 seconds, its wait included (`PageLoad`, `appsettings.json` `PageLoad`; options of the host,
not runtime settings). The numbers are sized for the smallest VPS (2 vCPU): in the load test the web process was the limit,
serving about 46 pages a second at saturation, about 7 in progress at once; more at once only made each slower, and requests
then waited up to a minute. Only pages are limited: the API has its per-client limits (6.4) and carries a member's actions,
and the health checks, static files and link-preview images are not pages. A page's reads stop with its request: when the
visitor has gone or the time is up, the render ends at its next read (answered 499 or 503), instead of finishing for nobody.

Static files (the WebAssembly runtime, styles, scripts, images) are answered straight after routing, before
authentication, so a signed-in browser's start (dozens of parallel downloads) never looks up the session in the
database. Pages and the API still check the session on every request, so an ended session stops working at once.
Browsers keep them for a year, as their addresses change with their content: the SDK puts a fingerprint in a style's or a
script's address, and a font file's own name carries its hash. Our styles and scripts are sent without their comments and
line breaks, which a Release build takes out (`src/Minify.targets`); a style's values are also written shorter (`#ffffff` as `#fff`), and no name or statement of a script is rewritten. A server error is sent with `Cache-Control: no-store`, so no browser or proxy keeps it; Caddy caches nothing (the only copy of
a page is the visitors' copy above, in the web process).

## 9.6 Email

The provider is **plain SMTP**, for now `smtp.hostinger.com` (owner, 2026-11-19), configured like any host (`LT2_SMTP_*`,
`LT2_NOTICES_SMTP_*`, `LT2_MP_SMTP_*`; README). There are **three mailboxes**, one per stream of 8.19.3 but the alerts': `codes` (the common
account: sign-in codes and account security), `notices` (members' and the team's emails) and `mp` (MP mail), each with its own
sender address and password (secrets `smtp_password`, `notices_smtp_password`, `mp_smtp_password`). A stream with no account of
its own uses the common one, as on the local stack, where Mailpit takes all of them. The **alerts** (9.4, `LT2_ALERTS_SMTP_*`, secret `alerts_smtp_password`)
do best on an account at another provider, so that they go when the rest does not. The worker sends four emails at once, each
over a connection of its own (6.8; `src/Lt2.Worker/appsettings.json` `Outbox:Senders`). Streams on one account share each
sender's connection, so an account never has more connections than there are senders; a provider that allows fewer needs a
smaller number.

The provider caps each mailbox, at about 1 000 (Business Starter) or 3 000 (Premium) emails in a rolling 24 hours, and asks
that bulk mail not go through it. So each stream has a **daily ceiling** that the owner sets a little under the cap
(`Email:CeilingCodesPerDay`, `Email:CeilingNoticesPerDay`, `Email:CeilingMpPerDay`, settings, 0 = none): at the ceiling its
messages wait in the outbox and the other streams go on. If the provider refuses for its own limit before the ceiling is
reached, the stream pauses for an hour and nobody's address is suppressed (8.19.6). Plain SMTP gives no reports of later
bounces or complaints (8.19.6, not built). The size of this service is a risk for a campaign (12, "Risks"): it suits the trial and
a first small launch, and sign-in codes move to a transactional provider before a public campaign.
