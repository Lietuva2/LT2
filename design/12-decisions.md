# 12. Decisions made

The owner's decisions that hold today, by section of the design, each with the date it was made or last changed. The
sections say how each is built; what is still open is in [12-open.md](12-open.md).

## 4. Solution layout

- A feature's parts are named alike across the solution, not kept in one folder (section 4); `AGENTS.md` says so
  (2026-11-19).

- Product code on `master`; the concept website and the discovery notes stay on `docs` (2026-11-12).
- A new page or form that only the server renders calls its module's interface directly and gets no API endpoint; the
  existing ones stay as they are (section 3, 2026-12-28).

## 6. Security and data protection

- Administrators set and lift writing restrictions as moderators do (6.3, 2026-11-13).
- The positions consent covers a person's side on bills, the arguments they mark "Man svarbu" and the proposals they
  support; its text is version 2026-12-28. A consent to an earlier text is not the one in force: the person is asked again before a new side or
  mark, and nothing of theirs is deleted (6.5, 2026-11-18).
- It is asked in one dialog with a short text, the whole text one press away, everywhere a first side, mark or support is
  pressed; on the account page the dialog opens with the whole text (6.5, 8.16.8, 2026-12-28).
- The account page shows the positions consent and its withdrawal for any consent not withdrawn, whatever text it was
  given to ("show any live consent"); a consent to an older text has one line more, with the text in force to read and
  accept there (6.5, 2026-11-19).
- A public profile switched on under an earlier consent text stays on (the earlier consent covered it); the person is asked
  once, on the account page where the switch is, by one line and a way to read the text in force and accept it; switching the
  profile off stays one step; no email, no banner elsewhere (8.25.1, 2026-11-19, "go ahead with the designer's recommendations").
- Our own security check with free scans, not an external penetration test, comes before the first real summary to MPs
  (6.7, 2026-12-25).

## 6.2 Sign-in and accounts

- Minimum age 18, self-declared (2026-11-12).
- Registration by email only (2026-11-12).
- Accounts are confirmed by email. Confirming one's identity is a further step, optional and gating nothing a member does in their
  own name (6.2, 2026-11-19). Its uses: counts of confirmed persons beside the totals (8.4, 8.12, 8.26, 8.33; built), a requirement
  for speaking for an organisation (built, next) and for a delegate, the mark "Patvirtintas asmuo" on a public profile, proof of age instead of the declaration, looser limits,
  and no 30-day wait for a confirmed person's positions (none of these built). It stores only the fact, its date, whether an
  administrator did it and a keyed hash under a unique index; never a personal code or a document number, and the name only for someone who chooses to show it (below).
- Smart-ID and Mobile-ID first, through SK ID Solutions' Authentigate; the EU Digital Identity Wallet is added when Lithuania has one
  (6.2, 2026-12-24). It stays switched off until there is a contract with SK.
- Two rules on the counts of confirmed persons, accepted with it: a side's number is shown only when at least 10 are confirmed
  and the rest of the side is none or at least 10; and the numbers change only at night, and take people in or out only when
  at least 10 joined or left (6.6, 2026-12-24).
- Speaking for an organisation needs a confirmed identity and a passkey, both; a setting switches it on from a day and off at once
  (6.2, 2026-12-24). MPs, their offices, staff and members acting in their own name keep their rules.
- Confirming one's identity is encouraged in two places (6.2, 8.12.1, 2026-12-29): at the top of "Profilis" and, right after a side is taken, on the bill's page.
- A member may show their confirmed name (6.2, 2026-12-29): by a tick while confirming their identity the display name comes from the provider and
  carries its mark: a small tick on arguments and comments, the tag "Patvirtintas vardas" on the public profile, and the account's own level says it; changing it by
  hand is asked about first and takes the mark away; without the tick the site does not receive the
  name. Never required, and switched off until the owner switches it on.
- Nobody under 18 is confirmed, and nothing is kept about someone refused (6.2, 2026-12-24).
- An administrator can confirm a person by hand, from their identity document (6.2, 2026-12-24).
- The confirmed persons' count replaces the count for accounts older than 30 days under a side's number, never both; the 30-day count
  stands only until a bill has enough confirmed persons to say (6.6, 2026-12-24).
- An account is pending until its address is proven; the display name and the age declaration are asked after the code,
  and an invitation's use is counted then (2026-11-12).
- A sign-in code belongs to the address and can be typed into any browser; ten codes a day per address from browsers that
  have not signed in before, with known browsers (8.20.2) (2026-11-12).
- A staff role works only with a staff passkey, activated by a code the administrator passes on directly; no
  authenticator app (2026-11-12).
- A staff account's session becomes a staff session without signing out, by its staff passkey on `/prisijungti/raktas`
  (8.21, 2026-11-16).
- Personal invitation codes: one per member, unlimited by default (`Registration:PersonalCodeUses`), replaceable, counted
  at completed registration on the code and per day; members see only their own count; administrators see numbers per
  day, per code and per level, never who invited whom, and can switch codes off and on (2026-11-13).
- Signing in and registering are one form: the address, or a passkey, and the person need not know which they are doing (6.2,
  2026-12-28). It is a plain server form, so it works before WebAssembly has loaded.
- A registration says where the person is, "3 žingsnis iš 3" on its last step, and on a phone the brand's words are left out
  of the sign-in page (6.2, 2026-12-28).
- While registering needs no invitation, the code field goes away and no text says a code is needed; links with a code go on
  working and counting (6.2, owner, 2026-12-24).
- While registering needs no invitation, a trial site without email (`Registration:WithoutEmail`) signs any new address in
  without a code (6.2, owner, 2026-12-24).
- A member may change their display name as often as they like; the account keeps no time of the change (2026-11-16).
- Display names are not unique; only the email address is, one account per normalised address (2026-11-19).
- A member can change the account's email address; an account has one address, no second one (6.2, 2026-11-19).
- Changing the email address, as designed (6.2, 2026-11-19: "Yes, build it"); "no" would have changed:
  1. The change starts only in a passkey session or after a code to the address in use, so a stolen session cannot move
     the account. If no: any signed-in session.
  2. The account's other sessions end when the address changes. If no: they stay.
  3. The old address gets a one-time link for seven days that puts it back and ends every session. If no: the email says
     to write to the moderators, and an administrator's tool puts the address back.
  4. An address held only by a pending account is not taken: the change proves it and the pending account goes. If no:
     it is taken until the pending account is deleted after seven days.
  5. The email to the old address shows the new one in part (`r***@pavyzdys.test`). If no: it shows none.
- The trial switch `Registration:WithoutEmail` also needs `Demo:Allowed`: the web does not start with it on unless both
  `Email:Caught` and `Demo:Allowed` are true (6.2, owner, 2026-12-14).
- A passkey session proves an address change only if its passkey was added in a passkey session (one that proves it), or
  is at least seven days old; otherwise the change needs the code to the address in use. The link back to the old address
  also removes every passkey added since the change was asked for (6.2, owner, 2026-12-14).
- A passkey session stays one: no renewal or security-stamp check turns it into a code session or changes what it was
  signed in as (2026-11-17).
- "Patvirtinti prieigos raktu" in place wherever an action needs a passkey session (speaking for an MP, a linked
  account's passkey) or a staff session: any passkey of the signed-in account, the staff passkey for staff; another
  account's passkey is refused (8.5.4, 2026-11-17).
- A sign-in never silently switches the account: signing in where another account is signed in ends that session and the
  page says "Prisijungėte kaip kitas dalyvis: {vardas}." (2026-11-17).

## 7. MP profiles

- The profile header links only the current faction and committees. All current memberships are listed under
  "Pareigos Seime" (7.3, 2026-11-24).
- The profile's recent votes show recorded choices by the MP. "Visi balsavimai" leads to the full mandate history
  (7.3, 2026-11-24).
- The full mandate history of an MP's votes is searchable and filterable by kind, day and the MP's ballot, and grows a part
  at a time as the history of votes does (7.3, 2026-12-04).
- "Balsavo kaip frakcija" counts only votes the MP took part in; an absence shows in the participation figure only
  (7.3, 2026-11-12).
- The mixed group is not a faction and has no position; its members, and MPs outside any faction at the time of a vote,
  have no "Balsavo kaip frakcija" figure for those votes (7.3, 2026-11-12).
- The scheduled Seimas import stays one recurring job with its freshness rules; beside it, manual jobs an administrator
  starts on the jobs dashboard, never on a schedule, force the MPs, the sittings, the votes or everything (MPs before
  votes); the scheduled job triggered when not due says so in the log and on its dashboard page (7.2, 2026-11-18).
- The seat map shows the MPs' real seats, copied by hand once from the Seimas's seating plan (a PDF without text) and
  again when a new plan is published; votes the plan does not cover keep the factions together (7.3, 2026-11-27: "lets
  try this out"). The refresh is a browser-agent skill plus a note on the moderators' page when the plan and the
  sitting MPs differ, not a server import (2026-11-27).
- A bill's number and title are one link in an MP's list of bills and in the follow list, as on a member's page
  (2026-11-17).
- The bills registered or changed in TAIS are imported periodically from `p2b.tais_docs`, the latest data in a readable
  form (7.2, 2026-11-25).
- The proposals made to bills are imported from data.gov.lt (dataset 2611) and shown on the bill's page with who made
  them: "we have to use what exists" rather than ask the Seimas Chancellery for more (7.2, 8.12.1, 2026-12-14). The
  designer's choices as built, for the owner to review: in "Kelias Seime", five newest first with "Rodyti daugiau";
  MPs matched by name and linked to their profiles; proposals from outside the Seimas named by the sending organisation;
  read every six hours. The MP's profile lists the bills the MP made proposals to, one row per bill, without a total or
  anything that ranks MPs (7.3, owner, 2026-12-15: "a plain list").
- Members support proposals to bills: support only, no opposing; a full-width section on the bill's page, closed at first with
  how many there are and how much support they have, then opened in place; the supported ones also in the summaries to MPs
  (8.33, 2026-12-22, 2026-12-23). No separate answer for "with this proposal I would ask to vote for": supporting a proposal
  while asking to vote against the bill says it (8.33.2, 2026-12-23).
- Beside each side's number, on the bill's page and in the summaries, how many of that side support a proposal: "iš jų 500
  palaiko pasiūlymą X" (8.33.2, 2026-12-23). The designer's choices as built, for the owner to review: the one proposal the
  side supports most, from 10 people; descriptions by the server's AI, without which a proposal has no button; the list
  "Pasiūlymai" under "Projektai".
- A proposal stays open for support until the bill's final vote unless it is surely settled and could not come back, and a settled one
  shows its state; the main committee's opinion on each is read from its conclusions and shown as an opinion (8.33.2, 8.32.3, 2026-12-23); a moderator can have the AI describe one proposal or all of a bill's, decided ones too, within the day's
  number, and the list of proposals has a search (8.33.3, 8.33.4, 2026-12-23). The AI describes proposals on
  bills marked "Aktualus" first (8.33.3, 2026-12-25). The designer's choice for the owner to review: the
  state comes only from the Seimas's own votes, so most settled proposals have none; one refused at Svarstymas counts as not
  settled, since a fifth of the MPs can have it voted on again at Priėmimas.
- Members are told what became of a proposal they supported: the main committee's opinion, a Seimas vote on it, how the bill ended
  (8.33.8, 2026-12-27). The designer's choices as built, for the owner to review: a switch of its own, on at first; a withdrawn
  proposal is told too; the email never says that the person supports the proposal; the last one repeats what was known before
  and says when the votes do not tell whether the proposal is in the bill.
- Followers of a bill are told by email that proposals to change it were registered (8.33.9, 2026-12-29). The designer's choices as
  built, for the owner to review: how many, never one email a proposal; at most one email a day about a bill under "Iš karto"; a switch of
  its own, on at first. They come to phones too (2026-12-29).
- Proposals take no comments of their own; an argument or a comment can mention several, also by typing "@", with who made each shown, and
  a proposal says how many texts mention it (8.33.7, 2026-12-23). The designer's choices for the owner to review: five a text at most; decided
  ones can be mentioned too; "@" writes the title as plain words, the link standing under the text; the line goes with an argument into the summaries to MPs.
- The acts the Seimas adopted are read from the Register of Legal Acts (data.gov.lt dataset 2613) and an adopted bill's
  page shows its act, TAR link and in-force date (7.2, 8.12.1, owner, 2026-12-16: "at least add the links to TAR, show
  the Įsigaliojimo data"). The designer's choices as built, for the owner to review: read through the data portal's API
  (api.dataportal.gov.lt, whose answers could be checked live while building; the same table as get.data.gov.lt's), every six hours; matched by the
  adoption day and the title, no act shown when that is not sure; shown as a fourth stage card "Įsigaliojimas" (owner's idea), the in-force
  state worked out from today's date; TAR's note on other days one click away; nothing in emails or lists yet.
- A moderator corrects a vote's classification (7.2, 2026-11-20: "build it"). The designer's choices as built: a moderator
  or an administrator in a staff-passkey session, on the vote's page from "Moderuoti", an icon beside "Dalintis" as on a bill's page
  (owner, 2026-12-30), with a required statement,
  audited (`vote.reclassified`, `vote.classification-reset`), undone by "Grąžinti taisyklių klasifikaciją"; only the kind
  and a stage result's stage are corrected (the existing codes), never the totals, ballots or wording; the correction is
  kept apart from the rules' result and wins on every read and every re-parse; a vote corrected into the adoption stage
  closes the record at the closing job's next run, and a record's closing vote is never corrected out of it (refused,
  `vote-classification.closing-vote`), since a record closed by the vote is never reopened; the vote's page says
  "Klasifikaciją pataisė moderatoriai" beside the stage, never who; nothing enters the moderators' queue.
- A vote on a group of items ("Klausimų grupė") is on every bill of the group: each bill shows the vote and its stage
  result wherever a bill's votes count (7.2, 2026-12-01). The designer's choices as built: one vote with one main bill
  and a row per bill in `vote_bill`; the lists by bill (the start page, the history) show a row per bill, the lists by
  vote (an MP's, a faction's, the split votes) one row with the main bill and the count of the others ("+3 projektai",
  owner 2026-12-01); the vote's page names them all.
- A public log of what the import received from lrs.lt (7.2, 2026-12-03: "a public activity log to see what was received
  from lrs.lt"). The designer's choices as built, for the owner to review: what each run changed in the site's data,
  noted with the change, not the raw answers; one Vilnius day per page at `/seimo-duomenys`; quiet runs folded into one
  line; the source line's time links to it. The owner added (2026-12-03): the scheduled tasks' inputs from e-seimas
  (agendas, descriptions, debate summaries) belong in it, and a link in the footer.

## 8.1 Life of an appeal

- A bill rejected by the Seimas or withdrawn by its initiators before its adoption stage closes with the reason, date
  and official source. The counts freeze and followers are told. A moderator can close the record with a statement or
  undo a wrong close. Use the official data when it confirms a decision (8.1 step 6, 2026-11-19).

## 8.2 Rules

- An argument may be written for either side, whatever the author's own; the author's side is only the preselected
  choice, and a person without a side may write too. Writing one needs no positions consent: it is the author's own
  deliberate publication, public with name and side, and withdrawable (2026-11-13).
- Arguments and "Man svarbu" marks per person per bill are runtime settings, 0 (no limit) at the start; a limit switched
  on later counts only shown or waiting arguments and removes nothing (5.6, 2026-11-13).
- An author can withdraw their own argument while the bill is open, not once it is closed (8.8, 2026-11-13).
- One length for every text members write for others to read: the runtime setting `Texts:MaxLength` (2 000, 0 = no limit,
  a technical ceiling of 20 000) for arguments, organisations' statements, MPs' responses, comments and "Apie mane",
  except texts a moderator reviews anyway; checked where each is written; long ones shown with "Rodyti daugiau"
  (5.6, 2026-11-16).
- "Man svarbu" may be given on an argument of either side, with or without a side of one's own, never on one's own
  argument (a merge drops such a mark), with the positions consent, within `Appeals:EndorsementsPerPerson`. A mark counts
  only while its giver asks for the argument's side; the figure, the order and the summaries use only counted marks;
  taking, changing or withdrawing a side deletes no mark; marks stay private (2026-11-18; own argument 2026-11-17).
- A mark moves nothing on the page until it is read again, and the pressed button keeps the focus (2026-11-17).
- The buttons that take a side are outlined, nothing filled before a choice; the chosen one gets the light tint and the other
  turns grey; taken back, the button keeps no fill from the focus or the pointer. The split bars, the small squares beside the sides and
  the bars in the MPs' emails are one light pair of colours, with a thin gap between the parts and no outline (8.16.3, 2026-12-28).
- An argument's and an organisation's bubble has one grey fill and the tail whichever side it takes; only its edge has the side's colour
  (8.16.3, 2026-12-28).
- An MP's response is highlighted by a light green bubble with ordinary text, not a dark green one (8.16.3, 2026-12-31).
- "Jūs prašote balsuoti už / prieš" and "Dar nenurodėte, ko prašote" are said in words only in a list's row without the side buttons (a
  bill voted on or finished) and in "Jūsų projektai"; where the buttons stand the pressed one says it. "Sekate" and the link to
  what is new stay in every row, "Sekate" in the line of the tags, where the mark "Aktualus" is one word (8.7, 8.12.1, 8.13.4, 2026-12-28).
- A changed consent text gets a new version and is asked again, even for one changed word (8.25.1, 2026-12-28).
- Pressing the side one has takes it back; there is no separate "Atsiimti" for sides (it stays for one's own argument and
  for "Sutinku") (8.7, 8.23.10, 2026-11-18). No line under a pressed side button explaining this; onboarding is to cover
  it (2026-11-19).

## 8.3 Moderation

- A moderator can restrict an account from writing, until a date or until lifted, with a statement emailed to the person;
  it is not public, touches no side, mark or count, and goes with the account; no hash of the address is kept. A full
  lock that stops sign-in was left for later (2026-11-13) and is built (2026-11-19, below).
- The administrator's end of an MP's link has its screen: the first section of "Paskyros", a list of the MPs whose profile is
  taken over with "Baigti ryšį" opening the statement field in place (8.5.2, 2026-11-19).
- A full lock that stops signing in is an administrator's action, never a moderator's, with a required statement and a fresh
  passkey confirmation (2026-11-19, "go ahead with the designer's recommendations"): sessions end, no sign-in works and the
  answers reveal nothing, the public profile is not shown and the follows send nothing, texts stay as they are; the person
  gets one email with the statement and how to write to the team, erasure being asked for by writing (a locked person cannot
  sign in to delete); unlocking likewise; a staff account with an active role and the administrator's own are not locked.
- Moderators can restore a hidden record or argument, with a statement, audited, the author told (2026-11-13).
- The sides taken on a hidden record are kept, to be looked at again (2026-11-13).
- A moderator's actions are one button for what the item needs most in its state and, outlined alike (2026-12-29), "Kiti veiksmai" opening the
  rest; a bill's grouped under "Aprašymas", "Seime" and "Suvestinės", "Paslėpti" set apart at the end; the same on every
  moderation screen (8.16.1, 2026-11-17).
- Each moderator's explanation is labelled by who reads it: the author by email ("Paaiškinimas autoriui"), everyone on a page
  ("Viešas paaiškinimas", with the page named under it), or staff only ("Paaiškinimas moderatoriams", "Mato tik moderatoriai
  ir administratoriai."); where nobody receives it as its author the refusal is "Parašykite paaiškinimą." (8.3, 2026-11-22).

## 8.4 Summaries to MPs

- The upcoming agenda is entered a day at a time from the e-seimas agenda documents, by the server or by staff; nothing
  reads the lrs.lt agenda pages (2026-12-28). An entered day creates the bills the site does not know (8.4, 2026-11-25).
- Sittings are dated from the agenda feed: a sitting the open data lists without a start time takes its day from its
  agenda's planned time, so the evening sitting's bills keep their day before lrs.lt sets the evening's start (8.4, 7.2,
  2026-12-01). The designer's choices as built: the actual start and the planned start are stored apart, and nothing
  that means a sitting was held reads the planned one; a day counts as approved only once a sitting of it started, and
  then holds the bills of all its sittings' latest agendas, recomputed on every import run; the agendas of the next
  `Seimas:UpcomingSittings` (4) sittings that have not started are read on every run; a day with a sitting dated by its
  agenda is a sitting day for the import's 15-minute runs.
- A bill on two sittings' agendas in one week is in the summary before the second vote too, though Monday's summary held it for
  the first (8.4; owner, 2026-12-27).
- The timing of a summary is changed by a moderator, on flags from people (2026-11-12). "Data neteisinga?" takes an
  optional "Tikroji data (jei žinote)", shown to the moderators (2026-11-17).
- A dry-run summary does not count as a summary sent (2026-11-13).
- Summaries carry no authors' names beside the arguments: the email, the public copy and the stored snapshot (8.7,
  2026-11-13).
- "Changed notably" for the weekly summary is the runtime setting `Digest:NotableChange`, default 10 % (5.6, 2026-11-13).
- Arguments in the email to MPs are shortened as on the page, with a link "Visas argumentas" to the public copy; the
  snapshot keeps the whole text (8.19.3, 2026-11-16).
- The smallest group of a side's participants supporting the MP's party for that number to be shown is the runtime
  setting `Digest:PartyGroupMinimum`, from 0 (no floor; an empty group is never shown) to 1 000, default 10; shown on
  `/metodika` and stated by the party form; the privacy notice points to the methodology page. A change applies to
  summaries made after it. The owner's reason: taking part is private and no list ties a side to a person, so a small
  group number reveals little from within the system (5.6, 6.3, 8.2, 2026-11-17). It does not change the analytics
  sample of 20 (8.26), organisations (no group numbers) or follower numbers (exact from 1).
- Each bill in a summary shows, beside the two most endorsed published arguments of a side, how many published arguments
  that side has ("Dažniausi argumentai už (iš 14):"), only when it has more than two. No total of "Man svarbu" marks:
  summing marks counts the same people more than once (8.4, 8.19.3, 2026-11-20).

## 8.5 MPs on the platform

- The MP's own account takes no part, and the forms it would be refused are not shown to it (8.5.4, 2026-11-17).
- The MP's own account represents no organisation: an action for one is refused to it (`mp.takes-no-part`), except leaving
  and closing, and it never comments in an organisation's name; the take-over ends its representative roles and is
  refused while it is an organisation's only representative (8.5.2, 8.5.4, 8.14.14; owner, 2026-12-14).
- `Registration:OfficialAddressesWithoutInvitation` is on for the trial site, as on the local stack; off by default
  elsewhere (8.5.1, 2026-11-19).
- Registering with an MP's official address is the take-over: the registration email carries the take-over link and its
  typeable code in place of the six-digit code, and the link signs the pending account in, completes the registration and
  takes the profile over on one page, without a second email (8.5.2, 2026-11-27).

## 8.7 The front page and the lists of the agenda

- The front page's head: a larger logo beside the title and the lead, the trial note under both; no paragraph on
  following and no "Organizacijos" block; following is explained at `/metodika#following` (8.16, 2026-11-16).
- The front page shows the next two sitting days and the last two voting days, five rows of each (8.11.1, 2026-11-18).
- An approved day says what the approval added and left out against the draft on the front page too, not only on the
  agenda page (8.11.1, 2026-12-01).
  The voting days are the last two the Seimas voted on a bill's stage, however long ago, not the last seven days, under
  the heading "Paskutiniai balsavimai" (8.7, 2026-11-26).
  No row of links ("Visi projektai", "Suvestinės Seimo nariams", "Seimo nariai") under its agenda (2026-11-19).
- The front page's planned days and voted days are two sheets, "Artimiausiu metu Seime" and "Paskutiniai balsavimai" (both
  h2), each with its long form's link beside the heading ("Visa darbotvarkė →", "Ankstesni balsavimai →"; on
  `/darbotvarke` "Ankstesni balsavimai →" beside the recent votes' heading too). A list's heading row stays at the top of
  the screen while its sheet scrolls past, at every width; from 54rem a day's date stays just under it. Lists of bills
  (the front page, `/darbotvarke`, `/projektai`, an MP's bills) show one number a side, without the count for accounts
  older than 30 days in brackets, and nothing under them: no note on the brackets, no hints ("Kas yra riba?", the
  majority) and no "not a representative poll" notice. That notice stays on the bill's page, the summaries (page and
  email), the statistics page and the methodology, and the counts for accounts older than 30 days (or confirmed persons, 6.6) on the bill's page,
  the summaries, the moderators' summary screen and the statistics (8.7, 8.11.1, 8.12.5, 8.16.5; owner, 2026-11-21).
- Those two sheets stand side by side on a wide screen, the planned days on the left, and one under the other on a
  narrow one (8.7; owner, 2026-12-29); so do the bill page's votes and summaries (8.12.1; owner, 2026-12-29).
- A day's rows go by activity (participants, published arguments and, since 2026-11-25, followers); equal activity
  (2026-12-01): voted by the Seimas that day first, then the place in the day's agenda (entered document, approved agenda,
  morning before evening), then stage (priėmimas, svarstymas, pateikimas; a combined stage as its furthest), then number. A member's own followed bills are not moved up for them ("Jūsų projektai" is their
  place) (8.11.1, 2026-11-18).
- A longer day grows by the one "show more" ("Rodoma N iš M · Rodyti daugiau", by the address), as every list does (8.16.4); M is the day's count (8.11.1, 2026-11-19).
- Every voted row says how the vote went in a neutral chip: the majority of those who voted ("Dauguma už", "Dauguma
  prieš", "Nėra daugumos"; a consensus "Pritarta bendru sutarimu"), never "Priimta" read from the numbers, which cannot
  see qualified majorities or the quorum (8.18, 2026-11-18).
- Where the vote's wording is shown, a majority chip that disagrees with its official outcome ("Pritarta",
  "Nepritarta", "Sprendimas nepriimtas") is not shown (8.18, 2026-12-03).
- An adoption vote the open data words "Sprendimas nepriimtas" counts as the adoption, at once and by the vote count, when
  71 or more MPs voted and more than half of them for; it does not wait for the act in TAR (7.2, 8.18, 2026-12-22).
- The votes stay the first signal of how a bill ended, and its e-seimas status confirms or corrects them: a rejection in a
  wording the site does not know closes the record, and an adoption the data words "Sprendimas nepriimtas" becomes one
  (7.2, "How a bill ended", 8.1, 2026-12-22).
- The agenda's rows are the front page's, one component: a coming bill's row offers "Prašau balsuoti" "Už" and "Prieš", written as on the bill's page (2026-12-29);
  a visitor's are sign-in links back to the bill's page; a member's parts are filled in the browser, so the served page
  holds nothing of anyone's own. "Jūsų projektai" and the greeting stay on the front page only (8.11.1, 2026-11-19).
- Fewer texts in the rows: the title is the way to the bill's details; no "Nurodyti, ko prašote →", "Ko prašo,
  argumentai →", "Argumentai ir pozicijos", or a line saying nobody took part (8.11.1, 2026-11-19, 2026-12-28).
- No "Dabar sekate šį projektą." after a first side in a row: the mark's "Sekate" lights up anyway (2026-11-19).
- On a sitting day a planned row shows the Seimas's result once the bill's stage is voted that day, as a voted row shows
  it ("Seimas", beside the participants and the sides to take, which stay while the record is
  open), so a sitting day can be followed on one list; the latest vote of the day when there were more, a vote on a group
  of items on each of its bills; the row's stage is then the stage voted on, not the planned one (8.7, 8.11.1, owner,
  2026-12-01). Every other row, the lists of bills included, shows the latest stage result with its stage named (8.7, 8.12.5,
  owner, 2026-12-29).
- In a row with sides to take each part has its own place on a computer: the Seimas's result under the title, the sides at the right
  with "Dalyviai" under them, the two bars at one height, so whose vote a bar is shows without reading the word and the row is
  short. The front page's two columns keep "Seimas" at the left and "Dalyviai" at the right too. No row names organisations: they
  were noise there, and are on the bill's page (8.7, owner, 2026-12-30).
- "Baigti" is ordered by the day the Seimas decided, and a rejected or withdrawn bill's row says "Atmestas" or "Atsiimtas" with
  the day: the Seimas often rejects by consensus on the committee's proposal, which is no stage vote (8.12.5, owner, 2026-12-29).
- Every moderators' list says "Rodoma 100 iš N" when cut (8.3, 2026-11-18).
- The lists' numbers (days shown, rows a day, page sizes) are the design's, not settings (2026-11-18).

## 8.10 Feedback

- Feedback from members: a balloon on every page (none on a phone, where the footer's link leads to the form; 2026-12-28) and `/atsiliepimai`; linked to the account only if the member allows a
  reply; staff list, note and reply; one notice a day to the team; kept 12 months (2026-11-13).

## 8.11 Reasons to come

- The site is worth visiting before anyone takes part: an agenda page and a front page built on it, following a bill or
  an MP with emails, an AI draft of the description for the moderator from pasted official text, a share line. No
  AI-written arguments (2026-11-13).
- The AI provider for the description draft is the Claude API (Anthropic, first-party), for the draft only, the model a
  setting; only the bill's number and title and the pasted official text are sent. Pre-screening of users' texts stays
  rule-based: those texts can hold personal data and the API has no EU-only processing (8.11.4, 2026-11-13).
- A moderator who writes a bill's description also saves it; no second moderator (8.11.3, 8.12.3, 2026-11-14).
- Every thing that can be followed (a bill, an MP, an organisation, a member with a public profile) shows how many follow
  it; who follows stays private from everyone, the followed party and staff included, and follows stay out of any
  combination with sides and invitations. Following is the predecessor of delegation (1.1): "let's have the following
  to be like a predecessor of delegating" (8.11.2, 2026-11-16).
- Finished followed bills are easy to unfollow without opening each: a group "Seimas baigė svarstyti" on the account's
  follows with "Nebesekti visų baigtų", a tag on a finished row of "Jūsų projektai" and "Nebesekti" on each of its rows (its only link stays the follows list), and a
  plain link in the final-vote and closed emails; no automatic unfollow and no unfollow token in emails (8.11.2,
  2026-12-05).
- The page header's follow line: the tags (and a bill's official title) and, apart from them, one compact line with "Sekti", "Sekėjai: n" and the hint "Kas yra
  sekimas?", on a bill's, an MP's and an organisation's page "Dalintis" too, an icon at the line's right end, on a bill's with a moderator's "Moderuoti", a shield, beside it: over the right column on a wide screen, and under the tags on a narrow one (2026-12-30); the same compact follow control on a bill's, an MP's, an organisation's and a member's page and for
  "Nebesekti" in the account's list (8.11.2, 8.16.3, 2026-11-18).
- What is new on followed bills (8.11.8): no server-side record of a visit on a page read; a statement or response edited
  after it was seen is new again, a restored argument or a withdrawn response is not; the member's own texts include their
  organisations' statements and comments and those of the MP they speak for; the counts stand only in "Jūsų projektai",
  the follow list and the member's marks in the timeline's rows; under "Rodyti tik neskaitytus" an empty side column is left
  empty; only the responses shown are marked; each part carries its own "neskait-" ("3 neskaityti argumentai · 5 neskaityti
  komentarai"), statements reading "organizacijos pozicija" (2026-11-17; the timeline's rows 2026-11-19).
- "Jūsų projektai" has no share line; the bill's page keeps it (8.11.5, 2026-11-19).
- A bill's link can be shared from its page without taking a side first (8.11.5, 2026-12-29); the other pages about one thing have
  the same icon, "Dalintis", at one small distance right above the page's first part, and the lists of bills and votes, shared as they are filtered, with a picture of their own, have it beside their name; "Mano" has none (8.11.5, 8.22.5, 2027-01-02). A signed-in member's shared link carries their
  invitation code, a visitor's is the plain address (8.11.5, 2027-01-01).

## 8.12 One object: every bill is open

- No record has an initiator: the column `bill_record.initiator_user_id` and the description source `initiator` are gone
  (8.12.4, 8.13, 2026-11-19).

- The bill and the appeal are one object: every active bill is open on its own page, nobody starts or approves an appeal,
  and moderation acts afterwards. The list is "Projektai" at `/projektai` (2026-11-14).
- One threshold for all bills, with a moderator's override; objections reach moderators by email, not through the
  product (8.12.2, 2026-11-14).
- Hiding a record closes taking part on the bill; a bill once sent stays eligible (2026-11-14).
- A bill's row in every list is short: the readable title alone, both sides, the number of arguments (also when nobody has a side, 2026-12-29) and the bar on one line and
  the buttons; how many took part, the threshold and the summary's day are on the bill's page (8.7, 8.12.2, 8.12.5,
  2026-12-28). The bill's page names a bill reached only through an
  earlier summary sent, its participants now under the threshold: "Projektas jau buvo suvestinėje Seimo nariams –
  balsuoti prašo {n} dalyvių." (8.12.2, 2026-11-21).
- Arguments are moderated on the bill's page too, with the queue's actions (8.12.3, 2026-11-14).
- Moderators have no section on a bill's page: the actions on the description stand beside it, the others in "Moderuoti" in the
  line under the title, and their forms open in a dialog (8.12.3, 2026-12-29); nor on a vote's page, where all of them are in the same icon (7.2, 2026-12-30).
- A bill's page says who initiated the bill (7.2, 8.12.1, 2027-01-02).
- A bill's page lists the bills the Seimas considers together with it, found only in the Seimas's own grouping (the
  agenda's sub-items of one item and votes on a group of items); alternatives are not linked by hand (7.2, 8.12.1,
  2026-12-07).
- "Baigti" can be ordered by activity too, and "Pasiūlymai" has "Mano" and "Komitetas" as the lists of bills do; "Artimiausi" stays without a search,
  being short, and each list keeps the first order that suits it (8.12.5, 8.33.4, 2026-12-29).
- "Mano" is a member's third choice in the switch over the bills, the proposals, the agenda and the votes, "Aktualūs · Mano · Visi", not a
  box under "Filtrai" (8.12.5, 2026-12-22). It combines (`mano=taip`) with the search, filters and order in the same rows,
  and is rendered by the server for the member: with the menu (8.21) the one exception to the same served page for every member
  (8.12.5, 8.16.1, 2026-12-04), with the number beside "Mano", which shows in every part (2026-12-30); the lists of votes have "Komitetas" too (8.18), the MPs' and the organisations'
  lists have a box "Tik mano" (7, 8.14.14), and the statistics' closed bills "Komitetas" (8.26). Applying a list's filters keeps the
  reader's place, and the filters beyond the search fold under "Filtrai", closed until one is set (8.12.5, 8.18, 2026-12-04).
  One layout for every list's form (2026-12-05): the search with "Ieškoti" as a magnifier at its end; beside it "Filtrai" with the closed control "Rikiuoti" (2026-12-28) or, on an MP's and a
  vote's ballots, "Pagal balsą" in the same look (2026-12-30) on the same line, acting on press, the rows of these
  dropdowns drawn as a menu's, not as links (2026-12-30); the panel with its own "Rodyti" (8.18 "A list's filter form", 8.26).
- The views of "Projektai" are tabs on the list's white sheet, and "Aktualūs · Mano · Visi" a white tab at its other end that opens downwards, not a second row of
  tabs, which would show two chosen at once; on a phone it is a row of buttons under the views. The search is a short field, not the sheet's width, and what
  "Aktualūs" and "Mano" are is behind the page's "i" (8.12.5, 8.18, 8.21, 2026-12-29).
- `/projektai` orders by activity (the default; a plain sum of participants, published arguments and, since
  2026-11-25, followers, which also picks the front page's cards), by planned date, or by the latest activity: the last side, argument, comment, organisation's
  statement or MP's response, each row then showing "Paskutinė veikla …"; nothing per person is kept; the same side
  again, a restored argument and a statement or response on a bill without a record are no activity (8.12.5,
  2026-11-14 and 2026-11-17).
- The bill's page (8.12.1): MPs' responses, then organisations' statements (each only when there is something to show, or a form
  for who may write), then the arguments, always, at the page's full width below the two columns (8.5.6, 8.14.3, 2026-11-17).
- The voting stands beside the description, alone in the right column, and once more right under the two columns, on a phone under "Kelias Seime", before what was
  said in the sittings and the proposals, so a voting is in view all the way down (2026-12-30). On a wide screen it stays in view while the left column goes on, which is why the stages
  are in the left one (2026-12-29); that second voting stays at the top once scrolled there, on a phone as one slim line with
  "Ko prašote?" and the two buttons, and no list's heading stays on this page (8.16.5, 2026-12-29); the speeches and the
  proposals have the page's full width, closed and opened (2026-12-30), and on a phone stand after the arguments (2026-12-31). The Seimas's latest result stands under the participants' numbers, without a switch; the
  seat map is on the vote's page, one link away. How far the bill is from the summaries is one sentence, with no ruler. What was
  said in the sittings stands under the description; the summaries after the votes. The official title is one press away
  (8.12.1, 8.12.2, 8.13.1, 8.29.5, owner, 2026-12-28).
- A vote's page puts the votes first: the bill's description is one press away, and the seat map stands right under the numbers,
  before what was said in the sitting, then the factions and the MPs' votes. The link to it says "Kaip balsavo Seimas", short enough for one line on a phone
  (8.18, 8.29.3, 8.12.1, owner, 2026-12-29). On a wide screen there are two equal columns: what was voted on and the
  result with its seat map at the left, the positions of the factions and of the MPs at the right; the speeches have the page's width under them, and nothing stays in view while the page scrolls (8.16.5, 8.17, 8.18, owner, 2026-12-30). What the Seimas decided is
  the first section's heading, in a sentence for the common wordings (8.18, owner, 2026-12-30). On a phone the speeches are closed until asked for, as on the bill's page; on a wide screen, where they are last, they stay open; their columns show no "Už" and "Prieš" over them (8.29.3, owner, 2026-12-30). The day of the vote is the first line of the first section, always in view (8.18, owner, 2026-12-30).
- After a side is taken two quiet links offer an argument and an invitation; the line "Jūs prašote …" is not shown (8.12.1, 8.11.5,
  owner, 2026-12-28).
- A press on a side button before the page's script part has started is kept and completed, not lost (8.12.1, owner, 2026-12-28).
- The header reads "Projektai / Įstatymo projektas XVP-0412" with no label line of its own; it stands 16px above the
  page's first part on a bill's page, an MP's profile and an organisation's page (2026-11-17, 2026-11-18).
- On a phone "Kelias Seime" stands right after the voting (and a closed bill's decision), before what was said in the sittings and
  the proposals; the bills considered together with this one are closed at first, their line saying how many (8.12.1, 2026-12-28).
- In "Kelias Seime", under the stages and their planned date one small line with "Iš kur ši data?"
  and the agenda link, then "Data neteisinga?" (8.4, 2026-11-18).
- The e-seimas link stands once, in "Apie ką projektas"; a page without that part keeps "Projektas e. Seime" under the
  stages (2026-11-18).
- "Tai nėra reprezentatyvi apklausa …" stands in the voting sheet under the counts and side buttons on every width (2026-11-18).
- The side buttons do not look greyed out while the page's script starts: full colour, and a press is kept until it can be
  completed (8.12.1, 2026-11-18, 2026-12-28).
- The arguments a page at a time: each side's first two, then more under each side by the one "show more"; a linked
  argument and the one just published stand first in their side (8.16.4, 2026-11-19).
- Back to a bill's page keeps the reader's place, with nothing stored in the browser (8.15, 8.22.1, 2026-11-17).

## 8.13 The description and the AI summary

- A bill's AI summary may be shown on its page without a person reading it first, labelled as not reviewed by people
  (2026-11-14).
- The summary job has its own public prompt; the bill's page shows moderators the reports about the
  description beside it; a moderator may record the official text's address for a description they write or correct (2026-11-14).
- A bill may carry a readable title, made and moderated with its description (8.13.1). Every list shows it as the link, alone, without the
  official title (2026-12-28, 2026-12-30), the tags keeping their line above (the number beside the
  title was tried and dropped: it fits only where the number is the row's one tag); an `ai` title is shown on the site too;
  summaries to MPs lead with it, the official title in small print under it (2026-12-30), and so does an MP's own list
  (8.5.7; 2026-12-31). Searches of bills match it, not the description (2026-11-24). Off the site
  (link previews; members' emails name the bill by it) the readable title and the description go whatever their source, an `ai` one
  included, the bill's page and a vote's page alike, except while a report about the description is open; no
  description goes into the summaries to MPs until it is discussed with them (2026-11-26).
- The description form fills "Oficialaus teksto adresas" with the bill's e-seimas address on a bill without a
  description; every link to lrs.lt opens in a new tab. Moderators find the bills that most want a description in
  "Projektai be aprašymo" (8.3): only bills with a participant, an argument or a follower, the most attention first.
  Organisations do not write descriptions (8.14.7): their view goes in their statement (2026-11-25).
- Members ask for a missing description with "Prašau aprašymo" on any bill without one, finished bills included: once
  per member, no text (members do not suggest descriptions, 8.12.4), only the count shown; the asked bills lead
  "Projektai be aprašymo", the most asks first, and a person's description clears the asks (8.13.2, 2026-11-27).
- The moderators' queue is one page of tabs, each list loaded when opened, the tab in the address: work tabs with a
  neutral count chip only when something waits, then, set apart, "Be aprašymo", "Paslėpti" and "Apribojimai" with
  muted counts; the page never opens on those. Each list keeps its cut at a hundred, no paging (8.3, 2026-11-25).
- A moderator's statement on a description (writing, correcting, removing, and a confirmation's optional one) is public:
  shown under its entry in "Aprašymo keitimų istorija", where it says what was read and what was left out on purpose. It
  is the one field, relabelled "Viešas paaiškinimas", not a second one beside a staff note. A change of the address
  alone and a confirmation each get an entry of their own (8.3, 8.13, 2026-11-25).
- The AI fills that statement too, in the draft and the summary job, and names the document its description rests on:
  the explanatory note when it alone is enough, otherwise the bill's text, whose address becomes "Oficialaus teksto
  adresas"; pasted text keeps working beside it (8.11.4, 8.13, 2026-11-25).
- The bills' official texts are read from e-seimas on the server, in the worker (the summary job) and on the web (a
  moderator's draft without pasted text), so the methodology says AI summaries are made once the provider and e-seimas
  are both set (8.13, 2026-12-21).
- When the explanatory note and the bill's text are not enough for the AI to say what a bill changes, the server also reads the
  bill's comparison version and asks once more (8.13, 2026-12-30); so it does when the AI described the bill but says it lacked that
  version (2026-12-31).
- A description also says why the bill is proposed, as its explanatory note states it: the reason, the aim, and money or negative
  consequences only where the note names them; a version without a note takes the one of the version before it (8.13, 2027-01-02).
- The links beside a description are named by what they open: "Aiškinamasis raštas" and "Projekto tekstas"; a description made from
  a document the site does not recognise keeps the general "Oficialus tekstas, iš kurio parengta" (8.13, 2026-12-30).
  A description is also checked as soon as the bill has a newer version, not only after Svarstymas and publication (8.13.3), and
  its label, days and links stand on a line each (8.13; both 2026-12-30).
- An AI agent writing a description in a moderator's form ticks a box hidden from sight for agents only; the text is
  then `ai`, "Sukurta DI · žmonių neperžiūrėta", until a person confirms or corrects it (8.13, 2026-11-25).
- A description may be up to 3 000 characters, not 1 500 (8.13, 2026-11-25).
- A description is checked again after Svarstymas and after its adopted law is published in TAR, and corrected in place
  (only what is wrong; "Patikrinta, netikslumų nėra" when nothing is), not answered with a separate "what was adopted"
  note; moderators' list "Tikrintini aprašymai", worked by the PC's daily run (8.13.3, 2026-12-16). The check against the
  law counts from when the site first read the published act, not from its publication day alone (8.13.3, 2026-12-22).
- "Projektai be aprašymo" holds only bills without any description and is the summary job's queue: a bill that comes onto it
  is described within minutes, asked ones first, finished ones too, within the same daily number. AI texts nobody has read
  are on "Tikrintini aprašymai", after the ones that may be out of date, each row with its reason (8.3, 8.13, 8.13.3,
  2026-12-22).
- The server's AI checks the descriptions that may be out of date against the newest bill text or the published law: it
  marks an accurate one checked and corrects only the wrong places of an AI text. In a text a person wrote or edited it
  shows moderators what looks wrong and changes nothing. It has a daily limit of its own. Reading an AI text nobody has
  read stays a person's work (8.13.3, 2026-12-22).
- The AI also flags the bills many people are likely to care about. Every list with that filter, the active and the
  finished bills, the agenda, the votes and an MP's votes, opens with only them and shows a clear way to see all
  (8.13.4, 8.12.5, 8.11.1, 8.18, 2026-12-22).
- Bills get free tags from the AI, no fixed list of topics (the 2011 to 2020 site's fixed list did not fit every entry); "#" finds them in the search and they decide which bills are alike;
  members do not tag, moderators rename and merge (8.13.5, 2027-01-01). The bill's page lists up to five similar open bills, in half the width, and every public list of bills and votes shows the tags on the line of the number, cut to that line with "…", as do the entries of "Veikla"; on "Svarstomi" the planned day is not among them (2027-01-02);
  one shared wide tag is enough for a bill to be offered as similar there, with every shared tag named and the most alike first (8.35.5, 2027-01-02). A member can mark one as not relevant, for themselves alone (2027-01-02).
- Follower numbers may order lists of bills and be counted into their order; the rule against ranking by followers
  stays for MPs, members and organisations, at whom it was aimed. A bill's row still shows no follower number (8.11.2,
  2026-11-25).
- Every search of bills runs in PostgreSQL: a word is found by its stem (`lithuanian` configuration) or inside the
  text with case and Lithuanian letters ignored; the Appeals module keeps its own copy of the bill catalogue for it
  (`appeals.bill_card`), refreshed from the Parliament module after every import; the search returns the matching
  bills, and the lists keep their own order (2026-11-24).

## 8.14 Organisations

- Organisations get a voice on a bill, not control of it: a profile, one statement per bill, a line in the summary to
  MPs, their own goal and invitation link; no threshold, timing, description or data about people (2026-11-14).
- Anyone may register an organisation; there is no list of who qualifies and nobody approves it beforehand (8.14.2,
  2026-11-14).
- Moderators cannot refuse a registration; they can block an organisation or keep it out of summaries (8.14.9,
  2026-11-14).
- The stance "remarks without a side" is offered (8.14.3, 2026-11-14).
- The goal counts the organisation's own side (8.14.5, 2026-11-14).
- Organisations appear on the site first; the line in the summaries to MPs comes later, by its own decision (8.14.4,
  2026-11-14). That decision: build the line in summaries and "keep out of summaries", as 8.14.4 and 8.14.9 design them;
  the automatic check of an organisation's website is not built, since moderators look at the website themselves
  (8.14.4, 8.14.9, 2026-11-20).
- Whether a person may delegate to an organisation is a later question; nothing here assumes or prevents it (2026-11-14).
- Confirmation is by email domain, or by a moderator for organisations without one; moderators look at the website
  themselves, with no automatic check of the name (8.14.2, 8.14.9, 2026-11-14).
- On a day with few registrations an administrator could match a new account to an organisation's code by its
  registration date; the owner judged the gap too small to change (8.14.6, 2026-11-14).
- A new name removes an organisation's confirmation, by domain or by a moderator; a new website removes a moderator's
  confirmation too, and one by domain unless the new host is the confirmed domain. A summary names an organisation only
  once a moderator has looked at it since it last came into the queue (its `seen_at`, emptied by a new name or website)
  (8.14.2, 8.14.4, 8.14.14, 8.4; owner, 2026-12-14).
- A moderator acts on a statement from its "⋯" on the bill's page, as on a member's argument; the statements to look at
  are listed only on the "Moderavimas" page, not with the bill, and so are members' arguments (8.12.3, 8.14.14; owner,
  2026-12-29).

## 8.15 Explanatory text and wording

- Dates typed into a form are a text field in the form `yyyy-MM-dd`; dates shown as numbers are `yyyy-MM-dd` (with
  `HH:mm`, Vilnius time); dates written in words in sentences stay as they are (2026-11-13).
- Every typed date field has a small calendar button beside it that opens the browser's own date picker and writes the
  picked day back into the text field as `yyyy-MM-dd`; typing stays as it was, the field itself is never `type="date"`,
  and there is no calendar of our own and no library; the placeholder shows the form and no hint line stands under the field (2026-11-23).

## 8.16 Surfaces

- "Pranešti", "Atsiimti", "Moderuoti" and a confirmation open directly under the action row, above an open discussion;
  the author's name stands above an argument's text, as above statements, responses and comments (8.16.1, 2026-11-17).
- "Man svarbu" and "Sutinku" are toggles of one look: a neutral button, the icon filled in the brand's green while
  marked; a visitor's "Man svarbu" is a sign-in link back to the bill (8.16.1, 8.23.10, 2026-11-17).
- Every public version history (a bill's description, organisations' statements, MPs' responses, the introduction
  letter) lists the newest first and shows each version against the one before it, word by word, with the text before
  each change whole under "Rodyti tekstą prieš pakeitimą"; an organisation's names and websites stay "A → B" (8.16.2,
  2026-11-18).
- "Už" is the links' green and "prieš" a red of the same lightness and strength, wherever a side is a colour; the
  threshold's bar is the same green, lighter; the menu's chosen item is underlined in it (8.16.3, 2026-11-18).
- No corner cut on any button, filled or outlined, nor on the front page's step numbers; it stays on the page's main
  sheet and the portraits (8.16.3, 2026-11-18).
- The dark theme uses brighter versions of the side colours, with white words, meeting 3:1 against the dark sheet and
  ground (8.16.3, 2026-11-18).
- The bubbles are straight boxes with a small radius and a tail pointing up to the author's name, the line right above
  every bubble; a bubble with no name above it has no tail (8.16.3, 2026-11-18).
- One "show more" under every long list: "Rodoma N iš M" where the total is known and a text link to the grown page, on
  one line; without script the link, in an island the next page in place, the focus on the first item added (8.16.4,
  2026-11-19).
- The first page of every list stays small and each press brings a larger page: a list of rows adds 50 (the agenda's
  and the front page's days, `/projektai`, the history of votes, a vote's ballots, an MP's votes, a member's texts,
  `/statistika`'s bills), a list of members' long texts adds 20 (arguments, comments, MPs' responses); the caps on a
  page stay (8.16.4, 2026-11-19).
- Every public list's heading row stays at the top of the screen while its sheet scrolls past ("Jūsų projektai", the
  MPs' list, a vote's ballots, a profile's lists and the rest), except on a bill's page (2026-12-29). On a list page whose list's sheet has no heading of its
  own (an MP's votes and bills, `/organizacijos`) the page's title stays instead
  (8.16.5; owner, 2026-11-21); the menu's five lists have a heading that scrolls away (2026-12-28). The statistics' comparison keeps its heading, shortened to "„Už“ dalis: Seimas ir Lietuva
  2.0 dalyviai", in view the same way, on the ground above its filters and sheet (8.16.5, 8.26; owner, 2026-11-21).
- `/projektai`'s "Planuojami per 14 dienų" is a box under the search form's "Filtrai", applied with the form, not a link on a
  line of its own; no date range filter, since planned dates reach about two weeks ahead (8.12.5; owner, 2026-11-21).

- A part read in the browser after the page is there shows a preloader in its place until it comes: "Jūsų projektai" and
  every other such part (8.16.7; owner, 2026-12-26).

## 8.19 Sending the summaries

- A weekly or before-vote summary is prepared `Digest:ReviewHours` (24) before it goes: its bills and arguments are fixed
  then, its numbers read when it goes; the arguments are the most endorsed published ones, seen by a moderator or not
  (8.19.2, 2026-11-17).
- Hiding an argument during review brings the next of its side in, marked "Įtrauktas vietoj paslėpto"; a bill held
  during review drops out (8.19.2, 2026-11-17).
- No approval is needed: if nobody acts the summary goes at its time; "Patvirtinti" marks it reviewed and "Nesiųsti"
  declines it with a public statement; `Digest:Sending` is `off` or `automatic`. Moderators and administrators are told by
  email at preparation and by a box on every page until it is approved, declined or gone (8.19.2, 2026-11-17).
- Every office member of a linked MP gets a copy of each summary that goes for that MP, at their own address, with their
  own frequency (default on), delivery row and weekly ceiling; the suppression list applies; ending the office link ends
  the copies; never public. The MP's own account has no copies (8.19.3, 2026-11-17).
- A summary is decided once, at its preparation time: with nothing qualifying then it is recorded dropped, and a bill
  that qualifies later waits for the next summary, so no summary goes without its review time (8.19.2; owner,
  2026-12-14).
- A refusal with 5.1.7 or 5.1.8 is about our sender's address: the stream pauses and nobody is suppressed (8.19.6; owner,
  2026-12-14).
- Five mailbox refusals in a row on the MP stream pause it for an hour; the fifth and later suppress nobody until a send
  succeeds, the first four stay suppressed (8.19.6; owner, 2026-12-14).

## 8.20 MPs' answers and known browsers

- The followers' email about MPs' answers follows the member's rhythm: with "Iš karto", within minutes, at the follow
  job's runs (8.20.1, 8.24, 2026-11-16).

## 8.21 Navigation

- The account area is four screens, `/paskyra` ("Profilis": the name, "Apie mane", "Viešas profilis", party support, the MP part, the
  invitation code), `/paskyra/pranesimai` (what to be told, by email and on a phone, and how often, 2026-12-31), `/paskyra/organizacijos` (in place of "Dalyvavimas", 2026-12-31) and `/paskyra/saugumas`, with the row of parts as navigation; `/sveiki` is
  gone, with no redirect (2026-11-16).
- What a member follows is not an account screen: it is a view of the page "Veikla" (8.35), which is a signed-in member's first menu item on a computer and in the phone's bar (2027-01-01).
- The menu has one level: "Projektai" (its views "Artimiausi", "Svarstomi", "Pasiūlymai", "Baigti"), "Balsavimai", "Seimo nariai",
  "Suvestinės", "Statistika"; on a phone the first three and "Daugiau" stand in a bar at the bottom of the screen, all of "Daugiau" in one look (8.21, 2026-12-28).
- The account item in the menu is the person's own name, a drawn person in a narrow window; it holds the four account screens and, by name, the organisations the person represents (2026-12-31); the screens are also tabs in one row on their pages, by their first words on a
  phone; the staff screens are an item of their own, "Moderavimas", shown only in a staff session, and so is an MP's and their office's list, "Kreipimaisi". The server renders all of it whole, so
  the page says whether a session is staff's or an MP's and names the person and their organisations to themself. Each account screen is one sheet with lines
  between its parts, and the page one is on is marked in the menus as in a list's dropdown (8.21, 2026-12-31).
- What is proposed to change a bill is "pasiūlymas" everywhere: the view "Pasiūlymai", the bill's page, the votes ("Balsuota dėl
  pasiūlymo"); "pataisa" stays only in an official title and in the Seimas's own wording of a vote (8.33, 2026-12-28).
- Not done, both looked into on 2026-12-28: an official title shortened by a rule in the lists (of 190 bills without a readable
  title 74 shared their short title with another and a few named the wrong law, so the readable title written from the description
  stays the way), and a line "Rodomi 116 …" beside the switch, which already says both numbers (8.12.5, 8.13.1).
- Each list is headed by its own name, with what it is behind an "i" (8.21, 2026-12-28).
- The footer, on every page, repeats the menu's sections in the menu's order and words, as plain links (8.7,
  2026-11-19).

## 8.22 Terms and storage

- The terms and the privacy notice are kept correct as drafts by us as the site changes; the lawyer reads them once,
  before going live, not per change (2026-11-16).
- The terms stay at version 2026-11-17 until the launch although their text changes (8.22.2, 2026-11-17).
- Withdrawing a consent works behind changed terms: switching the public profile off and withdrawing the positions and
  the party support consents; nothing else is exempt (8.22.2, 2026-11-17).

## 8.23 Comments

- Members comment in public under an argument, an organisation's statement and an MP's response: one implementation for
  the three kinds, with a runtime switch per kind, each on at the start; `Comments:OnResponses` may be switched off when
  going live, decided again before real MPs are on the site (2026-11-16).
- No moderation beforehand: nothing in the moderators' list unless reported; every comment can be reported; a moderator
  moderates a comment on the bill's page too (2026-11-16).
- Pre-screening refuses a comment only for an email address, a Lithuanian phone number (trunk prefix `0` or the old `8`)
  or a personal code; a link is allowed and shown as a link, with no link cards (8.23.3, 2026-11-16; phone 2026-11-17).
- The part is "Komentarai (n)", an item a *komentaras*, one level with no replies to replies, oldest first, never by
  popularity; the discussion follows its target (withdrawn goes, hidden hides, read-only on a closed bill); hiding with a
  statement as for arguments; switched off, no new comments and the written ones stay readable; a merged argument's
  comments are deleted; no ceiling per person per text by default (`Comments:PerPersonPerTarget` 0) (2026-11-16).
- An argument's author gets at most one email a day about comments, with a switch; no email about comments to
  organisations or MPs (2026-11-16).
- A representative under their own organisation's statement speaks as the organisation; under an MP's response the MP's
  account or an office member comments only as the MP, in a passkey session, marked "Seimo narys arba jo biuras"
  (2026-11-16).
- "Sutinku" beside every comment only shows support; it is public with the names of those who agreed, a deliberate
  publication needing no positions consent; one per person per comment, not on one's own, "Atsiimti" while open; it keeps
  its word in both states, and "Sutinka: A, B ir dar 5" opens the full list (8.23.10, 2026-11-16; look 2026-11-17).
- A comment reads quieter than its target: the interface font at body size in a smaller bubble; one small line under it
  with the time and "Sutinka: …", which names only members with a display name and counts the rest ("Sutinkančių: n"
  when none has one); "Sutinku · n" carries the number; "Komentuoti" is the compact button on the thread's rule
  (8.23.6, 8.23.10, 2026-11-30).
- "Parašyti argumentą" is an outlined button (as "Komentuoti", larger) right after the arguments' heading, its form opening there; "Kas yra „Man
  svarbu“?" stands under both columns, after the buttons it explains; "Man svarbu" and "Sutinku" have no ground of their
  own in the row (8.12.1, 8.16.1, 2026-11-30).
- An opened "Komentarai" stays in its side's column and nothing else moves; the word "Komentarai" shows at desktop widths,
  closed and open alike (8.16.1, 8.23.6, 2026-11-17).

- A comment in an organisation's name stays when its writer's account is deleted, unless the deletion closes the
  organisation (its last representative): closing withdraws its statements and their comments with them (8.23.7,
  2026-11-19).

## 8.24 Email rhythm

- Every member chooses how often their emails come; "Iš karto" is the default and means within minutes, one email per
  person per run gathering everything of that run; the weekly choice is "Kartą per savaitę ir artėjant balsavimui"; a
  planned event whose sitting comes before the person's next gathered email is sent at once, alone, for the daily choice
  too (2026-11-16).
- One press of the stop link turns every email switch off, whichever email it came from; the follows, the follower
  numbers and the chosen rhythm stay, and switches turned on again undo it. No confirmation email after a stop, nothing
  audited when every switch was already off. The page names nobody and answers the same for any token; the link does not
  expire and has no "new link" (8.24.1, 2026-11-17).
- Every email of the rhythm ends with its reason (one sentence, no link), "Keisti laiškų dažnį arba atsisakyti laiškų"
  and the privacy line, in the footer; the `List-Unsubscribe` headers are unchanged (8.24.1, 2026-11-17).
- New arguments on followed bills cause no email; an email that goes anyway says how many there are (8.24.2, 2026-12-29). The
  designer's choices as built, for the owner to review: no switch of their own; at most ten bills, those with the most first; counted from
  the last visit to the bill's page that left nothing unseen, without those seen, each argument in one email.
- In a member's email a line "text: https://…" is the text as a link, the address not printed under it; every link in
  the footer, the MP footer's included, is the footer's grey and underlined (8.11.2, 2026-11-17).

## 8.25 Public profiles

- A member may say publicly who they are; a public profile exists only for a member who switches "Viešas profilis" on
  (8.25.1, 2026-11-16).
- The one switch "Viešas profilis" is the consent (`public-profile`) and covers the page, its indexing, being followed and
  the shown number of followers; who follows stays private, the person included (2026-11-16).
- Hovering a name opens a card, pressing it goes to the person's page; members may follow ordinary persons, only with
  their consent (the switch above) (2026-11-16).
- A member's public address carries the name: `/nariai/{name-slug}-{id}`, the id deciding, any other name part
  redirecting permanently to the current address (8.25.2, 2026-11-16).
- "Apie mane" has no length of its own (the one cap of 8.2) and allows links and a person's own email address and phone
  number; someone else's are left to reports (8.25.3, 2026-11-16).
- A writing restriction blocks writing or changing "Apie mane"; a restricted member may still clear it and switch the
  profile off (8.25.3, 2026-11-17).
- The supported party is shown on the public profile by its own box "Rodyti viešame profilyje" and consent
  `party-public`, only while the profile is public; withdrawn at once with the box, the party or the profile, and not
  given back by switching the profile on again; nothing for an MP's account (8.25.9, 2026-11-17).
- Members have no uploaded picture (a face beside political texts, moderation load, storage and parsing risk, drift
  towards a social network); a member with a public profile has a round badge with their initials beside the name that
  leads to the profile, in one of eight neutral colours chosen from the profile's public id (8.25.4, 2026-11-19).

## 8.26 Analytics

- The page is built without delegation: the figures, the Seimas beside the members on closed bills, faction unity and
  the member's own comparison; showing how many MPs took over their profile and setting factions side by side are
  allowed (8.26.1, 2026-11-16).
- "Kas Seime balsuoja taip, kaip prašote jūs" lists MPs in order of agreement for the member who asks, seen by nobody
  else: the one exception to "no ranking or comparison of MPs by any number" (7.3, 8.26.4, 2026-11-16). Under 20 common
  votes the order is by agreement too, after those with 20 or more (8.26.4, 2026-12-31).
- The Seimas's majority is the majority of those who voted; a consensus counts as "for" (8.26.2, 2026-11-16).
- One fixed sample of 20 for every number on the page, not a setting; below it counts, "maža imtis" and no share, faction
  unity included (8.26.2, 2026-11-16).
- Kept copies: the public numbers for an hour, one copy for everyone per filter; the member's comparison made the first
  time their page asks and kept in server memory until they sign out or stop using it (8.26.6, 2026-11-16).
- The closed bills of the period are compared in one dot plot drawn by the server, with "Rodyti lentelę"; every bill is
  named by number and title, as a link; the plot fits the screen's width and never scrolls; the table also shows the
  difference and the "Daugumos sutapo" / "Daugumos skyrėsi" chip (8.26.1, 2026-11-19).
- Filters for that list: days of the closing vote ("nuo", "iki"), the search by title or number, the result, the
  Seimas's majority, and the order (newest closing vote, largest difference, most positions); no stage filter; the
  accounts filter combines with them; the filters' form is closed at first and open whenever a field is set
  (2026-11-18, 2026-11-19).
- The trial shows invented members' activity on the real Seimas data: sides, arguments, comments, organisations, sides
  on bills the Seimas finished and past summaries as dry runs, never a description or an MP's response, only where every
  email is caught, never on a bill a real account took part on, with a notice on every page (8.26.5, 2026-11-26).

## 8.27 Usage statistics

- The site counts its own use: visitors by IP address and browser, members by account, by day, month and year, with
  pages and referring sites; no cookie, no script, no third party, no banner; salts kept until the period ends;
  approximate numbers are enough. Members are counted by year as well, though the year's sketch lets anyone holding the
  whole database list the accounts active that year until it ends (8.27.2, 2026-11-16).

## 8.28 Getting started

- No guided tour: the menu says what its pages are, the front page tells a member who has not taken a side yet how to
  start, and the methodology page lists where everything is ("Kur ką rasti"); nothing is stored to show or hide any of
  it (8.28.1, 8.28.2, 8.28.4, 2026-11-19).
- The start shows its full steps on a wide screen and one line a step on a phone, the short form under 54rem (8.28.3,
  2026-11-19).
- The start does not say that a person's side is shown to nobody: "it's everywhere anyway" (8.28.3, 2026-11-19).
- A new member's front page is titled "Sveiki prisijungę"; the served title is "Sveiki", completed in the browser
  (8.28.3, 2026-11-19).
- The start has a fourth step, that MPs learn of it through the summaries: "that is the whole purpose for doing
  anything"; the short step 4 leaves the trial's sentence to the note at the page's foot (8.28.3, 2026-11-19).
- A member who withdraws the positions consent sees the start again; while the start shows and the member follows
  nothing on the agenda, "Jūsų projektai" is left out (8.28.3, 2026-11-19).
- A registration just completed still lands on "Profilis", "to fill it out" (8.28.5, 2026-11-19).
- "Profilis" is one form with one "Išsaugoti", one request to one endpoint: "if anything is refused, the form shows
  validation and stays open, unsaved". On the visit that follows the registration the button
  opens the front page, which says once that the profile was saved (8.28.5, 2026-11-19).
- After registering "Profilis" says that all of it is optional, with a clear "Praleisti" beside "Išsaugoti": "I would like to
  encourage filling the followed party, description and other fields, but it should be skipped easily and clearly"
  (8.28.5, 2026-12-28).

## 8.29 What was said in the sitting

- A vote's page shows who spoke on its item and an AI summary of each speaker's speeches from the stenogram, one card per
  speaker in the "Už" and "Prieš" columns as the bill's arguments: the motive the chair announced first, the MP's ballot
  when there is none, otherwise on no side; questions belong on the
  asker's card (2026-12-01).
- The bill's page says how much was said about it and brings the summaries from all its votes only when asked, the latest
  first, each with its vote (2026-12-27).
- An answer stands under its question, in the asker's card, not in the card of the one who answered (2026-12-22).
- The server writes again the older AI summaries that hold questions and no answers; the others stay as they are
  (2026-12-23).
- A debate stands on one vote of its agenda item, the stage's result or else the latest; the item's other votes link to it
  (2026-12-24).
- A side nobody spoke on has no heading, and those on no side stand apart from the sides, without a side's mark
  (2026-12-23).
- Who presented the item goes first, above the two sides (2026-12-29).

## 8.30 Pledges

- The request to pay (now the Paysera link) may be sent more than once: at each milestone, and again to pledgers who have not paid; they are
  sent when the goal is reached while the campaign stays open (2026-12-05).
- After the ask to pay went out, the campaign closes only reached; asks and monthly emails go only to pledges not paid in
  full, while open and after a reached closing until the address goes (2026-12-05).
- A pledger can withdraw their pledge until it is paid in full, also while the campaign awaits its outcome and after it
  closed reached; withdrawn after a reached closing, the pledge and its address go and the asks stop; every ask to pay and
  monthly email says in one line how to withdraw, linking to `/parama` (8.30.2, 8.30.4, owner, 2026-12-14). That holds for
  an earlier campaign's pledge while another campaign is open (8.30.2, owner, 2026-12-22).
- A signed-in member's support without a pledge is linked to the account for that campaign: once paid it hides the strip
  and counts for "Rėmėjas"; a new campaign shows the strip again (2026-12-05).
- A pledge is paid through Paysera only: no bank details in the emails, which carry the code and the Paysera link
  (2026-12-05). `/parama` shows the account for support without a pledge by a bank transfer (2027-01-01).
- Payments go through Paysera's Checkout (OAuth and signed webhooks), not the Classic WebToPay of the old platform;
  bank links only, cards later; the pay button shows from the start; monthly pledgers get a monthly email
  (2026-12-05).
- A campaign may carry an estimate of what the money is needed for, entered cost by cost by an administrator; on `/parama`
  it opens on demand, in the campaign's card (2026-12-24). Each cost may name the milestone it belongs to; the
  first year is a milestone of its own (2026-12-24).
- Three exceptions to the security rules, for Paysera: its webhook has no antiforgery or Origin check (the signature
  and the order read back instead), `api.paysera.com` is allowlisted, and the privacy notice names Paysera
  (2026-12-05).

## 8.32 Committees

- Main committees only for now; the main committee's conclusion is recorded; the committee's bills go into the Monday
  summary for its members (2026-12-04).
- A committee's members get an email the working day before their sitting about the bills Monday's summary did not hold,
  and a well supported proposal brings its bill into it below the bill's threshold (8.32.5, 8.33.5, 2026-12-23).
- The server reads what the browser agents entered wherever the open data or e-seimas allow, and the staff forms and
  skills stay as the fallback (2026-12-21): the committee sittings and their agendas from the open data's committee
  sittings list and each sitting's agenda (8.32.1, 8.32.2), the conclusions from e-seimas (8.32.3).
- The main committee, and every committee that has had a bill, are filled from the agendas of the term's past sittings (8.32.2, 2027-01-01).
- Members find committee work on the rows ("Komitete planuojama …"), the bill's page, a committee filter in the list,
  the agenda page and the committee's page (2026-12-04).

## 8.34 Phone notifications

- Instead of an app in the app stores, the site can be added to a phone's home screen and sends notifications there, for
  followed bills first (2026-12-27).
- What comes by email and what to the phone is chosen in one list, a tick "Laiškai" and a tick "Telefonas" beside each kind; how often
  emails come is about emails only (8.34.1, 2026-12-29). The ticks "Telefonas" show only while notifications are on in some device of the account, and turning them on
  stands right above the list (2026-12-31).
- Every kind of news that comes by email comes to the phone as well (8.34.1, 2026-12-29).
- On a phone the site offers a member to install it, right after they follow a bill or take a side on one, in one closable line, and
  always from the account menu and "Profilis"; where no button can open the phone's own window, it shows the steps (8.34.3, 2026-12-31).

## 8.35 "Veikla"

- One page of a member's own with three views, "Naujienos" (the news of what they follow), "Mano veikla" (what they did) and "Ką seku" (2026-12-31); the page is named "Veikla", as its menu item (2027-01-01).
- A bill is one entry with everything that happened on it, not a row under each day, and is clearly apart from the next on a phone (2027-01-01).
- What happened looks as it does in the other lists: a vote of the Seimas has its bar there too (2027-01-01).
- It is a feed where one acts in place: marks an argument, agrees with a comment, comments and takes a side without leaving it (8.35.3, 2027-01-01).
- An MP's news are also about their proposals and the bills they initiated, not only their answers (8.35.1, 2027-01-01).
- Which news a person has seen is kept for 30 days, seen being what stood on the screen; the unseen stand out in the feed and are what the emails list (8.35.4, 2027-01-01).
- What is new in "Naujienos" and on a bill's page is one thing: what is seen in one is not new in the other (8.11.8, 8.35.4, 2027-01-01); the feed can show only the new, as the bill's page does.
- Under the news of what one follows stand the active bills one does not follow, each with "Sekti", so the page is never empty (8.35.1, 2027-01-01).
- Between the two stand up to five bills like the ones one follows, by their tags first and by their committees a little; not by what others follow, and not stored (8.35.5, 2027-01-01).
- A member can follow tags of the bills, from a list on "Ką seku" where they are typed, with suggestions from the person's activity, not by a button on the lists of bills (8.11.9, 2027-01-02). Whether emails and phone
  notifications come of them is chosen on "Pranešimai" (2027-01-02).

## 8.36 Mentioning people

- An argument or a comment can mention MPs, the bill's initiators first in the list, then the others; the mentioned MP finds the text in
  their own news (2027-01-01). The designer's choices as built, for the owner to review: one list with the proposals, the MPs first; five MPs a text at most;
  only sitting MPs; "@" writes the name as plain words, "Paminėta: …" standing under the text; no email or phone notification for a mention.
- MPs' emails have one line with only the numbers of such texts (2027-01-01). The designer's choices as built: the summaries alone carry it, counted since that
  recipient's previous one; two numbers (mentioning the MP; about their bills and proposals); never in the public copy.
- Anyone with a public profile can be mentioned too (2027-01-01), within limits he chose with it: those who wrote on the bill first, others found by
  typing their name, no list of profiles to read through; a box of the person's own to refuse it; no email or phone notification; a sentence
  in the public profile's consent, and nobody who agreed to an earlier text is mentioned until they accept this one. Built so, for review: three letters to search
  by, ten found at a time, five people a text with the MPs.

## 9. Hosting

- A signed-out visitor's public page may be answered from a copy kept 10 seconds in the web process, evicted by the
  API's writes; never for a session, a private, token or API address (9.5, 6.8, 2026-11-29).

- Email goes by plain SMTP, for now `smtp.hostinger.com`, configurable; sign-in codes (with every account-security
  email), members' and the team's notices, and MP mail are three streams, each on its own address and mailbox, with a
  daily ceiling a runtime setting, so a flood of notices can never stop sign-in codes; the provider's own limit never
  puts a recipient on the suppression list (8.19.3, 8.19.6, 9.6, 2026-11-19).
