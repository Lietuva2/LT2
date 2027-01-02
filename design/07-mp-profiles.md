# 7. MP profiles

## 7.1 Sources

Everything below comes from the Seimas open data service (`https://apps.lrs.lt/sip/`, CC BY 4.0, attribution on every
page). The import reads one chain of services (`SeimasServices`), one query parameter each:

| Data | Service |
|---|---|
| Terms | `p2b.ad_seimo_kadencijos` |
| MPs of the term: person id (`asmens_id`), names, gender, mandate dates, nominating party, how elected, constituency, number of terms, memberships with roles and dates (`Pareigos`), contacts (`Kontaktai`, including the `@lrs.lt` address) | `p2b.ad_seimo_nariai?kadencijos_id=` |
| Sessions, sittings | `p2b.ad_seimo_sesijos?kadencijos_id=`, `p2b.ad_seimo_posedziai?sesijos_id=` |
| Agenda items with the bill number in the title, and the stage's ID, name and e-seimas link in `KlausimoStadija`; the sitting's planned time (`laikas_nuo`, `laikas_iki`) | `p2b.ad_sp_darbotvarke?posedzio_id=` |
| Votes of the sitting's items, with the motion and official outcome in `aprasas`, joined to the agenda by `kl_stad_id` when available, and by the agenda numbers in `nr` for a group of items voted on together | `p2b.ad_seimo_posedzio_eiga_full?posedzio_id=` |
| Totals, the official note, and each MP's vote with faction | `p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=` |
| Committee and commission sittings with their times and rooms (8.32) | `p2b.ad_seimo_kk_posedziai` (no parameter) |
| A committee or commission sitting's agenda (8.32.2) | `p2b.ad_seimo_kk_pos_darb?posedzio_id=` |
| Bills registered or changed in TAIS today: registration number, title, the e-seimas project link | `p2b.tais_docs` (no parameter) |

One more source is not this service: the proposals made to draft acts (data.gov.lt dataset 2611, "Inicijuoti teisės aktų
projektai", published daily by the State Data Agency from TAIS, CC BY 4.0), read through the data portal's API
(`https://get.data.gov.lt/datasets/gov/lrsk/pasiulyti_ta/Pasiulymas`, JSON, no key). Each row is one proposal: the
number and revision of the project it is made to (`reg_nr`, `XVP-0412(2)`), its date, title and e-seimas link, the MPs who
made it (`seimo_narys`, names only) or, for a proposal from outside the Seimas, the institution or organisation that sent
it (`parengusi_inst`; the source replaces a private person's name with "CENZŪRUOTA"). It holds no proposal's text and
nothing on what the committee decided about it.

A third: the acts the Seimas adopted, from the Register of Legal Acts (TAR; data.gov.lt dataset 2613, kept current by the
Seimas Chancellery), read through the Lithuanian Data Portal's public API (`https://api.dataportal.gov.lt/`, the
Chancellery's table `teisesaktai_dokumentas`, JSON, no key). Each row is one act: its TAR document id, number
(`XV-1325`), kind, title, the days it was adopted, published in TAR and comes into force, TAR's note on parts that come
into force on other days, the day it ceases to be in force, its TAR code and its e-tar.lt address. It names no bill.

The term imported is `Seimas:TermId` (10, 2024–2028). Factions, committees, commissions and groups come from the MPs'
memberships. Parliamentary groups have their own ID field. Other bodies' kinds are read from their names
("…frakcija", "…komitetas", "…komisija", "…grupė"), so the mixed
group of MPs is a group, not a faction. Every element and attribute the parsers read is a line of the register
`tests/Lt2.Parliament.ImportTests/Seimas/ASSUMPTIONS.md`, marked seen in a live response or assumed; the live contract
suite (`LT2_SEIMAS_LIVE=1`) checks every line against the real service.

The MP's photo, birth date and biography are not imported: a profile shows the MP's initials. The bill's e-seimas link
comes from the agenda item, or from TAIS for a bill no agenda item has linked yet; the upcoming agenda is entered by
staff from the e-seimas agenda documents (8.4), and otherwise nothing is read from e-seimas pages, the Central Electoral Commission (VRK) or the Chief
Official Ethics Commission (VTEK).

Deliberately not shown: parliamentary expenses and anything else that grades the MP's work, and no ranking or comparison
of MPs by any number, with one exception: a member's own "Kas Seime balsuoja taip, kaip prašote jūs", seen by that
member only (8.26.4). The profile shows what the MP did. The one number on it that is not about the MP's work is how
many members follow the MP (8.11.2): it says how many chose to hear about the MP, not what the MP did or how well; it
stands only on the profile, orders no list and is never added up per faction or party.

## 7.2 Import

- **One walk** (`ParliamentImporter`): terms → MPs → sessions → sittings → agenda → proceedings → vote results, at most
  one request a second, each with retries and exponential back-off. Each request has its own freshness rule: terms, MPs
  and sessions daily; the sittings of a session not ended, or ended within `Seimas:RefetchDays` (14), on every run; the
  agenda and proceedings of sittings that started within those days on every run, older ones once; the agendas of the
  next sittings that have not started on every run (below, "Sittings ahead"); a vote's per-MP result, once stored, on
  every run while the vote is under `Seimas:ResultRefetchDays` (2) old (the sitting day and the next), then never; a
  result still missing on every run within `Seimas:RefetchDays`, then daily while the vote is under 60 days old and
  weekly after that. The agendas and proceedings are walked oldest sitting first, then the agendas of the sittings ahead
  (a bill's title and link are the latest agenda's; an earlier sitting's agenda that changes afterwards does not bring its older link back), then the day's approved agenda is applied (8.4), then the results
  newest vote first, so a sitting day's results come early in the run. An answer identical to the one stored is only
  marked as fetched again. The first run on an empty database reads the whole term; a run that broke off is resumed by
  the next one. Statistics are recomputed after each run that changed anything, and after one that follows a run that broke off.
  A failed run is a failed job on "Foniniai darbai" (6.3), forgotten there after 7 days; one stopped with the worker
  is "Nutrūko", not a fault.
- **An answer that cannot be applied as it stands.** One the parsers cannot read stops the run when the rest depends on
  it (the terms, the MPs, the sessions, a session's sittings); a sitting's agenda or proceedings, or a vote's result, is
  left unparsed and passed over, the run goes on with the next and is marked failed at its end, and the next run asks for
  it again. An outage stops the run at once. An MP list with no MP, or with not one membership or not one contact while
  the term has some, is unreadable and changes nothing (each MP's memberships and contacts are otherwise taken as the
  whole truth). A ballot row that matches no MP (an MP sworn in after the list was last read) leaves its result
  unparsed, with the rows that match applied: the next run reads the MP list again, however fresh, and the result again;
  a row that still matches no MP once the list was read after the result was first fetched is skipped with a warning.
- **Recurring:** the scheduled job (`parliament-import`) is asked every 15 minutes and runs when due: every 15 minutes
  on a day with a sitting, hourly otherwise, and every 15 minutes until a first run succeeds. A day with a sitting is
  one with a sitting that started that day or that its agenda plans for that day (`ImportSchedule.SittingDay`), so on a
  sitting day the import runs every 15 minutes from midnight and sees the sitting start, and the day's agenda approved,
  within a run or two. A run that imports nothing says why, never silently: a log line at information level ("Parliament
  import not due (last start yyyy-MM-dd HH:mm); skipped") and the parameter "Skipped" on the job's page of the jobs
  dashboard (6.3), also when an administrator triggered it by hand.
- **By hand:** four jobs on the jobs dashboard that never run on a schedule, only by "Trigger now": `parliament-members`
  (the terms, the MP list with memberships and contacts, the sessions), `parliament-sittings` (every session's sittings,
  every started sitting's agenda and proceedings, however old; the sittings ahead as in every run), `parliament-votes`
  (every recorded vote's per-MP result, however old) and `parliament-everything` (all three, a full re-read as on an
  empty database). Each is the scheduled walk with its part forced: that part's requests are fetched again however
  fresh, the rest keeps the recurring rules, and everything else is as in a scheduled run (raw storage by hash, an
  unchanged body not applied again unless the parser is newer, one import at a time, one `import_run` per run with the
  forced parts after the address in its source, statistics recomputed). Ballots are matched to the MPs already imported,
  so the MPs come before the votes, and `parliament-everything` walks MPs, then sittings, then votes. A manual run that
  finds another import running, or that the service fails, fails the job, listed with its reason; its outcome is the
  job's parameter "Outcome".
- **Sittings ahead** (owner, 2026-12-01). The open data lists the whole session's sittings ahead, each with an empty
  `pradžia` and `pabaiga` until it starts (its start appears within about half an hour after it began). They are stored
  as not started (`sitting.starts_at` empty), and nothing that means a sitting was held reads them: votes, statistics,
  the analytics' bills discussed (8.26), the days with a sitting the summaries to MPs are timed by (8.4), the
  proceedings. Before a sitting starts its agenda already lists the proposed items, and its `SeimoPosėdis` carries the
  planned time (`laikas_nuo`, `laikas_iki`, stored as `planned_starts_at`, `planned_ends_at`); the planned start dates
  the sitting until it starts. Which agendas are read: of the open sessions' sittings that have not started, those
  numbered after the last one that started and not planned for a day already past, the first `Seimas:UpcomingSittings`
  (4) by number, on every run, a forced run included; never their proceedings. Four covers a sitting week (a morning and
  an evening sitting on Tuesday and on Thursday) at four requests a run; a sitting the Seimas did not hold falls out
  once a later one starts or its planned day passes (`ImportSchedule.UpcomingSittings`, pure). An agenda item keeps
  whether its sitting's latest agenda lists it (`agenda_item.listed`): an item the agenda stopped listing stays stored
  for its votes but is off the agenda, and an answer with no item changes none. What the proposed and the approved
  agenda decide for the day's planned bills is 8.4, "The approved agenda".
- **TAIS projects** (`p2b.tais_docs`, owner, 2026-11-25). One answer without parameters: the projects of every
  institution with an event in TAIS on the current day (registered, a document linked, a new revision), made anew during
  the day. The walk asks for it on every run, at most once an hour, after the sittings, and stores it like every
  response. Its status chronology says how a bill ended (below). Each `Document` whose `projectRegistrationNo` is a Seimas bill's number (`BillNumbers`, its revision
  dropped) creates the bill when the site does not know it, with its `title` and its `url` as the e-seimas link; a known
  bill takes the link and the title only where it has none (an agenda's title stands). Other institutions' projects are
  skipped. It holds only that day's events, so a day not read is not read later: the bills registered earlier come from
  the agendas (the open data's, or entered, 8.4).
- **Proposals to bills** (data.gov.lt dataset 2611, owner, 2026-12-14). The walk asks for every proposal registered
  since the term began (`reg_data` from the term's start, one answer of about 2 000 rows), at most every six hours, last
  of all and also when the Seimas's own answers failed the run (they then attach to the bills already stored), and stores the answer like every response (`Proposals:BaseAddress`; empty: not read). A row is kept when its
  title is a proposal's ("Pasiūlymas…", "Pasiūlymai…", not a conclusion or another document) and its number, revision
  dropped (`BillNumbers`), is a bill the site knows; proposals create no bill. The answer is applied at every
  reading, the same one too, so a proposal that came before its bill attaches once the bill is known. Each kept row is one `bill_proposal`, keyed
  by the dataset's own row id, with its revision as written, its date, its e-seimas link, whether its title says it was
  withdrawn ("(atsiimtas)"), and its authors: the MPs, each name read from "Seimo narys …" or "Seimo narė …" and matched
  by name among the term's MPs (a name with no match is kept as written), or else the sending institution, unless that
  is the Seimas itself. When the site first had it is kept (`listed_at`; followers are told of new ones, 8.33.9). A private person's name is never there to keep. A proposal the answer no longer holds is
  shown nowhere from then on but kept (`gone_at`), so when the source lists it again its description, what a moderator did
  with it and its support are its own still. A proposal is the same one while the answer has the same bill and
  e-seimas document, also under another row id (when the document is listed once); a row that moves to another bill or document is another proposal, which starts with no description
  and no support (people supported the earlier text). An answer with no rows changes nothing. The portal being unreachable is logged and leaves the run's outcome to
  the Seimas's own answers: it is a second source, read again at the next run; an answer it cannot read fails the run
  like any other.
- **How a bill ended** (owner, 2026-12-22). The votes come first: they are in the open data within the hour. e-seimas's own
  status of the bill comes hours or days later and confirms or corrects them. It is the last event of the bill's
  chronology: "Priimtas teisės aktas", with the adopted act's number, "Projektas atmestas" or "Projektas atsiimtas"; any other last event
  (registered, a new revision) says nothing and changes nothing. It is read in two places and kept as one `bill_outcome`
  per bill, with the day e-seimas gives:
  - the TAIS projects (above), for every bill whose status changed that day: in practice the adoptions, some days after
    the vote. No rejected bill has been seen there yet;
  - the bill's e-seimas page (`portal/legalAct/lt/TAP/{id}`, `ESeimas:BaseAddress`; empty: not read), by the worker hourly
    from 07:00 to 22:00, at most 30 pages a run, the newest votes first, stopping after three failed fetches in a row. It
    reads first the pages of bills without an outcome whose last voting day may have ended them: an approved motion with the
    word "atmesti" or "laikyti … nepriimtu", or an adoption worded "Sprendimas nepriimtas". Every six hours for a week after the vote, then daily
    until the thirtieth day, and once however old the vote; after an adoption only from the seventh day, in case the open
    data missed it. What is left of the run goes to the other bills without an outcome or a vote on adoption, each once and then
    weekly, the longest unread first: a secret ballot, a withdrawal and a vote the open data leaves out end a bill without a
    vote that tells of it. A bill's address may be of an older text, whose page says only "Senas variantas" and does not link to
    the newer one: that one is found by the bill's number in e-seimas's search, and when it says that the bill ended, its
    address becomes the bill's. A page is not kept; one that could not be read is on the import log (below), and after five failures
    in a row the bill is left.

  The same chronology names the day the bill was registered (the earliest "Projektas užregistruotas registre": each revision is
  registered again; the earliest over all the revisions an answer holds, and an earlier day in a later answer corrects the one kept), shown with its stage and planned day (8.12.1; owner, 2026-12-30) and kept as `bill.registered_on`. It comes with either
  reading above; for the other bills the same job reads their pages after its own, up to 100 a run, the latest voted on first, and a page
  that named none, or did not answer, again after seven days.

  **Who initiated a bill** (owner, 2027-01-01) is on the same page, in "Parengė:" of its first text: shown on the bill's page (8.12.1; owner,
  2027-01-02), and the MPs among them used for an MP's news (8.35.1) and for mentioning (8.36). Kept in the source's order (`bill_initiator`), the Government before its ministry. The
  line gives no identifiers and mixes names with email addresses and telephone numbers, so what is kept of it is:
  - an MP, known by the whole name; one written "Seimo narys" or "Seimo narė" whom the site does not know, or whose name two MPs share, by the name alone;
  - the Government, a ministry and the President, without "Lietuvos Respublikos" ("Respublikos Prezidentas" for the President);
  - a committee, a commission or the Speaker, but only from the page of the bill's first text ("Reg. Nr." without a revision): a later revision's page names the
    committee that reworked the bill. "Lietuvos Respublikos Seimas", which stands on every bill of the Seimas's own, says nothing and is left out;
  - nobody else: a name without "Seimo narys" may be a private person's.

  It is read once: for a bill registered that day from the TAIS projects (`preparedBy`, of a first text alone); for the others the same job reads up to 100 pages a run
  after the days of registration, the newest registered first, and a page that named nobody, or did not answer, again after seven days. The page read is that of the document
  the bill's first agenda links to; a bill known only by a later revision that a committee reworked has no initiators.

  Checked on 62 bills' pages on 2027-01-02: every first text named MPs (1 to 41), the Government with one ministry, the President or a committee. The committees' agendas in
  the open data have "iniciatoriai" too, but one name alone for a bill of several MPs, and no ministry.

  What it changes:
  - **A rejection** closes the bill's record (8.1 step 6) unless the bill was voted on after the day of the status. The
    decision is that day's last vote on the bill; with no vote that day, the day itself, with the e-seimas page as the
    source, as it is when that vote is on the ballot paper of a secret ballot. Seven wordings of an approved motion to reject close it at once, without waiting for the status
    (`BillCatalogue.ApprovedRejections`); any other wording waits for it. An adoption named for the same day or a later one
    outweighs the wording.
  - **An adoption** makes the day's last vote worded "Sprendimas nepriimtas – dėl … priėmimo" the adoption, whatever its
    numbers, when no vote of that day is classified as one (`vote.adopted_by_status`). A moderator's correction still wins.
    The status never takes away an adoption the votes show. When the open data brings that vote after the status, the import
    that reads it makes it the adoption. When it has no vote on adoption at all (the Seimas's data leaves out secret ballots,
    and now and then an open vote), the status closes the record from the third day after the adoption, with that day and the
    e-seimas page as the source, unless the bill was voted on after it.
  - **A withdrawal** closes the record on the day e-seimas gives, with its page as the source, unless the bill was voted on after it.
  - **The act's number** is the bill's act in the Register of Legal Acts (below), before any matching by title.

  Checked on 2026-12-22 on e-seimas: of 21 bills the Seimas rejected from September to December 2026, 18 read "Atmestas" and
  3, all rejected on 2026-11-05, still "Registruotas"; six adopted bills whose votes were worded "Sprendimas nepriimtas" read
  "Priimtas teisės aktas"; bills adopted that morning still read "Registruotas". On 2027-01-02, of the 692 bills open on the
  trial: 580 "Registruotas", 40 "Priimtas teisės aktas", 12 "Atmestas", 4 "Atsiimtas" (XVP-186, 456, 1256, 1469), 56 "Senas
  variantas". Of the 56 that had ended, the votes of 11 say so in the wordings above and under "Vote classification"; for the rest the open data has
  no vote that ended the bill.
- **Acts the Seimas adopted** (the Register of Legal Acts, owner, 2026-12-16). After the proposals, in the same way (at
  most every six hours, also when the Seimas's answers failed, `LegalActs:BaseAddress`; empty: not read), the walk asks
  for every act the Seimas adopted since the term began (about 1 300 at the end of 2026, one answer; one that holds fewer
  rows than its total, or gives no total, is unreadable, so a cut list never deletes). A row is kept when it has a number, a title, an
  adoption day and an https e-tar.lt address; each is one `legal_act`, keyed by TAR's document id, kept whether or not a
  bill matches it; an act the answer no longer holds is deleted. Which bill an act was adopted from is worked out when
  the bill is read, since the register names no bill. Where e-seimas names the act's number (above), it is that act, or none
  while the register does not list it. Otherwise, of the acts adopted on a day the bill had an adoption-stage result
  (the latest such day first), the one whose title is the bill's, read as the act's (a draft's kind, quotation marks and
  "projektas" dropped, "… įstatymo" as "… įstatymas", "Lietuvos Respublikos" and "(nauja redakcija)" left out), when no
  other act or bill of that day has that title; failing that, the one that amends the same act ("… įstatymo Nr. I-1489",
  "… kodekso"), when no other act or bill of that day does, as articles are often added or dropped from a title on the
  way. Anything less sure shows no act: two bills of a day with one title get none. Checked against the trial's data on
  2026-12-16: 886 of the 934 bills with an adoption-stage result since June 2025 matched, none to a wrong act (most of the
  rest were adopted in the last two weeks and not yet published in TAR, or are protocol decisions, which TAR does not
  hold).
- Every open-data response is stored in `raw_document` with its hash and kept; parsing is a separate, repeatable step. The
  hash leaves out the second the open data made the answer (`suformavimo_laikas`), so an answer that differs from the last
  only in it is the same answer: it is not stored again or parsed again, and the first copy stays.
  Upserts are keyed by Seimas identifiers, so re-running any step changes nothing. A ballot is matched to an MP by
  `asmens_id`, or by name among the term's MPs when the row has none. (The e-seimas agenda documents are not open
  data and are kept only 90 days, 5.1.)
- **Vote classification.** One agenda item can have many votes (amendments, procedure, the stage result). A rule set over
  the motion's wording (`VoteRules.Classify`) marks each vote a stage result, an amendment, a procedural vote or "other".
  An attempt reported as `Sprendimas nepriimtas` and anything the rules cannot classify are shown as "other", without a stage.
  The open data gives that same wording to some votes that adopted the bill, so a vote on adoption worded "Sprendimas
  nepriimtas – dėl … priėmimo" (a resolution's "… priėmimo be pataisų") is the adoption all the same when at least 71 MPs voted (more than half of all 141) and more
  than half of those who voted were for (`AnalyticsRules.IsAdoptionWordedAsNoDecision`; owner, 2026-12-22). Not for the
  Constitution, a constitutional law or a statute, which need more votes. It shows once the vote's result is read. Checked
  against the 24 such votes from March to December 2026: all 17 with fewer than 71 MPs voting were voted on again; of the 7
  others, TAR lists 5 as adopted that day, one was voted on again and adopted 7 minutes later, and the Seimas's press
  release says the last (XVP-2135) was adopted. An adoption the numbers do not show is corrected by e-seimas's status
  ("How a bill ended"). An approved proposal to adopt the whole act is the adoption too: a law the President returned ("Pritarta –
  dėl pasiūlymo priimti grąžintą įstatymą …"), a resolution ("… priimti šią rezoliuciją …"), not a protocol resolution, which
  the Seimas may adopt beside a bill that goes on.
  The proceedings can supply an item absent from the agenda.
- **A vote on a group of items is on every bill of the group** (owner, 2026-12-01). The Seimas often votes on several
  items at once ("Klausimų grupė", for example the presentations of a package of bills); the proceedings list such a
  vote only under the group's own discussion, which names no bill and lists its items' agenda numbers ("1 - 5. 1,
  1 - 5. 2"). The import finds the group's bills by those numbers among the sitting's agenda items (white space and a
  trailing dot aside), then among those the agendas of the day's other sittings still list (a package moved from the
  afternoon to the morning keeps its numbers in the afternoon's agenda; a number two of them give to different bills finds
  none), and from the proceedings' items that carry the group's id. The vote is recorded once and is on
  each of those bills (`vote_bill`), so each bill shows it among its votes and stages, and it counts for each wherever a
  bill's votes count: the start page's voted days, the history of votes, the follow emails, the closing job, the MPs'
  responses and the analytics. The vote keeps one main bill (`vote.bill_id`): its agenda item's when the vote is also
  listed under one of the group's items, otherwise the group's first by the agenda's order; a list of votes that is not
  about a bill (an MP's votes, a faction's, the statistics page's split votes) names that one, followed by how many
  other bills the vote is on ("XVP-0412 · +3 projektai", owner 2026-12-01). The vote's page names
  every bill of the group under "Balsuota dėl kelių projektų kartu"; the API's vote answer carries them in `bills`.
- **Bills the Seimas considers together** (owner, 2026-12-07). The open data has no field for a package of bills or for
  alternative bills; it marks a package only by the agenda's numbering: a sitting's agenda lists the package's bills as
  sub-items of one item ("1 - 4. 1.", "1 - 4. 2.", …), and a vote on several of them is a vote on a group of items
  (above). A bill is listed together with every other bill that shares such an item with it in any sitting's agenda
  (`TogetherRules.Key`: the number less its last ". n", white space and a trailing dot aside; an item with no sub-number
  shares nothing) and every other bill of a vote it is on. Alternatives that the Seimas does not group are not linked.
- **A moderator corrects a classification** (owner, 2026-11-20). A moderator or an administrator in a staff-passkey
  session sees, on the vote's page (`/seimas/balsavimai/{id}`), "Moderuoti" (owner, 2026-12-30): the same shield before "Dalintis" as
  on a bill's page (8.12.3), at the end of the line under the title, and no section of its own, so the page below is the same for
  everyone. Nothing waits on a vote, so no action stands out of its menu (8.3), which holds "Pataisyti klasifikaciją" and, on a
  corrected vote, "Grąžinti taisyklių klasifikaciją", then the actions on the summaries of what was said (8.29.4). Each opens its
  form in a dialog (8.16.8), which starts with the classification in force ("Klasifikacija: Stadijos balsavimas · Priėmimas.") and either
  "Balsavimo rūšis nustatyta automatiškai pagal jo formuluotę." or "Pataisė moderatorius {yyyy-MM-dd HH:mm}: {statement}" with the
  rules' own classification under it; never who. Correcting has the kind as radios (stage result, amendment, procedural, other), the
  stage as radios, shown only for a stage result, and a required statement; the return has a required statement. A dialog
  closed with something typed keeps it and says so under the line, as on a bill's page (8.12.3). Only the kind and a stage result's
  stage are corrected: an amendment takes its agenda item's stage, as the rules place one, and a procedural or other vote
  none; the totals, the ballots and the wording are Seimas data and stay as imported. A correction to what the vote has
  already (`vote-classification.unchanged`) or to the rules' own classification (`vote-classification.rules`: that is
  the return) is refused, so "corrected" always differs from the rules. Each action is audited (`vote.reclassified`,
  `vote.classification-reset`: the classification before and after and the statement, nothing about any person). The
  moderators' queue lists no votes.
- **The correction survives imports.** It is kept apart from the rules' result (`vote.kind_override`, `stage_override`,
  `overridden_at`, `overridden_by`, `override_statement`). One pure function (`VoteClassification.Effective`: the
  correction when there is one, otherwise the rules') writes the classification in force to `vote.kind` and `stage`, on
  every parse of the proceedings and on every moderator's action; re-parsing and re-importing run the rules again and
  never touch the correction. Every reader reads `kind` and `stage`: the vote, a bill's votes and stages, an MP's votes,
  a faction's votes, the history of votes and its filters (8.18), the agenda's recently voted, the follow emails, the
  bill's final vote (closing, MPs' responses) and through it the analytics (8.26).
- **The effects follow the classification in force.** A vote corrected into the adoption-stage result is the bill's
  final vote: the hourly job closes the bill's record at its next run (8.1 step 6). A record closed by the vote is never
  reopened, so a vote corrected out of the adoption stage could leave a closed record without its final vote; instead,
  the closing vote of a record (closed, or hidden after it closed) stays the adoption-stage result: a correction or a
  return to rules that classify it otherwise is refused (`vote-classification.closing-vote`, 409, whose text says why),
  and the menu says so in place of the actions. Whether a vote closed a record is the Appeals module's answer
  (`IClosingVotes`).
- **Readers know.** The vote's page says "Klasifikaciją pataisė moderatoriai" beside the stage: a hint (8.15) whose
  answer says the rules classify a vote by its wording and that the moderators corrected this one, "Plačiau" to the
  methodology (`/metodika#stages`, which says moderators correct a wrong classification and that the correction
  survives re-reading the data). Never who or why. The API's vote answer carries `classificationCorrected`.
- Data quirks are first-class: consensus votes are stored with `is_consensus` and no ballots. The Seimas's note on a
  result (`komentaras`) is stored and shown next to the result, except the standing disclaimer "Elektroninėmis
  priemonėmis gauti individualūs balsavimo rezultatai neatitinka protokole įrašytų suminių rezultatų": lrs.lt puts it on
  every result whether or not the per-MP rows add up to the totals (all 6 295 results of the term, every one adding up,
  2026-11-24), so on its own it says nothing about the vote beside it. Instead we compare: when a result has per-MP rows
  and all three totals, and the rows marked už, prieš and susilaikė, counted, differ from the totals, the note is that
  same sentence (owner, 2026-11-24), followed by any other note the Seimas gives; otherwise the disclaimer is left out
  and any other text is shown as written. The rows counted are lrs.lt's, not the ballots we matched to MPs (a row
  matching no MP is our own warning, not a difference in the Seimas's numbers). Pure rules (`VoteRules.RowsAddUp`,
  `VoteRules.OfficialNote`) decide this when parsing. The invented stand-in data has Seimas-wide totals and 14 MPs, so
  every one of its votes carries the sentence. The methodology says once, in "Ypatingi atvejai" (`/metodika#vote-notes`),
  that the Seimas gives this disclaimer, that the official result is the one in the sitting's protocol, and that the
  sentence is shown beside a vote only when its per-MP votes do not add up.
- A run the service fails is marked failed and logged as an error for the alerting (9.4); the next period retries, and
  the pages keep showing the last good data with its import time.
- **What each run brought** (owner, 2026-12-03). Anyone can see when the import ran and what it brought, on a public,
  server-rendered page `/seimo-duomenys` ("Seimo duomenų gavimas"), with no script. While a run applies an answer, it
  notes what the changes it is about to save mean to a reader (`ImportChangeNotes`, from the change tracker) and saves
  the notes in the same transaction (`import_change`: the run, a kind, what it is about, a count). The kinds
  (`ImportChangeKinds`): a sitting listed for the first time, started (its start given) or ended; items a sitting's
  agenda started or stopped listing (by sitting); a vote the proceedings give for the first time; a vote's per-MP results
  read for the first time; a bill the site did not know; speeches; any change to the terms, MPs, memberships, contacts or
  sessions (one count); the day's approved agenda changing that day's planned bills (8.4, by day); every other change
  (a title, a stage, a vote's totals or wording) as one count. A result's ballots, a vote's bills and the statistics come
  with a change already named and are not counted on their own; a new place in an agenda alone is not noted. Each run
  also counts the answers that differed from the one last applied for their request (`import_run.changed_answers`).
  A run from before runs noted what they brought (`changed_answers` empty) shows its requests and changed rows with
  "išsamiau neužrašyta" and is folded only when it changed no row; its notes are not rebuilt.
  The page shows one Vilnius day (`?diena=yyyy-MM-dd`, today without one), its runs newest first: the start time, a tag
  when a run failed ("Nepavyko"), was cut off ("Nutrūko"), is running ("Vyksta") or was started by hand ("Paleista
  rankiniu būdu"), the requests made and the changed answers, then each kind with its count and the first ten things it
  is about (sittings with their number and time, votes linked to their page with bill, stage and time, bills linked to
  their page, days, the agenda items speeches were given on with bill and stage and no link, as their text comes only
  with the stenogram, and for other changes the kind of record changed, such as "posėdžių duomenys", so a change repeated
  on every run shows what it touches), and "ir dar N" for the rest; a kind naming more than three things is a disclosure (8.15), so a sitting
  day's runs can be scanned. **What says the same is one line a day**, whatever stands between (`ImportLogRules.Lines`, pure): the
  runs that succeeded and brought nothing ("00:00–23:45 · tikrinta kartų: 80, pokyčių nebuvo"); the runs that failed for
  one reason and brought nothing ("00:45–23:45 Nepavyko · kartų: 24" with the reason); one day's agenda read again
  without a change ("07:25–22:25 Įvesta iš e-seimas · kartų: 16"). The last two list every time under a closed "Rodyti
  visus", a failed run there with its requests and the reason's detail. Lines stand newest first by the last time of each. Links lead to the nearest earlier and
  later days with runs. **Why a run failed** (owner, 2026-12-21) is a line under it, "Kodėl: …" (`ImportRunProblems`,
  pure, from the run's stored error): the open data gave no usable answer (with the request and what came back, such as
  "p2b.ad_seimo_nariai: HTTP 403"), an answer could not be read (with the parser's note), some answers could not be read
  (with their requests), or "vidinė klaida", a fault of the server itself, whose text is never shown. The e-seimas reads
  that failed or were held that day (8.4, "Reading the draft agenda"; 8.32.3, "Reading the conclusions"; 8.13, "Reading the official texts"; 8.29.4, "Summaries from the stenogram"; a bill's status, "How a bill ended") are listed under "Ko nepavyko perskaityti iš
  e-seimo" (`reading_problem`): the time, how many times, the document linked, its sitting day, and why with the detail
  the server made (an HTTP status, the day the document names, the counts of a held day), never a fault's own text; the
  same problem of the same document is one line a day. A line says only what was not read; what was read before stays. The same day also shows what reached the site from e-seimas
  through the moderators' pages (owner, 2026-12-03), by staff or the moderators' AI agent (the scheduled tasks), never
  who: the sitting days' agendas entered (8.4: the day, its bills and how many were added, changed or taken off), the
  main committees' days entered from lrs.lt (8.32.2, "Įvestos komitetų darbotvarkės": the committee, linked to its page, the
  day and the same counts), the
  bills' descriptions written, changed or removed (8.13, with their source label), and the debates' summaries saved
  (8.29, by the item's latest vote, with its source label). They are read from what those actions already keep
  (`agenda_entry`, `committee_entry`, the Appeals module's revisions of a description, `debate.written_at`; a debate saved twice shows its
  last save); what else was entered between two runs that brought something or failed is one block, "Įvesta iš e-seimas". The time in every page's source line ("atnaujinta …"), the methodology's "Iš kur
  duomenys" and the footer's "Seimo duomenys" (8.21) link to it. The notes are kept like the runs; nothing deletes them.

## 7.3 What a profile shows

The profile is `/p/{slug}`.

- Name, "Seimo narys" / "Seimo narė", or "Buvęs Seimo narys" / "Buvusi Seimo narė" when the mandate has ended; linked
  tags for the current faction and committees. The first tag always says where a sitting MP is today (owner,
  2027-01-01): the faction; for an MP of the mixed group, "Mišri Seimo narių grupė" in the same look without a link (it
  has no page); for the Speaker, who may belong to no faction, the post ("Seimo Pirmininkas"); for an MP with none of
  these, "Be frakcijos". Then how elected, constituency, nominating party, terms served, mandate dates.
- All current memberships with their roles under "Pareigos Seime", and former memberships with their dates.
- Official contacts (the e-mail address as a link).
- **Dalyvavimas balsavimuose:** of the recorded votes held during the MP's mandate, the share in which the MP voted for,
  against or abstained ("balsavo {n} iš {m}").
- **Balsavo kaip frakcija:** of the votes the MP took part in where the MP's faction had a position (at least two thirds
  of its members who voted chose the same option), the share where the MP chose that option. The number of free votes is
  shown beside it ("frakcija balsavo laisvai: {n}"). Votes the MP missed are not counted here: an absence already shows
  in the participation figure. The mixed group of MPs is not a faction and has no position: its members, and MPs outside
  any faction at the time of a vote, have no figure for those votes; when the MP's faction memberships do not cover the
  whole mandate, the profile names the periods counted ("Skaičiuojama tik narystės frakcijoje laikotarpiu: …").
- Up to ten of the latest recorded votes in which the MP voted for, against or abstained: bill, stage, date, the MP's
  choice, the faction's split and a link to the vote page. "Visi balsavimai" leads to the full mandate history
  (`/p/{slug}/balsavimai?aktualus=visi`, 8.18), including missed votes and decisions by consensus.
- **The full history is filtered** (owner, 2026-12-04) as the history of votes is (8.18), by one GET form above the list:
  the bills' search ("Projekto Nr. arba pavadinimas", a vote found by any of its bills), "Kurie balsavimai" ("Visi
  balsavimai", the default; "Projektų etapų balsavimai"; "Tik balsavimai dėl
  priėmimo") and "Iki". By its bare address it opens with the votes on bills marked "Aktualus" (8.18). Beside "Filtrai", the MP's ballot in the ballot list's closed control (8.17), "Pagal balsą": "Visi", "Už",
  "Prieš", "Susilaikė", "Nebalsavo", each with its count within the search, the kind and the day; "Nebalsavo" is a vote with
  a result, not by consensus, where the MP did not vote for, against or abstain, so decisions by consensus and votes
  without a result are only under "Visi"; a ballot with none found is named without a link. The address carries the
  state (`?q=`, `?kas=visi|etapai|priemimai`, `?balsas=uz|pries|susilaike|nebalsavo`, `?iki=`, `?rodyti=`), no island
  and no script; a value the page would not make is the default. The first 50, "Rodyti daugiau" adding 50 with "Rodoma
  {n} iš {m}", at most 300 on a page, then "Ankstesni balsavimai" from the day of the last vote shown ("Iki" set to it,
  or the day before when all 300 fall on one day). Nothing found says "Nerasta nė vieno balsavimo." and offers to clear.
- **Pasiūlymai projektams** (owner, 2026-12-15), after the votes: the bills the MP made proposals to this term (7.2),
  one row per bill, the bill with the MP's latest proposal first: the latest proposal's date, the bill's number linked to
  its page's proposals (`/seimas/{number}#proposals`) and its readable title, "Pasiūlymų: {n}", "atsiimta: {k}" when some
  were withdrawn, and "kartu su kitais" when any was made with other authors. The first five bills, "Rodyti daugiau"
  adding more (`?pasiulymai=`), as on a bill's page. No total of the MP's proposals and nothing that ranks or compares
  MPs: a number of proposals says little (one bill drew close to a thousand) and the source does not say which were
  accepted. A "Kas tai?" hint says so, and that the list holds this term's bills the site knows; the source line names
  data.gov.lt (CC BY 4.0). No section when the MP made none. An author name that matched no MP stays on the bill's page
  only.
- The source line, as on every page of Seimas data: "Šaltinis: Lietuvos Respublikos Seimo atvirieji duomenys, CC BY 4.0
  · atnaujinta {time of the last import} · Metodika".
- The MP's responses (8.5.6), "Profilį tvarko Seimo narys arba jo biuras" when the profile is taken over (8.5.2), and
  "Sekti" with how many members follow the MP (8.11.2) and "Dalintis" (8.11.5).

Also: the list of MPs (`/seimo-nariai`: search by name, filter by faction and committee, and a signed-in member's "Tik
mano", `mano=taip`, the MPs they follow, rendered by the server for them, 8.16.1; the filters beyond the search under
"Filtrai", 8.12.5; under them, on the whole list, a row of the letters last names begin with, each leading to its group;
a faction, a search or another list of fewer than 30 sitting MPs is one list without letters; a row is the name with the
faction in small print, or for a sitting MP of no faction what the profile's first tag says, in two columns where there
is room, and the whole row leads to the profile; the MPs who left
this term stand in a sheet of their own; `MpLetterRules`, pure: "Ą" stands under "A", "Y" under "I", while "Č", "Š" and
"Ž" are letters of their own), faction and committee pages
(`/frakcijos/{slug}`, `/komitetai/{slug}`), a vote page with the seat map rendered as SVG on the server
(`/seimas/balsavimai/{id}`), a bill page with its stages and votes (`/seimas/{number}`), and a public methodology page
(`/metodika`) that states each formula above in plain language.

The seat map shows each MP where they sit in the plenary hall, coloured by their choice: four sectors
with aisles between them, six rows each, as the Seimas's seating plan draws them ("Seimo narių vietos Seimo posėdžių
salėje", a PDF on lrs.lt; owner, 2026-11-27). The open data has no seats, so the plan is copied into the code
(`SeatingPlan`, with the plan's date) and copied again when the Seimas publishes a new one: a browser agent in the
owner's Chrome checks the plan's date, reads a newer plan and changes the file on a branch for review
(`.claude/skills/seimas-seating`); the moderators' page says when the plan and the sitting MPs differ (8.3). An MP who
came after the plan takes one of its free seats; a vote with more such MPs than free seats (an earlier term) is drawn
as a plain hemicycle with the factions together, largest first.

A seat's name, faction and choice show in a small box beside it, the seat outlined (owner, 2026-12-30): under a mouse; after
a click or a tap (the seat nearest the finger), until a press elsewhere, a second one or Escape; and under a finger held on the map,
from seat to seat as it moves, above the finger so that it does not cover the name; the last one stays when the finger
is lifted. A finger that moves at once scrolls the page. On a screen with a mouse too, a touch ends what the resting mouse names. Without script the browser names a seat under a mouse. A screen reader
gets the map as one image; every MP's vote is in the list on the same page.

Every list of MPs in the order of their names (the list of MPs, a faction's and a committee's members, a vote's ballots,
8.17) shows the last name first, as the list is read: "Petraitis Jonas". The list of MPs finds a name typed either way
round. Elsewhere (a profile's heading, a response, a comment, an email) the name stays first name first.

## 7.4 API (all public, cached, with ETags)

```
GET /api/v1/terms/current
GET /api/v1/mps?faction=&committee=&q=&cursor=
GET /api/v1/mps/{slug}
GET /api/v1/mps/{slug}/votes?q=&kind=&choice=&until=&broadInterest=&limit=&cursor=   newest first, 50 by default, at most 300;
                                             kind all by default; with the total found and each ballot's count
GET /api/v1/mps/{slug}/proposals?limit=      the bills the MP made proposals to (7.3), latest first, 5 by default,
                                             at most 2000, with the number of bills
GET /api/v1/factions            GET /api/v1/factions/{slug}
GET /api/v1/committees          GET /api/v1/committees/{slug}
GET /api/v1/bills?q=&cursor=                 bills with votes, latest vote first
GET /api/v1/bills/{number}                   with the act adopted from it (7.2), when one matches
GET /api/v1/bills/{number}/proposals?limit=  its proposals and their support (7.2, 8.33.6), 5 by default, at most 2000, with the totals
GET /api/v1/bills/{number}/debates           what was said about it (8.29.5): each debate with summaries under its vote, the latest first
GET /api/v1/votes?q=&kind=&until=&broadInterest=&limit=&cursor=   the history of votes, newest first (8.18)
GET /api/v1/votes/{id}                      totals, wording, notes, faction positions, every ballot
GET /api/v1/meta/imports                    last successful import per source
GET /api/v1/meta/imports/log?day=           a Vilnius day's import runs and what each brought (7.2), today without one
```

A moderator's (7.2): `GET`, `PUT` (kind, stage, statement) and `DELETE` (statement)
`/api/v1/moderation/votes/{id}/classification`, never cached.

## 7.5 Done when

The parliament pages work at 1280 px and 390 px in both themes without sideways scrolling, and render without
JavaScript. An import outage leaves the site up and clearly dated (7.2). The two statistics are pure functions with unit
tests (`MpStatisticsRule`, `FactionRule`).
