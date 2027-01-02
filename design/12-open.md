# 12. Still open

What is designed and not built, where the code and a rule disagree, the questions that wait for the owner, a native
speaker or the lawyer, the decisions still to take and the risks. Decisions already made are in
[12-decisions.md](12-decisions.md). Do not decide an open item in code.

## Designed, not built

- 6.2: the EU Digital Identity Wallet as a further way of confirming one's identity, once Lithuania has one; and the further
  uses of a confirmed identity: required for a delegate, the mark "Patvirtintas asmuo" on a public profile, proof of age, looser limits and
  no 30-day wait.
- 5.4: the `notify.email_message` table.
- 6.4: rate limiting in Caddy (only the application's own limits exist).
- 6.5: disk encryption, TLS to the database, encrypted backups (none of them in the repository).
- 6.7: secret scanning (a repository setting for the owner), image scanning, an SBOM, signed images pulled by digest; our
  own security check before the first real summary, and which free scanning service goes with it. Lock files, Dependabot,
  CodeQL and `security.txt` are built.
- 7.3: "appeals in progress" on an MP's profile (the profile shows only the MP's responses); the line was taken out of
  7.3, so whether it stays designed is for the owner.
- 8.1, 8.6, 8.20.1: telling participants and followers that a bill changed between stages (for example in a committee).
- 8.4, 8.19.6: a sending subdomain with SPF, DKIM and DMARC; complaint and bounce reports from an email provider.
- 9.1: a second web instance, the backup container (pgBackRest), the telemetry collector, host hardening, CDN and DDoS
  protection, a rehearsed recovery. 9.2: separate staging and production. 9.3: an image per commit in a registry, an
  approved deploy, expand-then-contract migrations. 9.4: the outside service that watches `/health/ready` and
  `/health/email`, a telemetry backend, dashboards, an SMTP account of the alerts' own, runbooks, restore drills.
- 10: a load test.
- 8.11.6: summaries of official positions; a weekly email about followed MPs (perhaps covered by the weekly rhythm,
  8.24).
- 8.29: reports on a debate's summaries through the moderators' reports, a public history of them, and the methodology
  page's paragraph on how they are made.
- 8.31: the Government and the municipalities, all of it: a proposal for the next stage, not yet agreed (questions under
  "Awaiting the owner", 8.31).

- 8.32: additional committees' agendas and conclusions.
- 8.34: ideas for later, none agreed: the two sides as buttons on the notification (Android and computers show them, an iPhone
  does not); telling about bills marked "Aktualus", a vote in which the person's MP voted differently, replies
  to comments.

## Where the code does not do what a rule says

For the owner to decide in each case: fix the code or change the rule.

- 8.1: participants were to get one closing email at the final vote; there is no such email, and they hear through
  the follow email about the vote (a first side follows the bill, 8.11.2).
- 6.4: Caddy was to rate-limit per IP address; the Caddyfile has no rate limiting, only the ASP.NET policies.
- 8.4 (deliverability): only permanent SMTP 5xx refusals about the recipient's mailbox go to the suppression list; complaints and later bounces are not handled (plain SMTP reports none, 8.19.6).

## Awaiting the owner

**1 Scope.** The concept website on the `docs` branch still describes an earlier scope (voting first, free topics);
it is to be updated after discussion in chat.

**5.6 Settings.** The 50 of `Digest:ThresholdMinimum` is a placeholder (the settings screen says so).

**6.2 Confirming one's identity.** Built and switched off. Before it is switched on: the contract with SK ID Solutions
(Authentigate), its client and secret on the server, one try with its test persons, and the lawyer's reading below. The confirmed
name has its own switch, `Identity:ConfirmedName`; before it goes on: a try with a test person who ticks it (how the provider writes the name has been read only in
its documentation) and the same lawyer's reading. Open there: whether someone who
already confirmed should be able to add the name without removing the confirmation first. Built as
proposed: refusing someone under 18 leaves their account as it is (it was made on a declaration of being 18). Confirming by hand trusts the
administrator: one who invented nine people on accounts of their own could, together with one real person who confirms the same
night, work that person's sides out from the change in the numbers (6.6). Each such confirmation is in the audit log; a second
administrator's approval would close it. The requirement on organisations' representatives is off until the owner sets its day. On that day a
representative who has no passkey yet makes the first one, and confirms, in a session signed in by an emailed code, so whoever
holds the mailbox then could do it in their place; the emails tell the person. Someone without a Lithuanian personal code who cannot use
Smart-ID or Mobile-ID cannot represent an organisation while it holds. Whether the site should ask members to confirm anywhere but on "Saugumas ir duomenys" is open too.

**6.2 Sign-in.** Built as proposed: a writing restriction also blocks changing the display name (or it could leave the
name alone); the change is audited without the names and no earlier names are kept; registrations invited by an MP's
office are left out of the invitation codes' counts.

**6.2 The one form.** Built as proposed; "no" names what changes:
1. The invitation code is asked for at the last step of registering. If no: a field on the first form, with "tik naujoms
   paskyroms" beside it, so nobody is sent a code before they have an invitation.
2. Only the last step is numbered, since the first two are also a member's sign-in. If no: "1 žingsnis iš 3" from the start,
   which a member signing in sees too.

**6.7 Supply chain.** The address for security reports (`LT2_SECURITY_CONTACT`, a `mailto:` or https address): until it is
set the site serves no `/.well-known/security.txt`. Secret scanning (with push protection) is a repository setting for
the owner to switch on; Dependabot and CodeQL start once the workflow files are pushed to GitHub.

**6.8 Rules held throughout.** One-time codes are limited per address, not per code.

**7.1, 7.5 The Seimas import against the live service.** Run the complete live contract suite (`LT2_SEIMAS_LIVE=1`)
to check the remaining assumptions and record its XML. The checks of 7.5 that need the live stack are 20 profiles
against lrs.lt, 30 votes whose ballots sum to their totals, and Lighthouse 90 or more.

**8.18 The official outcome in vote lists.** The full proceedings supply the motion and its official outcome together
in `aprasas`. Choose the labels and where they are shown before replacing a vote row's ballot-majority chip.

**8.2 Editing until someone reacts.** Built as proposed:
- Every edit of an argument drops the moderator's "seen", flagged or not, and the edited argument is listed in the
  queue as not yet seen. If no: only a flagged edit drops it. (The reason first given, that only seen arguments go to
  MPs, does not hold: a summary holds published arguments, seen or not, 8.3.)
- An unflagged edit of an argument still waiting for a moderator keeps it waiting.
- No public mark such as "Redaguota" beside an edited argument or comment. If no: "Redaguota {data}" beside it.
- Only a comment's own writer edits a comment in an organisation's or an MP's name (deleting it is open to every
  representative, or to the MP's account and office); a comment kind switched off takes no edits.
- The writing box's hint "Sąrašą rašykite eilutėmis, pradėtomis „-“ arba „1.“." (also for a native speaker).

**8.3 Hiding a record.** The sides and arguments of a hidden record are kept, so a mistaken hide can be undone. Or:
hiding deletes them.

**8.3 The reporter's email.** Built as proposed:
- A text withdrawn or deleted by its author while a report on it is open sends the reporter "Turinį atsiėmė pats
  autorius"; a comment removed with the text it stood under sends "Jis nebeskelbiamas: pašalintas kartu su tekstu, po
  kuriuo buvo parašytas." If no: nothing in those cases.
- Publishing a waiting argument, confirming a description, restoring and "Palikti" all read "paliktas"; withdrawing an
  organisation's confirmation reads "Atšaukėme jos patvirtinimą". The link is given only while the text stands.
- Reports closed because the reporter's or the author's account is deleted, or an organisation closes, send nothing.

**8.4 The party group minimum and its consent** (also for the lawyer). The party support consent (`party-support`,
version `2026-11-13`) is given against the form's text, which states the value of `Digest:PartyGroupMinimum` as it
holds then; a later lower value changes what that consent described.

**8.4 The description in summaries to MPs.** Summaries and their public copy carry the readable and the official title and
no description (8.13.1). Whether they may carry the AI description is to be discussed with MPs first.

**8.4 The entered agenda.** A sitting the Seimas cancels keeps its entered rows: an empty list is refused, and a
moderator's correction moves a bill but cannot take it off the agenda. If needed: "Posėdis atšauktas" on the agenda's
entry page, clearing the day with a statement. The open data lists the upcoming sittings without a start time
(`p2b.ad_seimo_posedziai`), and the import dates the next few from their agendas' planned time (7.2, "Sittings
ahead"): the entry could refuse a day without a planned sitting, though the agendas date only the next few sittings.
Not built. When a sitting's proposed agenda first appears in the open data is not known (seen at 09:17 on its day,
2026-12-01; two days ahead it was empty), nor whether a sitting the Seimas cancels stays listed. How often
`p2b.tais_docs` is made anew during the day is not known (seen at 15:00 on 2026-11-25); the hourly read assumes it may be.

**8.11.2 Follower numbers.** Built as proposed: the number only on the thing's own page (a bill's, an MP's, an
organisation's, a member's profile), never in list rows; no MP, member or organisation sorted, ranked or added up by
it and no "most followed" list of them, until delegation is designed; lists of bills may order by it (owner,
2026-11-25, 8.11.2); nothing shown at zero; a hint "Kas yra sekėjai?" beside the number saying these are self-selected
Lietuva 2.0 users who asked for emails, not support and not a representative poll, with the methodology's part on
following saying it at length; a bill's activity (8.12.5) counts its followers. Alternatives: the number in list rows; "Sekėjai: 0"; the methodology only,
without the hint.

**8.11.5, 8.22.5 The share link and link previews.** Built as proposed; "no" names what changes:
1. A link's code is taken on any page by the site's own script (`js/lt2-invitation.js`, before Blazor starts) into the
   session key `lt2.invitation-code` and removed from the address bar; the sign-in form then sends it with the address. If
   no: only the bill's page takes it (an island, so only once WebAssembly runs).
2. The kept code goes with the one form (6.2), which says that a link brought an invitation, and is forgotten once the person
   signs in to a finished account. If no: nothing said of it until the last step.
3. A member whose code is off or used up shares the bill's plain address, with "Jūsų kvietimo kodas šiuo metu neveikia,
   todėl nuoroda atveria projektą be jo." If no: no link. "Jūsų projektai" shows the share link only with a usable code.
4. A member's preview is the name and a generic line, never "Apie mane"; an organisation's is its own description while
   active and none while blocked. If no: "Apie mane" as the text.
5. One image for every page, the logo and the name; the front page (owner, 2026-11-26), a bill, a vote (2026-11-27) and the lists of bills and votes (2027-01-02) have their own.
6. Pages of one's own account, staff, sign-in and one-time links are `noindex, nofollow` by a path list
   (`SecurityHeaders.IsPrivatePage`); the image is served `Cross-Origin-Resource-Policy: cross-origin`.
7. Without `Site:Address` (a development machine) `og:url` and `og:image` are left out rather than taken from the
   request's host.
8. "Dalintis" on a computer copies the link instead of opening the system's share window. When a member's code does not work or cannot be
   read in two seconds, it shares the plain address and does not say why. If no: the reason in the line under it, as "Pakviesti kitus" does.
9. The lists of MPs and organisations have no "Dalintis". If no: the same icon beside their names, sharing their filters.

**8.11.8 What is new on a followed bill.** Built as proposed; "no" names what changes:
1. A text stays new until it stood on the screen, at most 30 days, so a bill whose page was opened but not read through keeps its count in the lists. If no: opening the page ends all its marks.
2. A bill's count goes away only as its texts are seen, not when the list is seen.
3. The visit's write shares the limit of a page's own answers (`own-read`) rather than `Participation`, so reading pages
   never uses up the allowance for taking sides.

**8.14 Organisations.** Talks with a few organisations on both sides of one real bill. 8.14.2: must representatives use
a passkey once organisations are named to MPs? 8.14.14: the details there are built as proposed.

**8.16.2 Version histories.** Built as proposed; "no" names what changes:
1. The text in force opens its history with its own changes ("dabartinė versija"; a response "dabartinė versija,
   parašyta {data}"; the letter "Dabartinė versija, išsiųsta {data}"), so the last edit shows. If no: only the earlier
   versions.
2. Texts are compared within their layout, line by line first (one line for one line, or lines sharing two fifths of
   their words, word by word; other lines removed or inserted whole). If no: one comparison over the whole text.
3. A space between two changes joins them into one removal and one insertion.
4. The description history puts "aprašymo nebuvo" or "aprašymas pašalintas" beside the date; a removal shows the
   removed text struck through, and whole under "Rodyti tekstą prieš pakeitimą".
5. A version whose text is unchanged (only the side, goal or subject changed) is shown whole, with no marks. If no: a
   line such as "Tekstas nepakeistas".
6. The cap: about two million comparison steps per pair of versions (`TextDiff.MaxCells`); past it the changed part is
   shown replaced whole.

**8.16.3 Bubbles.** Built so, awaiting the owner's look: the marks ("Seimo narys arba jo biuras", "Patvirtinta",
"Organizacija"), an MP's faction and the dates go under the bubble rather than beside the name, so nothing wraps onto
the line above the bubble on a phone.

**8.19.2, 8.19.3 Reviewing and sending summaries.** Built as proposed:
- A summary with no bill left at its time is `dropped`: nothing goes, nothing is public, it counts as made for its week.
- An argument withdrawn or merged during review is replaced like a hidden one.
- A declined summary's public copy shows the bills and arguments as they were when it was declined, with the statement.
- A summary found after its time (the worker was down) is decided then and, if prepared, goes at once, on its sending
  day only.
- The review box is not shown on the summaries screen itself; its counts take their Lithuanian plural forms.
- `Digest:ReviewHours` takes 1 to 72 hours; the statements line of a future organisations part (8.14.9) follows the
  rule of arguments (public when prepared).
- An office member sets their own frequency in any session; one one-click stop route is shared.

**8.22 Terms and storage.** The facts marked "[bus įrašyta]" in the privacy notice: the email, server and
backup providers, the inspectorate's contacts; and how long an answer to a request about the data takes. The terms' `Terms.Summaries.1` ("argumentai, kuriuos daugiausia žmonių pažymėjo „Man svarbu“") is
slightly off, since only counted marks choose the arguments; changing it is a new terms version (8.22.2), not made (also
for the lawyer).

**8.23 Comments.**
- 8.23.3: arguments with a link wait for a moderator, because they can reach MPs, while comments with a link do not.
  Or: leave all links through as in comments.
- 8.23.6, 8.23.14 point 8: built as proposed, a link to a comment or an argument is `?komentaras={id}` or
  `?argumentas={id}` with the element's own fragment, resolved by the server (the target shown even behind "show all"
  or paging, its discussion open, the linked one marked; one 404 for hidden and unknown). Or: the fragment alone with a
  script that opens the thread (no help without script).
- 8.23.10 and the eight points of 8.23.14: built as proposed. Among them: the paging parameter `komentarai`; a
  `comments` count on each argument, statement and response in the public answers; no comment as the MP once the
  mandate has ended; the argument author's notice, told in the email rhythm as a kind of its own; the moderation
  notices on the existing kinds; moderating a comment whatever its target's state; "Moderuoti" under the bill's title listing the
  bill's reported comments.

**8.24 Email rhythm.** Built as proposed; "no" names what changes:
1. The daily and weekly emails go at the first run of the follow job from `Follows:ResponsesAt` (08:00, so 08:07),
   the setting labelled "Rytinių laiškų laikas". If no: a setting of its own for each, or another hour.
2. The weekly email goes every Monday, whether or not the Seimas sits that week. If no: only in sitting weeks, or a
   setting for the day.
3. A gathered email holds what the job saw before that morning's hour; an event seen at 08:07 waits a day. If no: the
   cut is the run itself.
4. "Cannot wait" means a planned date on or before the day of the person's next gathered email. If no: only a date
   strictly before that day.
5. A planned date that moves again within that window is sent early again; the one-a-day limit is for "Iš karto" only.
   If no: at most one early email per bill per day.
6. One email per person per run, an early "planned" line included. If no: an early line is always an email of its own.
7. An email with one thing keeps that thing's own email; two or more make the gathered email ("Lietuva 2.0: naujienos
   apie tai, ką sekate"; daily "dienos naujienos", weekly "savaitės naujienos"). If no: every email of a run or a day is
   the gathered one.
8. After a change of the choice, what was waiting comes in the email it was waiting for; going back within 15 minutes
   undoes the change. What can still be lost: after two changes before the first choice's email, what waited under the
   first; after an undo, what waited under the choice before the undone one's predecessor; an item a gathered pass took
   for others during a mis-click then undone. If no: what waits moves into the new choice's first email, with a
   per-person mark of the carry-over.
9. MPs' answers are recorded per answer, with the three-day rule of votes, and told within a run under "Iš karto"; a
   missed morning is sent late at the next run. If no: the record per bill and day stays.
10. Changing the choice is audited without the choice itself. If no: not audited, like the switches.
11. At most one daily email a Vilnius day and one weekly email a week (`notify.rhythm_pass`); moving
    `Follows:ResponsesAt` later the same day sends nothing more that day. If no: the email follows the hour at each run.
12. A switch is read when each email is made: a "planned" date not sent early because its switch was off is not told
    in the gathered email either. If no: the early pass marks the date per person.
13. The follow job's records are kept 30 days, a planned date only until it is past. If no: another number of days.
14. 8.24.1: one press of a stop link turns off every notice switch of "Pranešimai"; the follows stay.

**8.34 Phone notifications.** Built as proposed; "no" names what changes:
1. The comments under one argument ring at most once a day; what comes later that day is told the next. If no: at each run, as by email.
2. They come whatever the email switches and the frequency say, so a member may hear of one thing twice. If no: what
   was told on a phone is left out of the email.
3. Only from 08:00 to 22:00. If no: other hours, or a setting.
4. The bill's title shows on a locked screen. If no: only "Naujiena apie sekamą projektą", the title after opening.
5. Signing out turns them off in that browser. If no: they go on until turned off.
6. Edge on Windows is refused: its push service's addresses vary (`*.notify.windows.com`), and the allowlist holds exact
   hosts. If no: a rule for that one suffix.
7. What became of a supported proposal is told without the proposal's title, so a locked screen does not name what the person supports.
   If no: with the title, as the email has it.

To check before it is relied on: a real iPhone (added to the home screen, by the steps of 8.34.3), and the phone's own install window opened by "Įdiegti" on a real Android phone, from the trial. On a real Android phone installing
the site and the first notification work (owner, 2026-12-27).

**8.35 "Veikla".** Built as proposed; "no" names what changes:
1. The news reach 30 days back, also to before the person began to follow. If no: another number, or only from the follow on.
2. They hold every kind, whatever is ticked on "Pranešimai". If no: only the ticked kinds.
3. A side is shown at the day it was last changed, without what it was. If no: sides are left out of "Mano veikla".
4. Three things of a bill are open and the older ones folded, 50 at most. If no: another number.
5. "Mano veikla" is one entry a bill as well. If no: under the days, the newest first.
6. "Už" and "Prieš" stand in the entry of every open bill, not only of a planned one. If no: of a planned one alone.
7. Supporting a proposal stays on the bill's page; the news name up to three proposals and lead there. If no: "Palaikau" beside each name.
8. An MP's own account finds its comments under "Mano veikla", not its answers, which are on "Kreipimaisi". If no: the answers as well.
9. The MP's office has the same news as the MP. If no: the MP's own account alone.
10. Of a bill the MP initiated the news hold every organisation's position, but not every argument, whose number the emails tell. If no: the arguments as well, or neither.
11. Who initiated a bill is on the bill's page (owner, 2027-01-02), but an MP's page does not list the bills the MP initiated. If no: it does.
12. The unseen have the tag "Neskaityta", since every heading is bold already. If no: another look.
13. What was seen is left out of phone notifications too, and of "Iš karto". If no: out of the gathered emails alone.
14. Votes, planned days and proposals are seen in "Naujienos" alone; opening the bill's page leaves their marks. If no: opening it ends them.
15. "Rodyti tik neskaitytas" stands over the news also when nothing is unread, and then says so. If no: only while something is marked.
16. The open bills under one's own news are ten, and come only after the last of one's own ("Rodyti daugiau" first). If no: more, or always under the first ten.
17. A text edited after it was seen is "Neskaityta" again in the news, as on the bill's page, and no email tells of it. If no: an edit changes nothing in either.
18. "Panašūs projektai" are thirty at most, ten at first, one of a package, and stand over the other open bills; one shared tag is enough when no more than a tenth of the bills have it (8.35.5). If no: another number, a looser or stricter limit, or under them.
19. A suggestion says which followed bill it is like and by which tags. If no: the bill alone.
20. Emails and phone notifications about the bills with a followed tag are off until turned on, by two ticks: registered ones, and those the Seimas deals with (8.11.9). If no: on at first, or one tick for both.
21. A followed tag brings its bills' days, votes and ends into the news, and their registration, not proposals, arguments or answers (8.11.9). If no: these too, or registrations alone.
22. Tags are suggested from the bills one follows and wrote on, eight at most (8.11.9). If no: another number, or no suggestions.

**8.25 Public profiles.**
- 8.25.1: "Apie mane" only with a public profile, one switch and one explanation (built so). Or: "Apie mane" shown in a
  card also for members without a page.
- 8.25.2: the "Sutinku" a person gave is not listed on the profile (built so). Or: listed.
- 8.25.2: the page is `no-cache` for everyone, so switching off is at once; the 410 and 404 answers carry
  `X-Robots-Tag: noindex` (built so). Or: ordinary caching.
- 8.25.3: a personal code is refused in "Apie mane" (`about.personal-code`, built so). Or: allowed like the person's own
  contacts.
- 8.25.5: following a member sends a line when the member publishes an argument or a comment in their own voice, never
  the text, by the follower's rhythm, with its own switch (built so). Or: arguments only. No follower number in the card.
- 8.25.6: "Viešas profilis" needs a display name, which cannot be emptied while the profile is public
  (`profile.name-required`, built so). Or: a page without a name, titled "Narys".
- 8.25.9: changing the supported party withdraws the consent to show it, as removing it does (built so).

**8.26 Analytics.**
- The list of closed bills on `/statistika`, built so and awaiting the owner's look: the figures follow only the
  period and the accounts, not the list's filters; the filters are a second form; the label column at 38 % / 12rem (on
  a phone about 14 letters of a title show); the axis names only 0, 50 and 100 % on a phone; the table opens at once
  when none of the bills shown can stand in the plot; on a narrow screen the table's rows are blocks.
- 8.26.6: should a periodic job make the public analytics copy?

**8.28 Getting started.** Built as designed; "no" names what changes:
1. Step 2 of the start says that pressing the pressed side again takes it back ("Paspaudę dar kartą, atsiimsite."). It
   is read before the first side, not after: the start goes when the side is taken. If no: a hint beside "Prašau
   balsuoti", for everyone.
2. The profile's three withdrawals stay requests of their own beside the one `PUT /me/profile` (`DELETE
   /me/profile/public`, `/me/party-support`, `/me/party-support/public`), because an account that has not accepted the
   terms may withdraw but not save (8.22.2). If no: only the one endpoint, exempt from the terms when a request only
   withdraws.
3. A part of the profile's form that did not change is not checked, refused or audited: a member under a writing
   restriction can still save a party or a box. If no: the whole form is refused under a restriction.
4. The visit that follows the registration, and the notice "Profilis išsaugotas.", are each carried by a mark after `#`
   in the address, not stored. If no: the notice is left out.

**8.31 The Government.** The whole section is a proposal; to agree before anything is built:
1. Recipients of the summaries: every member of the Government (proposed), or only the presenting minister and the
   Prime Minister, or the ministry's general address.
2. A second summary to the preparing minister when a draft's consultation in TAIS ends (proposed), which needs staff to
   enter drafts from TAIS.
3. Ministers' orders: left out at first (proposed), or covered through the TAIS consultations.
4. Which items count as being about named people and are never opened (the proposed list is in 8.31.3).
5. Party group numbers in the Government's summaries: left out (proposed).
6. One model for every deciding body (8.31.8): subjects keyed by body and number, members of a body in place of MPs,
   in Appeals, Notifications and Identity (proposed), rather than a separate copy of Appeals; it leaves room for
   municipal councils later.
7. The introduction letter to the members of the Government, and who at the Government's Chancellery hears of it
   before the first summary.
8. The wording "Prašo pritarti / nepritarti", "Pritarsiu / Nepritarsiu / Dar nesprendžiau", "Vyriausybės išvada", for a
   native speaker.

## Awaiting a native speaker

- One word for one thing across the site (owner, 2026-12-28): "dalyviai" for the people here, "Komentarai", "Paskelbti",
  "Organizacijos siekiamas šios pusės dalyvių skaičius: …", "Balsuota dėl pasiūlymo", "Pritarta bendru sutarimu, nebalsuojant"; "Kelias Seime" and what its stages
  are (`ParliamentText` `Bill.Stages*`, `Bill.Together*`, `Bill.Initiators*`), "Kaip skaičiuojami dalyviai?" (`AppealUi` `Sides.Participants.*`), the
  summaries' lead, "Kuo suvestinės skiriasi?" and "Laiškuose Seimo nariams (suvestinėse)" (`AppealText` `Digests.Lead`,
  `Digests.Kinds*`, `Digests.OnAppeal.Heading`), "Sukurta dirbtinio intelekto (DI) · …" (`AppealText` `What.Source.Full.*`), the
  poll sentence (`NotAPoll` in `AppealText`, `Digest.NotAPoll` in `EmailTemplates`), "Pagal pavardės pirmą raidę" (`ParliamentText`
  `Mps.Letters`).
- 6.2: "Šis vardas buvo patvirtintas po to, kai atidarėte šį puslapį." (`ProblemText` `name.confirmed`).
- 8.25.9: "Palaikoma partija buvo pakeista po to, kai atidarėte šį puslapį. Jei norite ją rodyti viešame profilyje, pažymėkite tai
  dar kartą." (`ProblemText` `party.changed`).
- 8.12.3: a moderator's form on the bill's page: "Nebaigta: „{0}“. Tekstas liks, kol neuždarysite šio skirtuko.", "Oficialus tekstas
  (naujame skirtuke)" (`AppealUi` `Mod.Draft.*`, `Mod.OfficialText`, `Mod.Dialog.Close`).
- 8.18: what the Seimas decided as a sentence and what follows it, "Seimas priėmė {0}", "Sprendimas dėl {0} priėmimo nepriimtas", "Po pateikimo sprendimas dėl projekto
  nepriimtas", "Priimtą įstatymą pasirašo ir skelbia Respublikos Prezidentas arba grąžina Seimui svarstyti iš naujo." and the others, "Seimo duomenyse: „{0}“"
  (`ParliamentText` `Vote.Decided.*`, `Vote.Act.*`, `Vote.Next.*`, `Vote.InData`).
- 7.2: the heading "Klasifikacija" in the menu "Moderuoti" on a vote's page (`AppealUi` `VoteMod.Group`).
- 6.5: the consent dialog's three sentences and "Visas sutikimo tekstas" (`AppealUi` `Consent.Short`, `Consent.More`).
- 8.2, 8.29.3, 8.33: the argument's form, "Liko ženklų: {0}", "Rodyti visas kalbas ({0})" and what is said of a proposal the bill's
  consideration may have taken in (`AppealUi` `Reasons.Title`, `Reasons.WriteTitle`, `Reasons.SideLegend`, `Reasons.Label`,
  `Text.Left`, `Debate.ShowAll`, `Proposal.ConsideredOn`, `Proposal.Considered`).
- 6.2, 6.6: confirming one's identity: the account's part, the page one comes back to and the invented person's page (`UiText`
  `Identity.*`, `Level.person`), its refusals (`ProblemText` `identity.*`), confirming by hand (`AppealUi` `Acc.Identity.*`, `Acc.Lead`; the emails `EmailTemplates` `Notice.identity-*`), what speaking for an organisation needs and a lost passkey (`UiText` `Representing.*`, `Lock.*`; `AppealUi` `Org.Manage.Required*`, `Acc.Identity.PasskeyCode*`; `EmailTemplates` `Organisation.representatives-from.*`, `Notice.passkey-replaced.*`; `ProblemText` `representative.*`, `setting.*identity*`), the numbers "iš jų patvirtintų asmenų: {0}" and
  "patvirtinti asmenys: {0}" (`AppealUi` `Sides.Confirmed`, `Proposal.Support.Confirmed`; `EmailTemplates` `Digest.Confirmed`,
  `Digest.Proposals.Confirmed`; `AnalyticsText` `Figures.PositionsConfirmed`), the confirmed name (`UiText` `Name.Confirmed*`, `Name.Change*`, `Name.MarkGone`, `Level.PersonAndName`, `Identity.RemoveName`; `AppealUi` `Side.Identity*`, `Acc.Identity.Confirmed`, `Member.NameConfirmed*`; `LegalText` `Privacy.ConfirmedName*`), the methodology (`AppealText` `Method.Confirmed*`, `Method.Digests.CountsConfirmed`),
  the settings (`AppealUi` `Admin.*identity*`) and the privacy notice (`LegalText` `Privacy.Identity*`, `Privacy.Data.1`).
- 8.34: phone notifications: the sheet (`AppealUi` `Phone.*`), the list of what to be told (`AppealUi` `Follows.Emails`, `Follows.Notices.*`), the notifications (`EmailTemplates` `Push.*`), the refusals (`ProblemText`
  `push.*`), and the privacy notice (`LegalText` `Privacy.Data.Fact13.*`, `Privacy.Others.4`, `Privacy.Retention.Fact12.*`,
  `Privacy.Rights.Fact5.Value`, `Storage.PushWorker.*`, `Storage.Kind.worker`), and installing the site (`PageText` `Install.*`, `UiText` `Install.*`, `LegalText` `Storage.InstallOffer.*`).
- 8.3: an argument waiting for a moderator, as its author sees it: "Laukia moderatoriaus." and "Argumentas bus ištrintas." (`AppealUi`
  `Reasons.Waiting`, `Reasons.WithdrawWaiting`).
- 8.14.14: an organisation's invitation: "Kad galėtumėte priimti kvietimą, prisijunkite arba registruokitės." and, beside the link one
  makes, "Kolegai reikės Lietuva 2.0 paskyros: ją galima susikurti atidarius nuorodą." (`AppealUi` `Org.Invite.SignInFirst`, `Org.Invite.Made`).
- 8.20.2: the sign-in code's email from a known browser (`EmailTemplates` `SignInCode.SameBrowser`). 8.14.14: the question before a representative
  is removed (`AppealUi` `Org.remove.Confirm`, `Org.remove.Yes`).
- 8.33: the proposals' copy: the bill page's section and its rows with what the Seimas decided and the main committee's opinion, the search of the list, the line beside a side's number, the moderators' form and "Parengti su DI"
  and the proposal on a vote's page (`ParliamentText` `Vote.Proposal*`), mentioning proposals in an argument or a comment
  (`AppealUi` `Named.*`, `Mentions.*`, `Digest.ReasonProposal*`, `EmailTemplates` `Digest.ReasonProposal*`)
  (`AppealUi` `Proposals.*`, `Proposal.*`, `Sides.Proposal`, `Digest.Proposals*`), the list (`AppealText` `ProposalList.*`,
  `List.Tab.Proposals`), the methodology (`Method.Proposals*`, `Method.Digests.Proposals*`), the summaries (`EmailTemplates`
  `Digest.Proposals*`, `Digest.SideProposal`), the settings' help, the positions consent of 2026-12-27 with the account page's
  part (`Consent.*`, `PositionConsent.*`), the email about new proposals on a followed bill with its part and its switch
  (`EmailTemplates` `Follow.Proposals.*`, `Gathered.NewProposals.*`; `AppealUi` `Follows.Email.new-proposals`, `Follow.What.bill`),
  the email about what became of a supported proposal with its part and its switch
  (`EmailTemplates` `Follow.Proposal.*`, `Gathered.Proposals.*`; `AppealUi` `Follows.Email.proposals`) and the privacy notice (`Privacy.Positions.*`), and the titles and texts the AI writes.
- 8.24.2: how many arguments are new, at the end of an email, and the line about it under the switches (`EmailTemplates`
  `Gathered.Arguments.*`, `Arguments.New.*`; `AppealUi` `Follows.Email.ArgumentCounts`; `LegalText` `Privacy.Data.Fact6.Value`).
- 8.32: the committees' copy: the row tag "Komitete planuojama {month} {day} d.", the bill page's committee block and its
  hint, the agenda's sheet "Komitetų posėdžiai" with its filter ("Komitetas", "Visi komitetai", "Šis komitetas per
  artimiausias 14 dienų posėdžių su įrašytais projektais neturi."), `/projektai`'s "Svarstomi komitete per 14 dienų", the
  committee page's "Artimiausi posėdžiai" and "Komiteto išvados", the methodology's `#committees`, the staff page's texts
  (`AppealUi` `CommitteeEntry.*`, `CommitteeConclusion.*`), the summary's "Jūsų komitete", "Kiti projektai" and
  "Komitete planuojama …", the summary before a committee's sitting (`Digests.Kind.before-committee`, `Digest.SubjectBeforeCommittee`,
  `Method.Digests.BeforeCommittee*`, its two settings' help, the choice "Kas savaitę, prieš komiteto posėdžius ir prieš balsavimus"), the follower email (`EmailTemplates` `Follow.Committee.*`, `Gathered.Committee.*`), and the
  import log's group "Įvestos komitetų darbotvarkės" (`ParliamentText` `ImportLog.Entry.committee-agenda-entered`).
- 8.13.4: "Aktualūs": the filter and its hint (`AppealText` `List.BroadInterest*`), the switch over the lists (`Interest.Switch*`, `Interest.Mine*`, `Interest.All`, `Interest.ToAll*`), the agenda's days (`PageText` `Agenda.BillsOf.*`, `Agenda.DayFilteredNone`, `Agenda.CommitteesFilteredNone`), the bill page's tag (`Interest.*`), the
  methodology (`Method.Interest*`), the moderators' two actions (`AppealUi` `Mod.*interest`), the setting's help, the privacy
  notice's `Privacy.Others.2`, and the reasons the AI writes.
- 8.13.5, 8.35.5: tags and similar bills: "Kaip parenkamos žymos", the moderators' page "Žymos" (`AppealText` `Tags.*`, `AppealUi` `Mod.Tags`, `PageText` `Nav.Tags`), the refusals (`ProblemText` `tag.*`), the search's "Pavadinimas, numeris ar #žyma", the methodology (`Method.Tags*`), "Panašūs projektai" on the bill's page and in "Veikla" with the sentence under it and "Panašus į projektą" (`ActivityText` `Similar.*`), "Man neaktualu" with "Šio projekto nebesiūlysime." (`AppealUi` `Similar.*`), the setting's help, the privacy notice's words on them (`LegalText` `Privacy.Data.Fact6`), and the tags the AI gives.
- 8.11.9: following tags: the part "Žymos" on "Ką seku" (`AppealUi` `Tags.*`, `Follows.None`), the two rows "Kai užregistruojamas projektas su sekama žyma" and "Kai projektas su sekama žyma įtraukiamas į darbotvarkę arba Seimas dėl jo balsuoja" (`Follows.Email.tag-new`, `.tag-seimas`), "Jūsų sekamos žymos" and "Užregistruotas Seime" in "Veikla" (`ActivityText`), the emails and the notification (`EmailTemplates` `Follow.TagBill.*`, the keys that end in `.Tag`, `Gathered.TagBills.*`, `Push.TagBill`).
- 8.13.1: "Trumpas pavadinimas", its hint, "Oficialus pavadinimas: …", "Oficialus" alone on a phone, the readable-title rules in both prompts, and the
  methodology's sentence on what the summaries carry (`Method.Descriptions.NotSent`).
- 8.13: the methodology's first paragraph on descriptions, with the reason and the aim (`AppealText` `Method.Descriptions.1`).
- 7.2: how a bill ended: the vote page's line "Seimo duomenyse prie šio balsavimo parašyta „Sprendimas nepriimtas“, tačiau
  „e-seimas“ skelbia, kad tą dieną teisės aktas priimtas, todėl projektą laikome priimtu." (`ParliamentText`
  `Vote.AdoptedByStatus`), the row's "Būsena" with "Atmestas" or "Atsiimtas" (`PageText` `Row.State*`), the bill page's "Registruotas {0}"
  (`AppealText` `Bill.Registered`), "Aprašymas parengtas {0}" and "Patikrintas {0}" (`What.MadeOn`, `What.CheckedOn`) and the import log's "Projekto būsena", "puslapyje nerasta projekto būsena arba jos data",
  "projektų baigtys" (`ImportLog.Source.bill-status`, `ImportLog.Reading.no-status`, `ImportLog.Record.bill-outcome`).
- 7.2: a moderator's correction of a vote's classification: the public hint "Klasifikaciją pataisė moderatoriai" and its
  answer, the methodology's paragraph (`ParliamentText` `Vote.Corrected`, `Vote.Corrected.Answer`,
  `Method.Classification.2`); the moderators' part on the vote's page (`AppealUi` `VoteMod.*`: "Klasifikacija: {0}.",
  "Nustatė taisyklės pagal balsavimo formuluotę.", "Pataisė moderatorius {0}: {1}", "Pataisyti klasifikaciją",
  "Grąžinti taisyklių klasifikaciją", the form's sentences and labels, the confirmations); the refusals
  (`ProblemText` `vote.not-found`, `vote-classification.*`; `ValidationMessages` `VoteClassification.*`).
- 7.2, 8.18: the vote's page's heading over the bills of a group of items voted on together, "Balsuota dėl kelių projektų
  kartu" (`ParliamentText` `Vote.Bills`), and the count of a group's other bills on a list by vote, "+1 projektas",
  "+3 projektai", "+12 projektų" (`ParliamentText` `Vote.OtherBills.*`).
- 8.14.4: the organisations' line under a bill in a summary, "Organizacijos, prašančios balsuoti už: A, B.", "Organizacijos,
  prašančios balsuoti prieš: …", "Pastabų atsiuntė: …" (`EmailTemplates` and `AppealUi` `Digest.Organisations.*`); the
  methodology's row "Organizacijos" and its value and the rewritten sentences on statements and impersonation
  (`AppealText` `Method.Digests.Organisations*`, `Method.Organisations.2`, `.3`).
- 8.14.9: keeping an organisation out of summaries: "Neįtraukti į suvestines", "Vėl įtraukti į suvestines", their sentences
  and confirmations, the tag "Neįtraukiama į suvestines", the hidden list's "Organizacijos, neįtraukiamos į suvestines"
  with its lead, the summaries screen's hint and confirmation (`AppealUi` `OrgMod.Action.keep-out|keep-in`,
  `OrgMod.Sentence.*`, `OrgMod.Done.*`, `OrgMod.KeptOut`, `OrgMod.Hidden.KeptOut*`, `DigMod.KeepOutHint`, `DigMod.KeptOut`),
  the representatives' note (`Org.Manage.KeptOut`), the moderation rules' sentence (`AppealText` `Rules.Organisations.2`)
  and the two emails ("Lietuva 2.0: organizacija „{0}“ neįtraukiama į
  suvestines Seimo nariams" and "…vėl įtraukiama…", `EmailTemplates` `Organisation.kept-out-of-summaries.*`,
  `Organisation.back-in-summaries.*`).
- 8.19.4: the welcome to an extra recipient, "Seimo narys patvirtino, kad šiuo adresu siųstume jo suvestinių kopijas. Seimo
  narys: {0}." (`EmailTemplates` `MpMail.extra-welcome.Body`), its stop link in the footer.
- 8.19.3, 8.4: the summary's HTML-only link and figure labels (`EmailTemplates` `Digest.ForLabel` "Prašo balsuoti už", `Digest.AgainstLabel` "Prašo balsuoti prieš", `Digest.Older` "iš jų {0} – paskyros senesnės nei 30 d.", `Digest.AnswerButton` "Atsakyti visiems", `Digest.WholeReasonLabel` "Skaityti visą", `Digest.PublicCopyLabel` "Ši suvestinė viešai"); the text part no longer has "Visi skaičiai ir argumentai" beside another link to the same bill.
- 8.19.3, 8.19.5: the takeover's lead line and button in every MP email, "Prisijungę prie Lietuva 2.0 šiuo adresu, galite perimti savo Seimo nario profilį ir atsakyti visiems iš karto." and "Perimti profilį ir atsakyti visiems iš karto" (`EmailTemplates` `Digest.TakeoverLead`, `Digest.TakeoverButton`).
- 8.4, 8.19.3: the heading of a side with more than two published arguments, "Dažniausi argumentai už (iš {0}):" / "prieš (iš {0}):"
  (`EmailTemplates` `Digest.ReasonsOf.*`), and the same count beside a side on the public copy ("(iš {0})", `AppealText` `Digests.OfSide`) and on the moderators' screen (`AppealUi` `DigMod.OfSide`).
- 8.19.3: the settings screen's group "Laiškų siuntimo ribos" and the three daily ceilings of the email streams (`AppealUi` `Admin.Group.email`, `Admin.Setting.Email:Ceiling*PerDay`, `Admin.Help.Email:Ceiling*PerDay`, `Admin.Unit.Email:Ceiling*PerDay`).
- 9.4: the alerts' page "Įspėjimai" (`AppealUi` `Alerts.*`), the alerts' emails (`EmailTemplates` `Alert.*`, `AlertTest.*`) and the refusal of an unknown one (`ProblemText` `alerts.kind-unknown`, `ValidationMessages` `Alerts.Kinds`).
- 6.5, 8.4, 8.25.1: the refusals when a consent text in force is not the one the form showed, "Galioja kitas sutikimo
  tekstas. …" (`ProblemText` `consent.outdated`, `party.consent-outdated`, `profile.consent-outdated`).
- 6.2: the texts while registering needs no invitation: "Registruokitės." (`UiText` `SignIn.ToRegister`), "Atėjote su kvietimo
  nuoroda. …" (`Invitation.FromLink`), "Pakvieskite kitus: nuoroda atveria registraciją su jūsų kodu.
  Jis pridedamas ir prie nuorodų, kuriomis pasidalijate paspaudę „Dalintis“." (`MyInvitation.Lead`, `MyInvitation.LeadLink`), and the end of the setting's help
  (`AppealUi` `Admin.Help.Registration:RequireInvitation`).
- 6.2: the texts of changing the email address ("El. pašto adresas", "Keisti adresą", "Kodą išsiuntėme adresu …",
  "Ne jūs? Grąžinti ankstesnį adresą", the rest of the part and of the page that puts the old address back: `UiText`
  `EmailPart.*`, `EmailRestore.*`), its emails (`EmailTemplates` `EmailChange.*`: the code to the new address, to an
  address that has an account, to the old address, when the old address was put back) and the code to the address in
  use (`EmailProofCode.*`), and the refusals `email.same`, `email.proof-required`, `email.restore-invalid`.
- 6.2: the one form for signing in and registering: "Prisijunkite arba registruokitės" (`UiText` `SignIn.Title`, `PageText`
  `Home.SignIn`), its sentence "Įrašykite el. pašto adresą – atsiųsime vienkartinį kodą. …" (`SignIn.Intro`), "Kol vyksta
  bandymas, naujai paskyrai reikia kvietimo kodo. …" (`Invitation.Later`), the code's step "Kodas iš laiško", "Jei paskyros dar
  neturite, po kodo liks vienas žingsnis: vardas ir sutikimai.", "Jei registruojatės oficialiu Seimo nario adresu, …"
  (`Code.Title`, `Code.Next`, `Code.OfficialAddress`), the last step "Vardas ir sutikimai", "3 žingsnis iš 3", "El. paštas",
  "Laiškas", "Vardas", "Baigti ir tęsti" (`Complete.*`, `Steps.*`), and the short page a form refused by a limit answers with.
- 6.2: the methodology page's part "Paskyros": "Paskyros el. pašto adresą patvirtinate laiške gautu kodu arba nuoroda. Kai Lietuvoje bus ES skaitmeninės
  tapatybės piniginė, ją taip pat bus galima naudoti." (`AppealText` `Method.Accounts.1`; no date, on purpose).
- 8.28.5: "Profilis" after registering: "Paskyra sukurta. Čia galite parašyti apie save …" and "Praleisti" (`UiText`
  `Profile.Optional`, `Profile.Skip`).
- 6.2, 6.4: the bot check: its status line "Tikrinama, ar jūs ne robotas…" (`UiText` `BotCheck.Working`), its refusal
  "Nepavyko patikrinti, ar jūs ne robotas. Bandykite dar kartą." (`ProblemText` `bot-check.failed`), "Patikros atsakymas
  per ilgas." (`ValidationMessages` `BotCheck.TooLong`) and the three settings' names, help and units (`Admin.Setting`,
  `Admin.Help`, `Admin.Unit` `BotCheck:*`).
- 6.2: the urgent summary's passkey messages "Skubi suvestinė nepatvirtinta: ši naršyklė negali patvirtinti prieigos
  raktu. …" and "Skubi suvestinė nepatvirtinta, nes prieigos raktu nepatvirtinote. …" (`AppealUi` `Mod.Passkey.*`).
- 6.5: the positions consent text (`UiText` `PositionConsent.Text`); for a consent to an older text, the account page's
  line "Sutikote su ankstesne šio sutikimo teksto versija. Perskaitykite galiojančią ir patvirtinkite.", "Skaityti
  galiojantį tekstą", "Sutikimas su galiojančiu tekstu išsaugotas." (`UiText` `PositionConsent.Outdated`, `.Read`,
  `.Accepted`) and the form's "Galiojantis sutikimo tekstas" and "Sutinku" (`AppealUi` `Consent.Title.account`,
  `Consent.Submit.account`).
- 8.2: the notes "Jūsų palaikymas bus skaičiuojamas, kai prašysite balsuoti už." and "Jūsų palaikymas neskaičiuojamas:
  prašote balsuoti prieš."; the writing box's hint "Sąrašą rašykite eilutėmis, pradėtomis „-“ arba „1.“." (also for the owner).
- 8.1, 8.3, 8.6, 8.12.1: closing a rejected or withdrawn bill: the actions "Uždaryti: projektas atmestas ar atsiimtas" and
  "Atšaukti uždarymą", the form's "Kas nutiko", "Seimas projektą atmetė", "Iniciatoriai projektą atsiėmė", "Sprendimo
  data", "Šaltinis lrs.lt" and its hint, the sentences and confirmations (`AppealUi` `Mod.Action.close|reopen`,
  `Mod.Sentence.appeal.close|reopen`, `Mod.Close.*`, `Mod.Done.close|reopen`); the page's "Seimas projektą atmetė {0}.",
  "Iniciatoriai projektą atsiėmė {0}.", "Seimas projektą priėmė {0}.", "Projektas atsiimtas", "Šaltinis", "Skaičiai užfiksuoti {0} ir nebesikeičia."
  (`AppealText` `Closed.*`); the follow email's subjects, lines and the gathered part "Seimas nebesvarsto:"
  (`EmailTemplates` `Follow.Closed.*`, `Gathered.Closed.*`, `Push.Closed.*`); "Seimas priėmė", "Priimtas" for a bill adopted without a
  vote in the open data (`AppealUi` `Follows.End.adopted`, `Mine.End.adopted`, `PageText` `Row.State.adopted`, `ActivityText`
  `Head.closed.adopted`); the refusals (`ProblemText` `closing.*`,
  `closing-url.invalid`; `ValidationMessages` `Closing.*`); the methodology's "kol dalyvauti dėl projekto galima"
  (`AppealText` `Method.Privacy.1`, also for the lawyer).
- 8.3: the lock from an item and the list of locked accounts: "Užrakinti autoriaus paskyrą" and "Paskyra užrakinta; žmogui išsiųstas laiškas."
  (`AppealUi` `Lock.*`, `Mod.Action.lock`, `Comments.Mod.Action.lock`, `OrgMod.Action.lock`, `ProfileMod.Action.lock`), "Užrakintos paskyros",
  its lead, "Užrakinta {0}", "Atrakinti", the unlock sentence and "Užrakinimas pagal el. pašto adresą" with "Jei paskyros savininkas parašė
  komandai iš savo adreso." (`AppealUi` `Acc.Locked.*`, `Acc.Lock.Title`, `Acc.Lock.Lead`), and the validation line "Nurodykite, kieno paskyrą
  užrakinti." (`ValidationMessages` `Lock.Target`).
- 8.3: the full lock: the "Paskyros" screen (`AppealUi` `Acc.*`, `PageText` `Nav.Accounts`), the two emails ("Lietuva 2.0: paskyra
  užrakinta" and "…atrakinta" with their bodies and the line on writing to the team and on erasure, `EmailTemplates`
  `Notice.account-locked.*`, `Notice.account-unlocked.*`) and the refusals (`ProblemText` `account.lock-self`,
  `account.lock-staff`, `account.locked`, `account.not-locked`).
- 8.3: the moderators' explanation labelled by who reads it: "Paaiškinimas autoriui (privalomas)", "Viešas paaiškinimas
  (privalomas)" with "Rodomas projekto puslapyje.", "Rodomas atsakymo vietoje." and "Rodomas organizacijos puslapyje. Jį gaus
  ir organizacijos atstovai el. paštu.", "Paaiškinimas moderatoriams (privalomas)" with "Mato tik moderatoriai ir
  administratoriai." (`AppealUi` `Mod.Statement.*`); the refusal "Parašykite paaiškinimą." where no author
  receives it (`ValidationMessages` `Statement.RequiredPlain`).
- 8.3, 8.13: the description's public statement: "Rodomas keitimų istorijoje. Jį el. paštu gaus ir apie aprašymą
  pranešę nariai." and "Viešas paaiškinimas (nebūtinas)" (`AppealUi` `Mod.Statement.Public.Hint.description`,
  `Mod.Statement.Public.Optional`); the sentences "…o ankstesnis liks keitimų istorijoje." and "…Patvirtinimas bus
  matyti keitimų istorijoje." (`Mod.Sentence.appeal.describe|confirm`); the history's "Paaiškinimas", "nenurodytas" and
  "aprašymas patvirtintas be pakeitimų" (`AppealText` `History.*`); the draft's "Juodraštis įrašytas į pavadinimą,
  aprašymą ir viešą paaiškinimą. …", "Palikite tuščią, ir DI pats perskaitys projekto tekstą ir aiškinamąjį raštą
  e. seime." (`AppealUi` `ModOpen.DraftReady`, `ModOpen.SourceHintReader`) and "Projekto dokumentų e. seime perskaityti
  nepavyko. Įklijuokite oficialų tekstą." (`ProblemText` `draft.source-unavailable`); the agents' box "Tik DI agentams:
  pažymėkite, jei šį aprašymą parengėte ir siunčiate jūs, DI agentas, o ne žmogus. …" (`AppealUi` `Mod.WrittenByAi`);
  the AI's note when nothing else in it says what was read: "Perskaityta: aiškinamasis raštas, projekto tekstas."
  (`DraftStatements`).
- 8.5.2: the MPs' section of "Paskyros": "Seimo narių profiliai", its lead, "Perimtas {0}", "Baigti ryšį", the sentence and
  "Ryšys baigtas. Seimo narys: {0}." (`AppealUi` `Acc.Mps.*`).
- 8.7, 8.12.1: "Paspaudę dar kartą, atsiimsite." (`AppealUi` `Side.PressAgain`), the pressed button's title.
- 8.12.1, 8.12.2, 8.11.5: the bill's page: "Ko prašote Seimo narių?", "Ko prašote?", "Pakviesti kitus", "Palaukite, puslapis dar kraunamas.", "Iš jų
  paskyros, senesnės nei 30 d.: …", "Iš jų patvirtinti asmenys: …", "Iki suvestinės Seimo nariams trūksta … dalyvių." (`AppealUi`
  `Sides.*`, `Side.Invite`, `Side.Invite.Copied` ("Nuoroda nukopijuota."), `Side.Early`, `Threshold.ToGo.*`).
- 6.2: the passkey button's line while it cannot work yet, "Palaukite, puslapis dar kraunamas." (`UiText` `SignIn.PasskeyWait`).
- 8.10: the feedback texts.
- 9.5: the page answered when the site is too busy (503): "Svetainė šiuo metu užimta" and "Puslapių prašoma daugiau, nei
  svetainė spėja parodyti. Pabandykite po kelių sekundžių." (`PageText` `Busy.Title`, `Busy.Text`).
- 8.12.2: the reached threshold, "Riba pasiekta – …" (`AppealUi` `Threshold.Reached.*`, `Threshold.ReachedClosed.*`)
  and "Suvestinė Seimo nariams planuojama …" (`Threshold.Next`), also for the owner's look; the threshold hint's answer
  "Riba – dalyvių skaičius …".
- 8.12.2: "Projektas jau buvo suvestinėje Seimo nariams – balsuoti prašo …" (`AppealUi` `Threshold.Summarised.*`,
  `Threshold.SummarisedClosed.*`).
- 8.13, 8.13.3: "Ankstesnė projekto redakcija" beside a description; the list's reason "Yra naujesnė projekto redakcija", its lead,
  and the words on a newer version in the methodology, the check's sentence and the setting's help.
- 8.29.4: the moderators' words on text typed about a speaker no longer listed, or answered by one (`AppealUi` `DebateMod.Unlisted*`,
  `DebateMod.RepliedBy.Changed`).
- 8.15: texts applied in the `.resx` files with no native reading recorded: the registration form's lead and its "Kaip
  tai veikia" items; the shortened lines of the bill's page (`Side.Private`, `Reasons.SimilarText`,
  `Org.Section`, `Org.Form`, `Org.Mine`); the organisation's profile and code texts; the account's texts
  (`Sessions.Text`, `Data.Text`, `Data.DeleteWarning`, `Follows.Lead`); the sign-in hints (`SignIn.PasskeyHint`,
  `Invitation.Hint`, `Register.Fine`); `List.Lead`, `List.Counts`, `Agenda.Lead`, `Agenda.Source`; the feedback texts
  (`NotChat`, `MayReplyHint`, `IssuesMore`); the moderators' leads (`Mod.Lead`, `Mod.UnderThreshold`, `Mod.DateFlags`,
  `Mod.Surge`); the methodology's (`Method.Dates`, `Method.Privacy`, `Method.Organisations.Private`,
  `Method.Digests.PublicCopyValue`, `Method.Limits`, `Method.Lead`, `Method.Limits.Note`); `Digests.Items`.
- 8.16.2: the version histories' texts.
- 8.18: the vote's majority words "Dauguma už", "Dauguma prieš", "Nėra daugumos" and the hint "Kas yra balsavusiųjų
  dauguma?" (`ParliamentText`, `AnalyticsText`).
- 8.21: "Kreipimaisi" in the header, an MP's own list "Projektai, dėl kurių į jus kreipiamasi" (`PageText` `Nav.MpBills`);
  on that page the lead, "Laukia atsakymo", "Jūsų atsakymai", "Keisti" and "Oficialus pavadinimas: …" (`AppealUi` `MpBills.*`).
- 8.21: the menu's "Moderavimas": "Laukia peržiūros" and "Administravimas" (`PageText` `Nav.Queues`, `Nav.Administration`), and the
  account tabs' short word on a phone, "Saugumas"; the tabs "Organizacijos" and "Pranešimai" (`UiText` `Parts.Organisations`, `Parts.Notices`);
  the item "Veikla" (`UiText` `Menu.Activity*`).
- 8.37, 8.30.3: the contacts page (`ContactsText`, `UiText` `Menu.Contacts*`) and "Banko pavedimu" on `/parama` (`PledgeText`
  `Transfer.*`).
- 8.36: mentioning people: the list's groups, the link and the search under the writing box, "Paminėta:", "Paminėtas žmogus tai matys savo naujienose, jei turi
  paskyrą." (`AppealUi` `Named.*`), the refusals (`ProblemText` `mention.*`, `mp-mention.*`, `member-mention.*`, `ValidationMessages` `PersonMentions.*`), "Leisti mane paminėti kitų tekstuose" with
  its hint, the consent's sentence and the text on switching the profile off (`UiText` `PublicProfile.Mentions*`, `.Consent`, `.OffText`), the privacy notice's sentence (`LegalText` `Privacy.Data.Fact12`) and the methodology's sentence on it (`AppealText` `Method.Comments.1`); the line in MPs' summaries
  (`EmailTemplates` `Digest.Texts*`).
- 8.35: all of "Veikla" (`ActivityText`): the views "Naujienos", "Mano veikla" and "Ką seku", what each piece of news is called, the folds "Dar {n} įvykiai" and "Dar {n} įrašai" with "Ankstesni – projekto puslapyje →", the empty pages; "Kitų komentarų dar nėra." and "Šio komentaro nebėra." (`AppealUi` `Comments.NoneOther`, `Comments.Gone`); to an MP `News.Hint.Mp`, `News.None.Mp`, "Jūsų inicijuotas", "Komentaras po jūsų atsakymu", "Jūsų pasiūlymas", "Jus paminėjo", "Paminėtas jūsų pasiūlymas"; "Neskaityta" and "{n} neskaityti" on what has not been seen, "Rodyti tik neskaitytas" and "Neskaitytų naujienų nėra." (8.35.4); "Svarstomi projektai, kurių nesekate", the sentence under it and "Visi svarstomi projektai →" (8.35.1), with the sentence about it in the privacy notice (`LegalText`, "Sekimai") and the export.
- 8.23.10: "Jūsų vardas bus matomas prie šio komentaro. Patvirtinkite, kad sutinkate." (`ProblemText` `agreement.name-unconfirmed`; the site's pages ask instead of showing it).
- 8.21: the footer heading "Naršyti" (`PageText` `Footer.Browse`). If no: "Puslapiai", "Skyriai" or "Lietuva 2.0".
- 8.22.5, 8.11.5: the link-preview and share-link texts, "Dalintis", "Nuoroda nukopijuota.", "Nuoroda su jūsų kvietimo kodu nukopijuota." and "Nepavyko nukopijuoti. Nuoroda:"
  (`PageText` `Share.*`) among them; what a shared list is called and its picture's lines (`PageText` `Preview.List.*`).
- 8.23.1: the terms "Komentarai" and "komentaras".
- 8.4, 8.24, 8.19.4 (looking at every email in Mailpit, 2026-11-20): wording moved, none added. The gathered email's
  parts (`Gathered.*.Line`) no longer end a line with a bare address: the address goes on its own indented line under
  the label that the single email uses ("Projektas: …", "Balsavimo rezultatai: …", "Šaltinis: …"), so a followed
  member's argument or comment is also linked as "Projektas" (`Gathered.Member.Line.*`). The feedback notice reads
  "Naujų atsiliepimų: {0}. Juos rasite (reikia darbuotojo prieigos rakto): {1}" (`Feedback.Notice.Body`; the address was
  inside the sentence). The MP's change, extra-recipient and new-link emails put the sentence that follows the link on a
  new line (`MpMail.NotYou`, `MpMail.extra-confirm.Body`). Existing wording the look turned up, not changed, against the
  rule that nothing is worded as new: "nuo šiol" in `MpMail.extra-confirmed.Body` and
  `Organisation.confirmation-withdrawn.Body`, "dabar" in `Notice.mp-linked.Body`.
- 8.24.1: the stop page's texts ("Nebegauti laiškų", its sentence, button and confirmation).
- 8.33.2: "Pasiūlymą dar galima pateikti iš naujo: priimant projektą dėl jo būtų balsuojama, jei jį paremtų bent penktadalis Seimo narių."
  (`AppealUi` `Proposal.Again`, `EmailTemplates` `Follow.Proposal.MayReturn`).
- 8.25.1: the public-profile consent text (`UiText` `PublicProfile.Consent`); for a profile on under an earlier text, the
  account page's line "Sutikote su ankstesne šio teksto versija. Perskaitykite galiojančią ir patvirtinkite.", "Skaityti
  galiojantį tekstą", "Galiojantis sutikimo tekstas", "Perskaičiau šį tekstą ir sutinku", "Sutinku" and "Sutikimas su
  galiojančiu tekstu išsaugotas." (`UiText` `PublicProfile.Consent{Outdated,Read,Title,Check,Accept,Accepted}`), and the refusal
  `profile.not-public`. The consent text's last sentence ("Išsaugodami įjungtą profilį sutinkate su tuo.") reads oddly beside
  "Sutinku"; for the reader to word.
- 8.25.9: the party box's sentence (`UiText` `Party.PublicText`), the page's line "Palaikoma partija: …", `Party.Text`.
- 8.21, 8.12.5: the menu and the lists: "Daugiau", "Kas šiame puslapyje?" (`PageText` `Nav.More`, `Page.What`), the views
  "Artimiausi", "Svarstomi", "Pasiūlymai", "Baigti", "Pasiūlymai projektams" and its lead, "Ieškoti pasiūlymų", "Tokių pasiūlymų nerasta.", the order "pagal sprendimo datą", the bar's name "Apatinis meniu" (`PageText` `Nav.Bar`), the tag "Aktualus", "Pavadinimas ar numeris", "Visi
  svarstomi projektai: …", "Visi baigti svarstyti projektai: …", "Rasta tarp svarstomų projektų: …", "Rasta tarp baigtų
  svarstyti projektų: …" (`AppealText` `List.*`, `ProposalList.*`, `Interest.ToAll*`); a row's "4 argumentai" (`AppealUi` `Row.Arguments.*`).
- 8.28: the lines' and the steps' texts, "Profilis išsaugotas." (8.28.2, 8.28.3, 8.28.5); "Kur ką
  rasti"'s group names "Meniu" and "Puslapio apačioje"; the form's "Nieko neišsaugota: pataisykite pažymėtus laukus." and `party.none`,
  "Pirmiausia pasirinkite, kurią partiją palaikote." (`UiText`, `ProblemText`).
- 8.29.4: `/seimo-duomenys` says of a stenogram e-seimas gave empty or cut off "gautas ne visas dokumentas" (`ParliamentText`
  `ImportLog.Cause.incomplete`).
- 8.29.3: "Kalbėta apie visą darbotvarkės klausimą. Kalbos rodomos prie balsavimo:" and "Kalbėta apie visą darbotvarkės
  klausimą, ne tik apie šį balsavimą." (`ParliamentText` `Debate.Elsewhere`, `AppealUi` `Debate.WholeItem`).
- 8.29.3: "Pristatė" and "Kiti kalbėtojai" above the speeches, and the sentence "Pirmiausia rodomi klausimą pristatę pranešėjai." in
  "Kaip tai parengta?" (`AppealUi` `Debate.Presenters`, `Debate.Others`, `Debate.How.Answer`).
- 8.29.5: "Kas pasakyta Seimo posėdžiuose", "Balsavimai su kalbomis: … · kalbų santraukos: …", "Vėliausias: …", "Rodyti
  kalbas", "Slėpti kalbas", the section's first line and "Kalbų santraukų šiuo metu nėra." (`AppealUi` `Debates.*`).
- Appendix A: the summary email's texts, above all "Iš nurodžiusių, kad palaiko {party}:" with the party's name not
  declined.

## Awaiting the lawyer

The terms, the privacy notice and the consent texts are kept correct as drafts as the site changes; the lawyer reads
them all once, before going live.

- **6.5 Consent texts.** The positions consent texts (`UiText` `PositionConsent.Text`, `LegalText` `Privacy.Positions.3`)
  read together with the rule that writing an argument needs no consent (8.2): an argument is the author's own
  deliberate publication, public with name and chosen side, and withdrawable. The consent covers "Man svarbu" marks as
  well as sides: is a private mark on an argument, given on either side, special-category data as a side is (the design
  treats it so)? Is a permit from the State Data Protection Inspectorate needed? The dialog's three sentences (`AppealUi`
  `Consent.Short`) leave to the whole text, one press away, that these are special-category data, that marks and supported
  proposals are covered too, and that withdrawing deletes them: is that enough for explicit consent?
- **8.34 Phone notifications.** Apple, Google and Mozilla get the device's address and an encrypted message: are they the site's
  processors or the person's own providers, and what does the notice have to say of a transfer outside the EU? Is turning
  them on enough consent for a bill's title on a locked screen (following a bill is not a side on it), and for what became of a proposal the person supports, told
  without the proposal's title?
- **6.2 Confirming one's identity.** The legal basis for receiving the personal code and keeping a keyed hash of it (consent by
  pressing the button, or another; and, by hand, asking to be confirmed), whether the provider (SK ID Solutions) is a processor or a controller of its own, and
  whether the consent to store positions covers counting them among the confirmed persons'. If the basis is consent: may a
  confirmed identity be a condition of speaking for an organisation (it can be withdrawn at any time; the person then no longer speaks for it). The confirmed name: is the unticked box, which
  says where the name will be shown, enough for publishing a person's real name beside arguments that show a political opinion and on their public profile, or is a separate consent with its text's
  version kept needed; and may the name stay, without its mark, once the confirmation is removed. The notice's part "Tapatybės
  patvirtinimas" shows only while confirming is offered: if it is ever switched off with confirmations left, the part has
  to stay until they are gone.
- **8.30 Pledges.** The privacy notice does not yet name the pledges (Not built): the purpose (writing about one
  campaign's outcome and, when it is reached, reminding until the pledge is fulfilled), what is kept (an address, an
  amount, a kind, months; a member's account), the legal basis (consent given on the form), and how long: deleted at an
  unreached closing; after a reached one, when the pledge is paid in full and at most 90 days after closing (a monthly
  pledge: its months plus 30 days); a day after an unconfirmed request; and, for a member whose pledge received money,
  the day of first support kept with the account for "Rėmėjas" (8.25.10). It also says a signed-in member's support without a pledge is linked to the account for that campaign (until the
  account goes), and names Paysera, which receives
  the payments made through it (8.30.5), as a recipient (owner, 2026-12-05). Are pledges
  and the outcome email with the Paysera link within the VšĮ's support-recipient rules (1.2%, receipts), and does the page's
  wording need anything for that? The page's Lithuanian copy still needs a native speaker's reading.
- **8.4 Summaries.** Before the first real send: are the summaries citizens' appeals, not marketing, and what does the
  notice say? The party support consent states the party group minimum as it holds when given; a later lower value
  changes what it described (under "Awaiting the owner", 8.4).
- **8.14 Organisations.** Is passing a statement to MPs lobbying under the Law on Lobbying Activities, and who declares
  what? The DPIA covers representatives, confirmation by email and the invitation counter.
- **8.22 Terms and privacy notice**, one reading of all of them. What a member publishes or allows (comments, "Sutinku"
  under the name, the public profile with "Apie mane", being followed): the terms `Terms.Purpose.2`, `Terms.Publish.2`,
  `Terms.Publish.5`, `Terms.Publish.6`, `Terms.Moderation.1`, `Terms.Moderation.2`, `Terms.Leave.1`; the privacy notice
  `Privacy.Data.Fact2.Value`, `Privacy.Data.Fact5.Value`, `Privacy.Data.Fact7.Value`, `Privacy.Data.Fact12.Value`,
  `Privacy.Rights.Fact3.Value`, `Privacy.Rights.Fact5.Value`. A change to a `Terms.*` text is a new terms version
  (8.22.2); `Terms.Summaries.1` is slightly off (under "Awaiting the owner", 8.22).
- **8.22 Legal bases.** The legal basis of the technical logs. The legal basis of the usage statistics (8.27: IP
  address and browser hashed with a salt kept until the day, month or year ends; counts only; `Privacy.Basis.Fact2.Value`
  is "[bus įrašyta]"), and whether e-privacy Art. 5(3) applies (EDPB Guidelines 2/2023 bring tracking by IP address
  under 5(3) when the address goes to a third party to track across sites; ours is first-party, on one site, and keeps
  nothing beyond the period). If 5(3) applies, the counting stops or asks consent; never a banner by default.
- **8.11.2 Follower numbers.** How many follow a bill, an MP, an organisation or a member is public, who follows is not:
  `Privacy.Data.Fact6.Value`, checked with `Terms.Purpose.2` (following as what an account is for), `Terms.Leave.1`
  (deleting the account lowers the shared numbers, follower numbers among them), `Privacy.Rights.Fact5.Value`
  (unfollowing), and the methodology's `AppealText` `Method.Privacy.1` and `Method.Privacy.Follow` (`/metodika#following`).
- **8.23 Comments.** Comments carry no side and need no consent, as arguments (8.23.1). The methodology's "Kas matoma
  viešai, o kas ne" (`AppealText` `Method.Privacy` and its part) and the positions consent texts say that "Man svarbu"
  stays private (it tells the side) while "Sutinku" on a comment is public under the name and tied to no side. 8.23.10:
  is GDPR Art. 9(2)(e) the ground for a public "Sutinku" (opinion data the person makes public themself), and does the
  inline sentence suffice?
- **8.25 Public profiles.** A profile gathers one person's published opinions in one place, by their choice, and "Apie
  mane" can state a political opinion or membership. 8.25.1: the "Viešas profilis" consent text (kind `public-profile`,
  `UiText` `PublicProfile.Consent`, its own version) says the page is indexed, that others may follow and that the number
  of followers is shown; the privacy notice says a search engine's copy outlives switching the profile off. 8.25.5: the
  sentence "Atskiro sekėjo užblokuoti negalima…" is not in the form. 8.25.6: one reading of the profile, consent and
  terms texts. 8.25.9: the party shown, `UiText` `Party.PublicText` and `Party.Text`, `Privacy.Data.Fact7.Value`,
  `Privacy.Data.Fact12.Value`, `Privacy.Rights.Fact3.Value`, `Terms.Publish.6`, `Method.Privacy.Follow`.

## Decisions needed

| Decision | Options | Needed |
|---|---|---|
| Telemetry backend | A hosted free tier with EU storage, or self-hosted. | Before going live |
| CDN and DDoS protection | Bunny (EU) or Cloudflare. | Before the first public campaign |
| MP photos | Use the Seimas photos if their terms allow; the profile shows initials. | Any time |
| AI provider for pre-screening | Pre-screening of users' texts by AI needs an EU-region route first: the first-party Claude API has no EU-only processing. Pre-screening is rule-based. | Before any AI pre-screening |
| Comments under MPs' responses (8.23.5, 8.5.6) | Keep `Comments:OnResponses` on, as on the trial; or switch it off. Decided with what the trial showed and after talks with MPs' offices. | Before real MPs are on the site (with the introduction letter, 8.19.5) |
| A follow and a future delegation (1.1) | **Proposed:** a follow never becomes a delegation by itself; delegation is its own explicit act, and existing follows are not converted (people follow those they disagree with, to watch them). A constraint on delegation's design. | When delegation is designed |
| Legal reading of the terms, privacy notice, consent texts and usage statistics | One reading of all of them; the questions are under "Awaiting the lawyer". | Before going live |

## Risks

| Risk | Mitigation |
|---|---|
| MPs' mail system filters the summaries, or MPs see them as spam | Introduction letter, low and capped frequency, both sides in every email, one-click stop, no tracking, discussions with offices before the first send. |
| A campaign registers many accounts to inflate one side. With email-only registration this costs nothing, so it is the main weakness of the numbers | Registration by invitation (`Registration:RequireInvitation`), one account per normalised address, disposable domains refused, the 30-day count beside a bill's numbers on its page, in the summaries and the statistics, surge note, moderator hold; the counts of confirmed persons beside the totals once confirming is switched on (6.2, 6.6). The numbers stay a signal, and say so. |
| The agenda documents change layout or are late | An alert when reading fails, days entered by staff, "Planuojama …" wording, no extra emails when dates move. |
| A campaign's volume can exceed a shared mailbox's daily cap (plain SMTP, 9.6: about 1 000 or 3 000 emails a day per mailbox, bulk mail unwelcome) | Three streams with their own mailboxes, so notices cannot stop sign-in codes (8.19.3); a daily ceiling per stream set under the cap, with the excess waiting in the outbox; codes sent first; a provider's refusal for its limit pauses the stream and suppresses nobody (8.19.6). Before a public campaign, sign-in codes move to a transactional provider. |
| Open-data service outages | Raw responses stored, retries, pages show the last import time, imports resume. |
| Someone who knows a person's address uses up its daily codes | A known browser (8.20.2) keeps its own five codes an hour and ten a day, counted separately, and a code only it can use; a passkey is not affected. What stays possible: keeping a person from signing in by code from a browser they have never signed in with, and keeping a new address from finishing its registration (a pending account has no known browser). Nothing leaks either way. |
| A leak of positions | Minimised data, no position in logs or admin screens, encrypted backups, impact assessment, our own security check, incident runbook. |
| Moderation load for a volunteer team | One record per bill and moderation after the fact (nothing waits for approval but flagged or reported arguments, 8.12.3); plain-text members' texts whose length is one setting (`Texts:MaxLength`, 2 000 characters for arguments, statements and responses; lowering it needs no deploy, 5.6, 8.2); rule-based pre-screening; hourly rate limits per account; limits per person per bill ready to switch on (off, 8.2). Comments: never in the moderators' list unless reported; pre-screening refuses a comment with personal data instead of holding it; no replies to replies; "Sutinku" carries no text; an hourly limit of their own and a ceiling per person per text ready to switch on; a switch per kind that stops new comments at once. What stays: insults, spam and spam links in comments (links are allowed, 8.23.3) reach a moderator only by a report. |
| MPs see "Komentarai" under their answers as a place of abuse: a pile-on under an answer, the expectation that the MP answers every comment, offices less willing to answer at all (8.23.2) | The switch for responses (`Comments:OnResponses`, decided again before real MPs are on the site); the MP's account and office comment only as the MP under its own response, never pressed to; no email to the MP about comments; nothing counts or lists comments an MP left unanswered; reports and moderation on the page; writing restrictions. |
| One person's arguments and comments gathered into a picture of their political views (8.25) | A public profile only by the member's choice, said in the form before saving, indexing included; the address retired (410) when the profile goes off; no page, id or link for anyone else; nothing on a profile about sides, "Man svarbu", what the person follows, counts of their texts or rankings. What stays: a member who chose a profile can be collected by anyone who visits it. |
| A followed member watched and pressed (8.25.5) | The profile switch is the consent to being followed and ends every follow at once; only the number of followers shows, nobody (the person included) is told who follows; harassment in comments answered by reports, hiding and the writing restriction. What stays: one particular follower cannot be blocked without showing followers. |
| The product drifts from "people tell MPs" towards a social network (8.25, 8.11.2) | A number of followers on every thing that can be followed, members included, stands only on the thing's own page and no person or organisation is ranked, sorted or listed by it (bills may be ordered by it); who follows is invisible to all but the follower; summaries carry no follower number. What stays: a visible count invites collecting followers, which is what a social network rewards. |
| MPs' follower numbers read as a popularity score or a scorecard (7.1, 8.11.2) | No ordering (no list sorted by it, no "most followed", no number in list rows), no comparison (no total per faction or party, nothing set beside another MP's number), and the note that these are self-selected users who asked for emails, not supporters and not a representative poll. What stays: anyone can open profiles one by one and build the table elsewhere; the site does not make it. |
| A bill that ended without a vote the rules know stays open until its e-seimas status says so, read weekly; for some rejections it never does (3 of 21 checked; 8.1 step 6, 7.2). | A moderator can close the record by hand. Look at the wordings of new rejections now and then and add those that repeat. Analytics covers bills closed by an adoption-stage vote (8.26.2). |
| A member's comparison kept in server memory (8.26.6) reveals their sides to anyone who can read the web process's memory | Kept only in memory, never in a table, a log or the browser, bounded to 10 000 members and dropped after 12 idle hours, at sign-out, account deletion and withdrawal of the positions consent; the same exposure as the sides themselves in the database. |
| Running costs outlive enthusiasm (the old platform's fate) | One VPS, no paid infrastructure beyond email and backup storage. |
