# 6. Security and privacy

## 6.1 What we protect

1. **Who took which side.** A position on a bill is a political opinion: special-category data under GDPR Art. 9. Leaking
   it is the worst realistic incident.
2. **The integrity of the numbers.** MPs and journalists must be able to trust that 4 280 means 4 280 distinct verified
   accounts.
3. **The sending channel.** A system that can email every MP is a target: if it is abused once, the summaries get
   filtered and the product stops working.
4. **Politician accounts.** A hijacked MP account publishes in the MP's name.

## 6.3 Authorization

Policy-based, with resource handlers where ownership matters.

| Role or claim | Can |
|---|---|
| Visitor | Read all public pages and public API. |
| Member (confirmed email; invited while registration needs an invitation, 6.2) | Take a side, write and endorse reasons, report content; comment under arguments, statements and responses and mark a comment "Sutinku" (8.23). |
| Verified MP / office member (`politician_link`) | Publish and edit that MP's response; manage that MP's email preferences; comment as the MP under that MP's own response, in a passkey session (8.23.2). |
| Moderator | Review bills' records and reasons, merge, hide (reported comments too, 8.23.8), correct planned dates, hold a send, approve an urgent send, restrict an account from writing and lift that, choose which of the site's alerts to get (9.4). |
| Administrator | Roles, resetting an account, locking and unlocking an account (8.3), ending an MP's link, runtime settings, invitation codes, usage statistics, the MP sending screens, and the jobs dashboard ("Foniniai darbai", `/administravimas/darbai`: the recurring jobs, their runs and failures, "Trigger now"); every moderator action, restricting an account from writing and lifting that included. Cannot read individual positions through any screen. |

The same jobs are reached from the worker's container, for whoever can already run commands there (and so reach the
database and its secrets): `dotnet Lt2.Worker.dll jobs list` lists them with their schedule ("by hand" for one that never
fires), next and last run, and on the last line how many emails gave up, and `jobs trigger {id}` is "Trigger now", enqueued for the worker and audited
(`jobs.command-trigger`, by the system, the job's id as the target, no details); `jobs outbox-retry` makes the emails
that gave up after their retries (6.8) due again at once, with no attempts counted, and is audited
(`jobs.command-outbox-retry`, by the system, target `outbox`, how many as the details); `jobs backup-done` is the backup script's word that a backup was made (9.4),
audited as `jobs.command-backup-done`. No web address serves it, so the
dashboard keeps its rule; it is how an operator or an agent without a staff passkey runs a job on a local stack
(`docker exec {project}-worker-1 dotnet Lt2.Worker.dll jobs trigger parliament-members`).
`dotnet Lt2.Worker.dll seimas-probe` asks the Seimas's open data and one e-seimas document (as the open data links it)
once each over IPv4 and over IPv6 and prints whether each let the server through or answered with Cloudflare's challenge; it reads
and writes nothing else, and its fixed hosts are its whole allowlist.

No screen and no API returns another person's position. Group numbers (the supporters of the MP's party on a side, in a
summary) are published only for groups of at least the runtime setting `Digest:PartyGroupMinimum` (default 10, 0 = no
floor; 8.4).

## 6.4 Web hardening

- TLS only, HSTS with preload, HTTP/3.
- Content Security Policy: `default-src 'self'`; `script-src 'self' 'wasm-unsafe-eval'` (required by WebAssembly), no
  inline scripts or styles; `form-action 'self' https://*.paysera.com` (a pay button's post is redirected to
  Paysera's payment page, 8.30.5); `frame-ancestors 'none'`; `Referrer-Policy: no-referrer`, `Permissions-Policy`,
  `X-Content-Type-Options`, `X-Frame-Options: DENY`, same-origin `Cross-Origin-Opener-Policy` and
  `Cross-Origin-Resource-Policy` (cross-origin for `/img` only, 8.22.5). One exception, under `/administravimas/darbai`
  only (the Hangfire dashboard, 6.3): `style-src-attr 'unsafe-inline'`, because its own markup colours a job's state
  with a `style` attribute, and `script-src 'self'` without `'wasm-unsafe-eval'`. Still no inline script and no
  `<style>` element; its scripts, styles and fonts are served from our host.
- The Hangfire dashboard answers only an administrator in a staff-passkey session (the endpoint requires the policy, and
  Hangfire's own authorization filter evaluates it again); everyone else is sent to sign in or away, never shown it. Its
  forms (trigger, retry, delete) pass the `Origin` check and ASP.NET Core antiforgery with the token Hangfire puts in the
  page, and each is audited as `jobs.dashboard-action` without details (its poll of the counters is a read and is not).
  Its pages are `no-store` and `noindex`. Jobs take only a cancellation token as an argument, so Hangfire stores no
  person's data with them; a failed run shows the exception's type, message and stack. A failed import is listed there as
  failed for 7 days and is not run again: the next scheduled run resumes it (7.2).
- Every state-changing API call needs the antiforgery token header and passes an `Origin` check; CORS is off. The
  exceptions are the one-click stops (8.19.4, 8.24.1) and Paysera's webhook (8.30.5): Paysera's server cannot send
  either, so the webhook counts nothing until its HMAC-SHA256 signature matches and the order, read back from Paysera,
  carries our reference and its paid sum.
- Rate limits: ASP.NET Core policies per IP for code requests, sign-in, one-time codes and the token
  links of MP mail and members' stop links (those also per token, 8.19.7; the one-click stops a mail program posts per
  token only, since a mail provider posts them for many people from few addresses), and per account for writing reasons, writing
  comments (their own policy, 8.23.4), reports, registering an organisation and taking part (sides, follows, marks, the
  display name, the similar reasons asked before writing one). Per IP means per address as a subscriber holds it: an IPv6
  client counts by its /64 prefix, an IPv4-mapped IPv6 address as the IPv4 address it carries (`ClientAddressKey`).
  Many people can share one IPv4 address (a mobile operator's customers, an office, a school), so the limits of signing up
  leave room for a hundred of them within an hour: 50 requests for a code (signing in, registering and asking again are one
  request, 6.2, and the page's form and the API share the count), 100 sign-ins and 150 bot-check challenges in 15 minutes.
  A passkey request's options have a count of their own, 150 in 15 minutes (`RateLimits:PasskeyOptions`), since the sign-in page
  asks for them each time it opens (6.2); beyond it signing in goes by the emailed code.
  Reading a page counts towards none of the others; a form refused by a limit is answered with a short page saying so. What stops guessing a code or flooding a mailbox is counted per email
  address (6.2), and every code request costs the sender a proof of work.
  **Not built.** A second layer per IP in Caddy.
- **Bot check on code requests** (6.2), to sign in or to register: a self-hosted proof of work in the ALTCHA protocol, written here and
  on the browser's own `crypto.subtle`, no package and no third-party script, nothing kept in the browser (no cookie, no
  storage key, so nothing for 8.22.1's list) and nothing for the person to do. `GET /api/v1/bot-check/challenge` (no
  session, `no-store`, `RateLimits:BotChallenge`: 150 per 15 minutes per address, 429 beyond; 204 while the check is off)
  answers `{algorithm: "SHA-256", challenge, maxnumber, salt, signature}`: the salt is random hex with its expiry
  (`?expires=`, Unix seconds) and ends with `&`, which a number cannot contain, so the digits of a found number cannot be
  moved onto the expiry to give the same challenge a later date (a salt without it is refused), `challenge` = SHA-256(salt + a secret number from 0 to `maxnumber`), `signature` = HMAC-SHA-256
  of the challenge under the server's key, the secret `bot_check_key` (`Security:BotCheckKey`, web only; without it a web
  instance signs with a random key of its own, which holds on that instance until it restarts, and logs a warning at start).
  The server keeps nothing for a challenge it hands out. The browser finds the number and sends the five fields and the number
  as base64 of JSON in the request body's `botCheck`, never in an address; `RequestCodeHandler`
  (a module service, so for every caller) checks it before anything else (`BotCheckRules.Check`, pure): well formed and at most
  1 024 characters, the signature the server's, not expired, the number solves it. **Used once:** the signature, with the
  challenge's expiry, is inserted into `identity.bot_check_use` (a primary key: the first insert wins, in any web instance) and
  housekeeping deletes it after the expiry. Every failure is the same 400 `bot-check.failed` (the reason only in a log line
  without the solution). `BotCheck:Enabled` (on), `BotCheck:MaxNumber` and `BotCheck:ChallengeMinutes` are settings (5.6).
  **Difficulty:** `MaxNumber` 20 000 is 10 000 tries on average and 20 000 at worst; the browser asks `crypto.subtle` for
  256 hashes at a time: measured with the same batching on a desktop (Node's WebCrypto) about 90 ms on average and 0.2 s at worst;
  a mid-range phone is estimated three to five times slower (0.3 to 0.5 s on average, not measured on one), all while the person types. It is a cost to a script, not a barrier: its work
  grows with the setting, and the per-address limits above stay as they are. A request from a signed-in account (changing the
  email address, 6.2) and passkey sign-in carry none. The Content Security Policy needs no change (own script, own origin).
- All input validated by the shared validators on the server; user text is stored as plain text and encoded on output,
  no HTML or Markdown from users. Paragraphs, `https://` links and lists are read from the plain text by fixed rules
  (8.2, "A text's layout"), each piece encoded; nothing a person types is parsed as markup.
- Outbound requests go only to a fixed allowlist of hosts (Seimas, email, AI, storage). The AI host (`api.anthropic.com`,
  8.11.4) is on the web host's list only while the provider is configured, and on the worker's (the summary job, 8.13)
  on the same condition. Paysera's API (`api.paysera.com`, 8.30.5) is on the web host's list only while Paysera is
  configured, and so is Authentigate's address (6.2). e-seimas (`e-seimas.lrs.lt`) is on both hosts' lists only while `ESeimas:BaseAddress` is set: the worker's
  readers (8.4, 8.32.3, 8.13, 7.2) and, on the web, a moderator's AI draft (8.13). The three push services' hosts (8.34.4) are on the worker's list only while the site has a push key. A server that a source admits by its IPv4 address alone (lrs.lt behind Cloudflare) connects over IPv4
  only (`Outbound:IPv4Only`).

## 6.5 Data protection

- **Explicit consent** before the first position, the first "Man svarbu" (a mark is about a political question; 8.2) or the
  first supported proposal (8.33.2), with the consent text versioned and stored. Withdrawing deletes all three. It is asked in one
  dialog over the page (8.16.8), the same wherever the press was: on the bill's page, in a list's row, under an argument or beside a
  proposal. The dialog says in three sentences that a person's sides on bills, "Man svarbu" marks and supported proposals show their political views and are kept only with this
  consent, that nobody is shown them, only totals, and that the account page withdraws it; "Visas sutikimo tekstas" opens the whole text in
  place. The whole text says that the person's side on bills, which arguments they mark "Man svarbu" and which proposals they support are their political
  opinion, kept only with this consent and shown to nobody, and that withdrawing deletes them; the box is "Sutinku, kad Lietuva 2.0 saugotų mano
  pozicijas dėl įstatymų projektų, „Man svarbu“ žymas ir palaikomus pasiūlymus taip, kaip aprašyta." (version 2026-12-30). It also says that the person is told by email, and on a phone where they turned that on, what became of a
  proposal they support, and can switch that off; withdrawing the consent takes out such emails and notifications not sent yet (8.33.8, 8.34.1). The account page's
  part is "Sutikimas saugoti pozicijas, žymas ir palaikomus pasiūlymus", shown for any positions consent not withdrawn, whatever text it was
  given to; its withdrawal is one step and ends every version, deleting what they covered. A consent to an older text is
  not the consent in force: the dialog is asked again before the next new side or mark; meanwhile nothing is
  deleted, the person's sides and marks stay stored and counted, and taking a side back or removing a mark works. The
  account page's part then has one line more, "Sutikote su ankstesne šio sutikimo teksto versija. Perskaitykite
  galiojančią ir patvirtinkite.", with "Skaityti galiojantį tekstą", which opens the dialog with the whole text at once ("Galiojantis
  sutikimo tekstas", the box, "Sutinku"); accepting records the version in force and the line goes.
- **Minimisation.** No personal code, address or document number is kept, and no phone number is collected. Someone who confirms
  their identity (6.2) leaves only a keyed hash made from the personal code, which the server holds in memory while computing it. No
  per-person history of changed positions.
- **Deletion and export.** A person can download everything they gave us and delete the account; positions are removed
  and counts fall. Frozen digest snapshots keep their totals: they are aggregates and a record of what was sent.
- **Encryption.** ASP.NET Core data-protection keys are stored in PostgreSQL, wrapped with a key supplied as a secret.
  **Not built.** Disk encryption on the VPS volume, TLS to the database inside the Docker network, encrypted backups.
- **Logs** carry request ids, never emails or sides; IPs are hashed with a rotating key and kept 30 days.
- **Usage statistics** (8.27): a visitor's address and browser, or a member's account, are hashed with a random salt of
  the day, month and year into an aggregate sketch; while the period lasts the salt and the sketch are stored and a
  candidate can be tested against them (8.27.2); when it ends both are deleted and only counts remain.
- **Secrets** live outside the repository and outside images: encrypted with SOPS and age in a private operations
  repository, mounted as files at deploy, rotated on a schedule and after any staff change.
- **Before launch:** a data protection impact assessment (required for large-scale processing of special-category data), a
  privacy notice, a processing record, processor agreements with the email, AI (Anthropic, for the description draft and
  the AI summaries only: the bill's number, title and official text, and the site's description of it when that is checked
  (8.13.3), no personal data; 8.11.4, 8.13) and storage
  providers, and a lawyer's check of whether a permit from the State Data Protection Inspectorate is needed.

## 6.6 Integrity of the numbers

- One account per normalised email address (6.2); one position per account per bill. This is weaker than a verified identity,
  which is why a count of confirmed persons or, until there are enough of them, the 30-day count is shown wherever a bill's numbers are read in full and why every number is described
  as a signal.
- A bill's counts on its page, in the summaries (page and email) and on the moderators' summary screen carry **one note under each
  side's number** (owner, 2026-12-24; `SideNotes`): the confirmed persons (below), or, while neither side of the bill has enough of them to say, the count for
  **accounts older than 30 days**. Never both, and the same kind on both sides: when only one side has enough confirmed persons, the
  other carries no note. So with confirming off, and on a bill or a summary from before enough people confirmed, the 30-day count stands. On the bill's page
  the 30-day count is behind the "i" beside "Dalyviai" (owner, 2026-12-28), as the number means little without its explanation. The
  statistics page can count only accounts older than 30 days (a filter). A list of bills (the front page, the agenda,
  `/projektai`, an MP's bills) shows one number a side and leads to the bill's page, where the count is (owner,
  2026-11-21).
- **Confirmed persons beside the totals** (6.2; owner, 2026-12-24), however they confirmed. Under a side's count stands "iš jų patvirtintų asmenų: N": on
  the bill's page, in the summaries (email, public copy, the moderators' screen) and on the statistics page; and beside a
  proposal's supporters (8.33). The total stays the main number, still of self-selected members and not a poll. Not on
  the lists of bills, beside "Man svarbu", in an organisation's goal or in the threshold (8.12.2). Two rules protect the
  people behind the number (`ConfirmedRules`, pure):
  1. **No small group.** The number is stored and shown only when it is at least `Identity:GroupMinimum` (10) and the rest of that
     side is none or as large, so neither the confirmed nor the others are ever a handful. Otherwise nothing is said, not
     even that there are a few.
  2. **Nobody is seen joining or leaving.** Were the numbers live, one person's confirming would add one on every bill where
     they took a side, and so show all their sides. So they are counted once a night (the job `confirmed-counts`, 03:35), and
     people who confirmed, or removed it, are taken in or out only together: when at least `Identity:GroupMinimum` joined, or
     as many left, since the last time. While only a few joined, they wait and the sides of those already counted are counted
     anew. While a few left, the whole count waits, and the numbers stand as they were.
  A closed record keeps the numbers of its last count. While confirming is switched off (`Identity:Enabled`) none of these numbers is
  shown, a closed record's included, and nothing is counted at night; the 30-day count is the note, also in a summary made then. A
  summary already made keeps what it said. One still being reviewed is not made yet: on the moderators' screen its open bills have
  the numbers they would go with now, and a bill closed since the preparation has the 30-day count. The night's count and a summary
  read the switch as it is at that moment, not from a cache, and a summary reads it once for its bills and their proposals. Switched on
  again, the last count is shown until the next.
- **Surge detection:** when a large share of recent positions on a bill come from accounts created in the last days
  (default: at least 30 % of the last 72 hours' positions and at least 50 accounts; the settings `Surge:MinimumShare`,
  `Surge:WindowHours`, `Surge:MinimumAccounts`), the bill's page and the summary say so in neutral words (and, where the 30-day count is
  the note, that those accounts are not in it), and a moderator
  is asked whether to hold the send.
- Counts in a summary are frozen in `digest_item` and published at a public address, so anyone can check what MPs were
  told (section 8.7).

## 6.7 Supply chain and delivery

Central package versions, NuGet audit in CI (warnings are errors). Containers run on chiselled .NET images with a
read-only file system and dropped capabilities.

- **Lock files.** Every project has a `packages.lock.json` (`RestorePackagesWithLockFile` in `Directory.Build.props`); CI
  and the Dockerfile restore in locked mode, so a package version that is not in the lock file fails the build. After a
  package change, `dotnet restore --force-evaluate` rewrites the files, which are committed. The files hold the package
  versions the SDK brings with it, so `global.json` pins the SDK exactly (no roll forward; CI installs that version), the
  Dockerfiles' SDK image is pinned to the same version, and the two change together with the lock files. The image build's first restore (project files only) is not locked; the restore in its publish step is.
- **Dependabot** (`.github/dependabot.yml`): weekly, for NuGet (minor and patch together, a major on its own;
  not the majors of the packages tied to .NET itself, which come with the framework upgrade), the base
  images in `deploy/` and `tools/Lt2.SeimasStandIn/` except the SDK image (changed by hand with `global.json`), the images
  `deploy/compose.yaml` runs (caddy, postgres, mailpit) and the workflow actions (CodeQL's
  steps together, since they must run one version), with few pull requests open at once.
- **CodeQL** (`.github/workflows/codeql.yml`): GitHub's analysis of the C# code on every push to `master`, every pull
  request and weekly, with a manual `dotnet build`. Every action in the workflows is pinned to a full commit SHA with its
  version in a comment; Dependabot proposes the updates.
- **`/.well-known/security.txt`** (RFC 9116), served only when the deployment sets `Site:SecurityContact`
  (`LT2_SECURITY_CONTACT`, a `mailto:` or https address; another value stops the start): Contact, Expires (made on each
  request, 180 days ahead, UTC), Preferred-Languages `lt, en`, Canonical (the site address and the path); `text/plain`,
  cached for an hour. Without the setting the path answers 404.

**Not built.** Secret scanning (a repository setting the owner switches on; the repository holds no secrets), a container
image scan, an SBOM per release, images signed and pulled by digest.

**Our own security check, before the first real summary is sent (not done yet).** We test a running copy ourselves, with
invented data: accounts of each role try to reach what is not theirs, above all another person's position. Free scans of
the code, the packages, the images and the running site go with it; the scanning service is not chosen. And we read what an MP
receives: the copy sends one summary, to a local mail catcher only, in which the MP's party supporters on a side are in one place
fewer than `Digest:PartyGroupMinimum`, in another enough while the rest of that side is too few (6.9), and in a third enough on
both counts. The email gives the party's number only in the third; the public copy gives none anywhere; the confirmed persons
follow their own rule in both (6.6); neither lets a reader tie a member to a side; and the logs of the sending hold no email,
address or side (6.5). What is found, this reading included, is
fixed, or written down with the reason, before the summary goes out. No outsider checks the site, so the check does not
stand for an independent test, and nothing we publish calls it one.

## 6.8 Rules held throughout

- **Nothing held back becomes public through history.** A text that pre-screening held and no moderator published was
  never public, and no history shows it: an organisation statement's "earlier versions" (8.14.14) are only the
  versions that were public.
- **A flagged change is looked at.** When an organisation changes its description and pre-screening flags the new
  text, the organisation returns to the moderators' queue, as it does for a new name or website (8.14.14).
- **A report is closed only by an action that answers it.** Keeping, hiding, restoring, publishing, describing and
  confirming answer a report on their target; setting a threshold or a planned date, holding and releasing do not.
- **A finished bill is finished for everyone at the same moment.** Once a final vote or confirmed rejection is recorded, taking part
  (a side, an argument, "Man svarbu", a withdrawal) is refused, as an organisation's statement is, whether or not the
  hourly job has closed the record yet.
- **Writes to one bill's record are serialised.** A moderator's description and the summary job's text cannot
  overwrite each other, and a description a person wrote is never written over by the job (8.13), nor by the check job
  (8.13.3).
- **A reset ends sessions.** When an administrator resets a staff account or a role is activated, the sessions that
  were signed in with the removed passkeys end in the same step (6.2); so they do when a representative's lost passkey is replaced.
- **One current code.** A member has at most one personal invitation code that works, enforced by the database, as
  an organisation has (6.2, 8.14.6).
- **Limits hold under parallel requests.** Sign-in codes per address, "one urgent summary a week" and the summary
  ceilings are counted under a lock (6.2, 8.4).
- **Rules are checked where the data is written.** A rule checked only by the HTTP validators does not hold for
  callers inside the server: the explicit consent for party support, the display name's length and a moderation
  statement's presence and length are checked by the module that stores them.
- **The outbox forgets.** Deleting an account, and purging an unfinished registration, delete the outbox rows
  addressed to that person that were not sent. An email whose address its mail server refuses for good (8.19.6) goes at
  once: it is not a failure to try again. One that gives up after its retries is an error in the worker's log; such rows are
  deleted after 30 days; until then `jobs outbox-retry` (6.3) can make them due again. An error stored or logged
  for a failed email holds the error's type and the server's status code, never its text, which can quote the address.
- **What is taken back is not sent.** The follow job reads who gets what well before it writes the emails, so whoever takes
  a person's notices out of the outbox or moves them (a deleted account, a withdrawn consent, a profile switched off, a
  changed address) waits for a run that is writing (one lock) and then takes what it wrote. Changing an account's address, putting it back and
  deleting the account go one after another too (6.2), so a deletion takes the emails from where they have moved. The dispatcher reads every row
  once more just before it starts it, and sends what the outbox holds then; a staff email whose address changes while the role is being asked follows it. Only an email
  already being sent still goes.
- **A code past its time is not sent.** An emailed code (signing in, changing the address, confirming an organisation, a
  pledge) carries the time it stops working. One still waiting then (the mail service was down) is given up: it is never
  sent, `jobs outbox-retry` leaves it, and its row is deleted a day later. It is looked at when a batch is claimed and once
  more just before the code's email is started. The alert on codes counts it until a code goes again (9.4).
- **Codes go first.** The dispatcher sends the `codes` stream (sign-in and confirmation codes and the other account-security
  emails, 8.19.3) before any other waiting email: a batch claims codes first, and a code that comes due while a batch of
  other emails is going out ends that batch after the emails being sent, the rest given back untried for the next claim, which
  takes the code first. A stream at its ceiling or paused is left out of the batch. So a large batch of follow emails cannot
  delay a code by more than the time one email takes to send (the streams also have their own sender address and
  SMTP account; this is the order within the queue).
- **A replaced code is not sent after its replacement.** Where a new code replaces an earlier one (signing in, changing the
  address, confirming an organisation, a pledge), the earlier one's email is taken out of the outbox in the same transaction
  (one that was already due and had not gone leaves a row without the address and the code for a day: the alert on codes
  counts it, 9.4),
  under one lock for everything the new code replaces (an account's address changes, whatever addresses they name),
  and the dispatcher looks once more just before it starts a code's email. One already being sent goes ahead of the new one,
  which waits for the next claim. This order is the one worker's: the site runs one. A known browser's code and another
  browser's (6.2) do not replace each other, so both are sent.
- **An email goes at least once, and no transaction waits for the mail server.** The dispatcher claims a batch in one
  short transaction (each row taken with `FOR UPDATE SKIP LOCKED` and given a lease of 15 minutes, during which it is due
  to no other worker), sends the rows four at a time, each with no transaction open, and finishes each in its own short transaction (deleted
  and counted, or rescheduled). A row whose finish failed, or whose worker stopped, comes due again when its lease runs
  out, so a duplicate is possible only for that one row; a row not started within 10 minutes of the claim goes back
  untried. Deleting an account never waits for a send, only for a run of the follow job that is writing or a change of the account's address.
- **Redirects stay inside the allowlist.** An outbound request does not follow a redirect to a host that is not on
  the allowlist (6.4).
- **Codes and tokens are not sent in addresses.** A link the site makes carries its secret after the `#`: the
  invitation code of a registration link (`/prisijungti#kodas=…`) and of a share line's link (`/seimas/XVP-0412#kodas=…`,
  8.11.5), the page to come back to of a sign-in link (`#tikslas=…`), and the token of a representative's invitation,
  an MP's take-over link and an office member's invitation. The browser never sends that part, so no proxy and no
  application log can hold it, on a shared server included (9.2). The page reads it in the browser and passes it to the
  API in a request body, never in a path or a query. A code in the query (`?kodas=…`) is not read; the proxy's filter
  that drops `kodas` from the logged address stays as a safety net (6.2). The provider of 6.2 returns a person with a one-time
  `code` and `state` in the query, as OpenID Connect has it: they are worthless without the server's own verifier and secret,
  the page sends them in a request body at once and drops them from its address and repeats them nowhere in its HTML, and logs and the proxy keep the address
  with both replaced. Two exceptions carry their token in the path,
  because the one-click stop of RFC 8058 that mail programs send has nowhere else to put it: an MP's mail links (8.19.4)
  and a member's stop link in every email of the rhythm (8.24.1). Logs and the proxy keep their paths with the token
  replaced.
- **A way in without the link: a typeable one-time code.** Three one-time links carry their secret as a code a person
  can type, because clicking links in email is not safe: an MP's take-over link (8.5.2), an office member's invitation
  (8.5.3) and an organisation representative's invitation (8.14.14). The code is the link's one secret, not a second
  one: twelve characters from the invitation codes' alphabet (no 0, 1, I, L, O, U), shown in three groups of four
  (`ABCD-EFGH-JKMN`, 30¹² ≈ 2⁵⁹), typed in any case with or without spaces and dashes, stored only as a hash of its one
  form, used once, and valid as long as the link (24 hours, seven days, seven days). It stands after the link's `#` and,
  where the link is emailed, in the email under the link with the page to open ("Nenorite spausti nuorodos laiške?
  Naršyklėje patys atverkite {page} ir įveskite šį kodą:"); where a representative copies the link, the code is shown
  beside it. The page opened without a `#` asks for the code ("Kodas" or "Kvietimo kodas"), checks only its shape in the
  browser, puts it after the `#` of its own address and goes on as from the link. An unknown, malformed, used or expired
  code gets the one answer the link gets. **Attempts are limited per client address** (`RateLimits:OneTimeCode`, 30 in 15
  minutes, on every request that presents such a code, a registration with an office invitation included), **not per
  code:** a wrong code finds no invitation, so there is nothing to count against, and the code's 59 bits with that limit
  put guessing out of reach (at the limit, one address would need on the order of 10¹¹ years for an even chance against
  one code). One helper makes, shapes and hashes every such code (`OneTimeCode`, in the vocabulary
  assembly the modules and the browser share).
- **Forwarded addresses are believed only from the proxy itself.** On a shared Docker network the proxy's
  neighbours are not the proxy: the application believes the forwarding headers only from the proxy's own address,
  named in its configuration (`ReverseProxy:Address`), not from a whole network.
- **A signed-in page is not stored.** HTML pages answered to a signed-in session carry `Cache-Control: no-store`,
  as `/api` does: such a page can hold the person's own side or invitation code (6.4), and its request-forgery token. A
  visitor's public page is the same for everyone: it carries no request-forgery token (Blazor would put one in every
  page's state; a visitor's page leaves it out, it starts no WebAssembly and posts no form), so the web host keeps a copy
  of it for a few seconds for other visitors (9.5). Only a request without the session cookie and without a signed-in
  user is answered from that copy or fills it, never a private, staff, MP, token or API address, and never an answer that
  sets a cookie or forbids storing.
- **A document that parses to nothing changes nothing.** An agenda document with no bill, or naming another day, leaves
  the day as it was, and the run is recorded as failed (8.4).

## 6.9 Rules for closed bills, staff accounts and settings

- **Reports after the final vote (8.3, 8.12).** A report about an argument or a description on a closed bill reaches
  the moderators' queue like any other. On a closed record a moderator can hide and restore an argument, correct or
  remove the description, and answer the report with "Palikti", each with a statement, audited, the author told, as
  on an open one. The whole record of a closed bill can be hidden too, and a close a moderator made (a bill rejected or
  withdrawn, 8.1 step 6) can be undone. The frozen counts and the summaries already made do not change. Everything else
  on a closed record stays refused.
- **Party numbers (8.2).** Each party's number is shown when that party has at least `Digest:PartyGroupMinimum` people
  (default 10, 0 = no floor; 8.4). A side's party number is also withheld when the rest of that side is a non-empty
  group under the same minimum, so the rest cannot be read by subtraction from the side's total shown beside it
  (`GroupRules.PublishableBeside`); with the setting at 0 or 1 that check withholds nothing. That a smaller group can
  sometimes be worked out by subtraction in other ways is accepted.
- **A statement still waiting when the bill closes (8.14.14).** It can no longer be published: it was not public when
  the bill closed, and what is public then is frozen. The queue still shows it, with "Palikti" and hiding only.
- **A moderator's or administrator's actions outlive the account (6.5).** When a staff member's account is deleted,
  the records of what they did as staff (moderation actions, statements, restrictions, confirmations) keep the
  account's id, for accountability; the id then leads to no person, name or address. The methodology page and a staff
  account's delete confirmation say so. Where a screen names who hid something, a deleted account reads "paslėpė
  moderatorius". A moderator's AI draft requests (a rate-limit table, each also audited) go with the account (8.11.4).
- **The read-only database role sees only what is listed (5.5).** `lt2_readonly` is granted the tables on a list
  (`DatabaseRoles.ReadableTables`), never "every table but". A new table is invisible to it until someone adds it, and a
  test fails when a table is on neither the granted list nor the withheld list (`DatabaseRoles.WithheldTables`), so each
  new table gets a decision.
- **Deleting a staff account needs the staff passkey (6.2).** An account that holds an activated staff role can be
  deleted only from a session signed in with its staff passkey; a session from an email code is told so. A role granted
  but never activated, or an account an administrator has reset, has no staff passkey to sign in with and is deleted
  like an ordinary account. Ordinary accounts and the data export are unaffected.
- **Locking an account asks for the passkey again and is the administrators' (8.3).** Like changing roles it needs a
  staff-passkey session with a fresh confirmation, and never a moderator's; a staff account is locked only after its
  roles are inactive (reset), and no administrator locks their own account.
- **Changing a setting asks for the passkey again (6.2).** Saving a runtime setting needs the same fresh passkey
  confirmation as changing roles. Switching an invitation code off or on does not.
- **Feedback handling is audited (8.10).** A change of a feedback item's status or note leaves an audit entry with
  the item, the old and new status and who did it, without the note's or the feedback's text.
- **Signing in from a bill brings the person back to it (8.11.5).** The sign-in links on a bill's page (taking a
  side, following, reporting) carry the page as `tikslas`, after the `#` like every such link (6.8), so signing in or
  registering ends on that bill, not on the account page. "Sekti" on an MP's, an organisation's and a member's page does the
  same (8.11.5 lists the pages).
