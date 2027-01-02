# Seimas open data

Read before touching the Parliament module's client or import. The design is [07-mp-profiles.md](../design/07-mp-profiles.md); the register of assumptions is `tests/Lt2.Parliament.ImportTests/Seimas/ASSUMPTIONS.md`.

- Base `https://apps.lrs.lt/sip/` (CC BY 4.0; show the attribution). Chain: `p2b.ad_seimo_kadencijos` →
  `p2b.ad_seimo_sesijos?kadencijos_id=` → `p2b.ad_seimo_posedziai?sesijos_id=` → `p2b.ad_sp_darbotvarke?posedzio_id=` →
  `p2b.ad_seimo_posedzio_eiga_full?posedzio_id=` → `p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=`. MPs:
  `p2b.ad_seimo_nariai?kadencijos_id=` (`kadencijos_id=10` is 2024–2028; `asmens_id` is stable across terms).
- Votes approved by consensus have no per-MP votes: show them without numbers. Every result carries the same `komentaras`, a
  standing disclaimer that per-MP votes do not match the protocol totals, even where they add up exactly (register R19,
  R21). We count lrs.lt's per-MP rows against the totals instead (`VoteRules.RowsAddUp`): only when they differ does
  `VoteRules.OfficialNote` keep that sentence; any other note is shown next to the result (design 7.2). Every synthetic
  vote carries it (Seimas-wide totals, 14 MPs).
- A sitting row without `pradžia` is a sitting that has not started (register P7): stored with `sitting.starts_at` empty
  and dated by its agenda's `SeimoPosėdis` `laikas_nuo`/`laikas_iki` (`SeimasParsers.AgendaTimes`, `planned_starts_at`,
  register A8-A10). Anything that means "held" (votes, statistics, `BillsDiscussedAsync`, `SittingDaysAsync`, the
  proceedings) reads `starts_at` only; a sitting's day is `ImportSchedule.SittingDay` (`starts_at ?? planned_starts_at`).
  Only the next `Seimas:UpcomingSittings` (4) unstarted sittings' agendas are read, on every run
  (`ImportSchedule.UpcomingSittings`: numbered after the last started one, not planned for a past day, by number); never
  their proceedings.
- The sitting agenda's `KlausimoStadija` provides the agenda ID, stage and e-seimas link. The full proceedings
  link via `kl_stad_id` and include votes on items absent from the agenda and votes on groups of items. A vote on a
  group ("Klausimų grupė") stands only under the group's discussion (`kl_gr_id`, no `kl_stad_id`, no bill; `nr` lists the
  items' agenda numbers, "1 -  5. 1, 1 -  5. 2"; register E14-E16): `SeimasParsers.Proceedings` keeps the vote's group
  (`ParsedVoteReference.GroupId`, `ParsedItemGroup`), and `ParliamentImporter.GroupBillsAsync` finds the group's bills among
  the agenda items of the sitting, then those the day's other sittings still list (`Listed`; a moved package; the walk reads a day's agendas before its
  proceedings), by `SeimasParsers.AgendaNumber` (the agenda writes "1 -  5. 1.") and from the proceedings'
  items with the same `kl_gr_id`. The vote is on each bill (`parliament.vote_bill`); `vote.bill_id` is its main bill, its
  agenda item's when it is also listed under one of the group's items (that direct link wins as its item), otherwise the
  group's first. Every reader of a bill's votes goes through `vote_bill`, never `vote.bill_id`.
- A bill is identified by its registration number (`parliament.bill.number`, unique; the Appeals module's records use it
  too); agenda items and votes by the Seimas's own IDs. No service gives the number as a field (checked 2026-11-24: the
  agenda has the title and an e-seimas link, the full proceedings the title and a `dok_key`; `p2b.tais_docs` has
  `projectRegistrationNo` but is a snapshot of one day's events across all of TAIS, without parameters). So an item's bill
  is read from its title (`SeimasParsers.BillInTitle`, `BillNumbers`; the upcoming-agenda pages by the same rule): the first
  number in the title's last "(Nr. …)" part that holds one, with its letters and without its revision
  (`(Nr. XIVP-4009GR(2))` is XIVP-4009GR; every revision is one bill). The proceedings only add a bill to an item the
  agenda listed without one; its title, stage and sitting stay the agenda's.
- `p2b.tais_docs` (design 7.2) is read last in the walk, at most hourly (`ImportSchedule.IsProjectsDue`), and no manual
  job forces it: it only creates bills and fills a missing title or e-seimas link, never links an agenda item
  (`SeimasParsers.Projects`, `ParliamentImporter.ApplyProjects`). A document is a bill when its whole
  `projectRegistrationNo` is a number (`BillNumbers.Whole`); of several revisions of one bill the highest wins. A
  bill it missed has no link until an agenda gives one, so the texts' reader finds it by e-seimas's document search
  (`BillSearch`; "Registracijos Nr." matches the number whole, revisions included, checked 2026-12-23). Seen
  2026-11-25: root `TAISProjEvents` (`eventsDate`, `creationDate`), `Events/Event`, and `Documents/Document` with
  `projectRegistrationNo`, `title`, `url`, `currentStatus`, `itemType`; about one in six documents is a Seimas bill
  (`XVP-…`, revisions as `XVP-1334(2)`). The parser reads only `Document` and its number, title and url.
- Proposals to bills (design 7.2) come from data.gov.lt, not the Seimas: `ProposalsClient` asks the Spinta API
  (`Proposals:BaseAddress`, empty: not read; its host joins the outbound allowlist by itself) for every row registered
  since the term began, in one JSON page (`limit(20000)`; a `_page.next` is a format error, so a cut list never deletes).
  `ParliamentImporter.ImportProposalsAsync` runs it after the walk, also when the walk failed on the Seimas (outage or
  unreadable answer; the run still fails), at most every six hours (`ImportSchedule.IsProposalsDue`), stored
  raw under `data.gov.lt/pasiulyti_ta?nuo=…`; an outage only logs a warning. `ProposalParser` keeps rows whose title starts
  "PASIŪLYM" and whose `reg_nr` is a bill (`ProposalRules.Bill`, revision dropped); `ApplyProposals` keeps those of known
  bills, upserts by the row's `_id`, bill and document (`ProposalRules.Match`), matches authors to the term's MPs by name (`ProposalRules.NameKey`),
  and marks the rest `gone_at`; an empty answer changes nothing. Register: `Seimas/ASSUMPTIONS.md`, "Proposals" (not the checked table).
- The acts the Seimas adopted (design 7.2) come from the Register of Legal Acts through the Lithuanian Data Portal's API,
  which the cloud sessions can reach too: `LegalActsClient` POSTs a table query (`LegalActs:BaseAddress`, production
  `https://api.dataportal.gov.lt/`, empty: not read; path `v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query`,
  body `filter` `priemusi_inst=Lietuvos Respublikos Seimas&priimtas._ge=<term start>`, `sort`, `select`, `limit` 20000)
  and gets `{"data": [...], "total": n}`; fewer rows than `total` is a format error. `ImportLegalActsAsync` runs after the
  proposals, at most every six hours (`ImportSchedule.IsLegalActsDue`), stored raw under `data.gov.lt/teises_aktai?nuo=…`;
  an outage only logs a warning. `ApplyLegalActs` upserts by `dokumento_id` and deletes the rest. Bills are matched when
  read (`LegalActMatch`), never stored. Register: `Seimas/ASSUMPTIONS.md`, "Legal acts". One act's whole text is the row's
  `tekstas_lt` (`NewestBillTextReader.ReadActAsync`, filter `dokumento_id=<id>`, about 10 s; never stored). It loses
  superscripts ("7¹ straipsnis" reads "71 straipsnis"). Of 107 Seimas acts other than resolutions since 2026-09-10, none
  was empty and two were longer than 100 000 characters (read 2026-12-22).
- The upcoming agenda is in the open data only shortly before a sitting (register A11: the proposed agenda on the
  morning of the day, nothing two days ahead). Once a sitting of a day has started, the latest agendas of all the day's
  sittings (`agenda_item.listed`), an unstarted evening's included, replace that day's entered draft in `planned_item`
  (`approved` rows, `ParliamentImporter.ApplyApprovedAgendasAsync` on every run, design 8.4 "The approved agenda");
  before that, the draft stands. Staff enter the agenda from the e-seimas agenda documents (design 8.4); `www.lrs.lt` and
  `e-seimas.lrs.lt` answer a server's request with a Cloudflare challenge (403), `apps.lrs.lt/sip/p2b.*` does not. `AgendaDocumentReader`
  (off while `ESeimas:BaseAddress` is empty) reads them once the server is let through, and keeps the texts in `agenda_snapshot`, not `raw_document`:
  a fetch identical to the address's latest row (hash, stand-in mark, failure) only moves its `last_fetched_at`, and each
  run first deletes rows not fetched for `AgendaSnapshot.Retention` (90 days), even while it is off. Nothing re-parses
  them; only the latest good one's time and address ("last read", design 8.4) and the stand-in checks read them.
- The full proceedings also list each discussion's speeches (`kalbos/kalbetojas`: `klb_id`, the MP's `asm_id` or
  `pran_id` for anyone else, `asmuo`, `pareigos`, `nuo`, `iki`; register E17-E25), stored in `parliament.speech` for the
  items the import keeps (design 8.29.1); a re-parse replaces an item's speeches. Questions and answers are speeches too,
  not marked as such. The words are only in the sitting's stenogram, an e-seimas document linked from the sitting's lrs.lt
  page (`portal.show?p_r=35727&p_k=1&p_a=sale_fakt_pos&p_fakt_pos_id={sitting}`), which a server cannot read: the
  browser agent `.claude/skills/seimas-debate-summaries` writes the summaries.
- The proceedings preserve the official decision as part of `aprasas`. `Sprendimas nepriimtas` reports no decision
  on the motion and does not count as a stage result, except on an adoption with 71 or more voting and a majority for,
  which the data words the same way (`AnalyticsRules.IsAdoptionWordedAsNoDecision`, design 7.2); the numbers come with the
  vote's result, so `ApplyVoteResult` classifies such a vote again. A vote's outcome and the bill's status are
  distinct (design 8.1).
- `BillCatalogue.DecisionsAsync` recognises seven whole wordings of an approved motion to reject the bill
  (`ApprovedRejections`; for example vote -60862), and the end e-seimas's status names (`bill_outcome`, design 7.2, "How a
  bill ended"). A later vote on that bill supersedes either for automatic closure.
- A bill's registration day is the earliest any of its revisions' rows names: a later revision's chronology may hold only its own.
- A bill's end is a field on e-seimas: `statusChronology` in `p2b.tais_docs` (register D13-D19; `SeimasParsers.Projects`) and
  "Būsena" with the chronology on the bill's page (`BillStatusPage`). Take the last event only: a new revision after it means
  the bill goes on. The status lags the vote by hours to days, and an old revision's page says
  only "Senas variantas" and does not link to the newest (`BillStatusReader` finds it by the number).
- The open data leaves out secret ballots (only the vote on the ballot paper, "biuletenis", shows) and now and then an open vote: XVP-496
  has its adoption item on 2025-06-30 with no votes. Such a bill's end is only in its e-seimas status.
- Committee sittings (design 8.32.1) come from `p2b.ad_seimo_kk_posedziai` (the term's committee and commission
  sittings, the whole term and about two weeks ahead, each with its `posėdžio_id` under its committee's `padalinio_id`, which is the body's
  `seimas_id`), read at most hourly: a sitting whose title holds "posėdis" is the sitting of the committee it is listed
  under and of every committee its title names in the genitive (`CommitteeSittingRules`; closed, remote, extraordinary
  and called off from the title), upserted into `parliament.committee_sitting` by sitting and committee; an upcoming one
  no longer listed gets `gone_at` (an empty list only from an answer whose root is `SeimoInformacija`, register C11).
  Each sitting ahead's agenda, `p2b.ad_seimo_kk_pos_darb?posedzio_id=`, gives the bills the committee leads
  (`ar_pagrindinis`), stored on the sitting as entry lines (`CommitteeAgendaRules.Line`); after the walk
  `ParliamentImporter.ApplyCommitteeDaysAsync` saves each decided committee day through `CommitteeWork.SaveReadAsync`
  (no staff member; only when it changes the day). The agenda's staff names (`KlausimoIšvadųRengėjai`,
  `KlausimoKuratoriai`) are never read. `posėdžio_id` is also the lrs.lt agenda page's `p_event_id`. Staff can still
  enter a day on `/moderavimas/komitetai` (the browser agent `.claude/skills/seimas-committee-agenda`, which also enters
  conclusions the server could not read). No service gives a committee's per-member vote.
  The list of sittings holds the whole term, and `ad_seimo_kk_pos_darb` still answers for a past one (checked 2027-01-01 over 1,804 sittings): that is where `bill_committee` comes
  from. No dataset names a bill's ministry; "Parengė:" on its e-seimas page does, for a Government bill only (`bill_initiator`, design 7.2).
- An explanatory note names its authors' keywords in 9 of 10 bills ("Reikšminiai žodžiai …", `AuthorKeywords`); "Eurovoc terminai" on the e-seimas page is empty ("Nėra").
- A bill's later version ("XVP-…(2)") often has no explanatory note of its own (12 of 12 looked at, 2027-01-02): its related documents name the version before under
  "Ankstesnis projekto variantas", whose page lists the note. "Kitas projekto variantas" there is another bill.
- The service is slow at times and drops connections: retry, and never let an outage take the site down.
- Confirm any field you have not seen in a live response before relying on it.
- A vote's `kind` and `stage` are the classification in force: `VoteClassification.Effective` of the rules'
  (`VoteRules.Classify`) and a moderator's correction (`kind_override`, `stage_override`, design 7.2). The import writes
  them through it on every parse and never touches the correction columns; anything new that classifies votes goes
  through it too, and readers read `kind`/`stage` only.
- The import (`ParliamentImporter.WalkAsync`) walks the chain once per run; each request has its own freshness rule
  (terms, MPs and sessions daily; open sessions' sittings every run; agendas and proceedings of sittings within
  `Seimas:RefetchDays`; a vote result by `ImportSchedule.IsResultDue`: a stored one within `Seimas:ResultRefetchDays`, a
  missing one within `Seimas:RefetchDays`, then on `IsMissingResultDue`; the TAIS projects hourly). Agendas and
  proceedings go oldest sitting first (`UpsertAgendaItems` gives a bill the last applied agenda's title and link), then
  every result newest vote first. An unchanged answer only moves `raw_document.last_fetched_at` (`ExecuteUpdateAsync`,
  the stored body is not loaded). Unchanged means the same `SeimasAnswers.Fingerprint`: the SHA-256 without the value of
  the root's `suformavimo_laikas`, the second the open data made the answer, which differs on every fetch. `RunAsync(ImportParts force, …)`:
  the scheduled job passes `None`; the manual jobs (`ParliamentImportPartsJob` in `Lt2.Jobs`, ids `parliament-members`,
  `-sittings`, `-votes`, `-everything`, registered with `Cron.Never()`) force a part, which skips its rule
  (`ImportSchedule.IsForced`) and nothing else. The forced parts are written after the address in `import_run.source`
  (`ImportSchedule.RunSource`). The worker's Hangfire uses a sliding invisibility timeout, so a run over 30 minutes (the
  first import, a forced full re-read) is not fetched a second time by the other worker.
- A `SeimasFormatException` from a per-sitting or per-vote request (agenda, proceedings, result) is caught by
  `ParliamentImporter.ImportEachAsync`: the request stays unparsed, the run goes on and is marked failed at its end with
  the requests in `import_run.error` (never shown publicly: the log's runs carry no error text). The terms, MPs, sessions
  and sittings still stop the run, and `SeimasUnavailableException` always does. `ApplyMembers` throws on an answer with no
  `SeimoNarys`, or with no membership or no contact at all while the term has some. A result row matching no MP sets
  `_keepUnparsed` (`WaitForMembersAsync`): the result's `fetch_state.parsed_at` stays empty, and the next run reads the MP
  list regardless of the daily rule (`ResultsWaitingForMembersAsync`: an unparsed result whose stored answer was first
  fetched no earlier than the list); once the list was fetched after the answer's `first_fetched_at`, the row is skipped and
  the result parsed.
- **A proposal's document** (design 8.33.3) is an e-seimas TAK document, read as `rs/legalact/TAK/{id}/` by the worker only
  (`ProposalDescriptionReader`; failures under `ReadingSources.ProposalText`). An MP's is one table (article, "Argumentai",
  "Pasiūlymas") whose deleted wording is `<s>` and added wording mostly `<b>`, sometimes `<strong>`, beside it; an
  organisation's is a free-form letter. The dataset itself has no text.
