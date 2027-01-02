# Building the interface

Read before changing a page, a component or an island. The rules behind it are design 8.15 (explanatory text), 8.16 (surfaces) and 8.21 (navigation).

- **A visitor gets no WebAssembly (owner, 2026-11-28).** On a server-rendered public page an island is placed with
  `@rendermode="Islands.Mode"` (`@inject Lt2.Web.Services.Islands Islands`), never a literal `InteractiveWebAssembly`: in a
  signed-in session it runs in WebAssembly, for a visitor it is the same component rendered as plain HTML, so what it shows
  a visitor (a sign-in link, how to report, the texts, a plain "Rodyti daugiau" link) must work without it. Such a page's
  `<NeedsScript />` stands under `@if (Islands.On)`. `VisitorIslandTests` (integration) checks the public pages.
- **Island controls stay disabled until the island is interactive** (`InteractiveBase<TText>.Locked`, or `!RendererInfo.IsInteractive`),
  fields included, and the page carries `<NeedsScript />`; a button that only shows a popover ("⋯", a hint's trigger) works
  without script and stays enabled. `tests/Lt2.E2E/IslandsBeforeStartTests.cs` walks the pages with the
  WebAssembly runtime blocked; add a new island page there. A disabled control is dimmed (opacity 0.6), except the side
  buttons (`.sides`, design 8.12.1, owner 2026-11-18): their pair carries `aria-busy` while `Locked` (and, in a front page
  row, until the member's answer is read), which keeps them in full colour with the "wait" cursor and a sheen (lt2.css,
  "Waiting"); dimmed only without script.
- **A bill's page is one grid** (`.bill-grid`, design 8.12.1, owner 2026-12-28): its parts stand in the markup in the order a phone
  shows them, with no CSS `order`, and named classes place the first ones in two columns on a wide screen (explicit rows; margins,
  not a row gap); the right one holds only `.bill-grid__sides`, sticky by its foot with a least height, so it works in any window without script. The voting
  repeated under the two columns and all after it share one `.stack`, in which `.ask-again` is sticky, slim on a phone and in a low window; `.bill-page` on the page's box keeps its `.list-head` and `.tl-date` from sticking. The votes and the summaries, short lists both, stand side by side in `#bill-lists.lists.lists--two`, the
  front page's lists' own classes. A new part of the page is full-width unless it gets such a class. A vote's page is `.vote-grid`
  (design 8.18): two equal columns, `#vote-subject` over `.vote-grid__result` at the left and `.vote-grid__votes` (`#vote-factions`, `#ballots`) at the right; `#debate` and `#debate-elsewhere`, before the votes in the markup as on a phone, are full-width in the third row, and a new full-width part is named there.
- **A server page's reads stop with its request.** The server's clients (`Server*Api`) are registered with `AddServerApi`
  (`Services/RequestCancellation`): a call that passes no token reads with the GET's `RequestAborted`, and a read stopped
  that way ends the render with `RequestEndedException` (answered 499 by `PageLoad`, nothing logged as an error; 503 when the page's time ran out), never
  with a page rendered without its data (`ComponentBase` ignores a cancelled task). Register a new server client the same way;
  a page that reads outside them wraps the read in `RequestCancellation.ReadAsync` (`Home`). `PageCancellationTests`.
- **A page's public reads are shared for 5 seconds (design 9.5).** The same registration answers a read on
  `SharedReads.Methods` from `Services/SharedReads.cs` while a page renders. A new client method that answers everyone alike
  goes on that list (and `SharedReadsTests` then asks it as several people, so give it its arguments there); one that looks at
  who asks never does. A parameter with the bill's number is called `number`, so a write about that bill ends the answer; a
  write that changes nothing a page shows anyone else carries `.WithMetadata(ChangesNoPage.Instance)`.
- **One way to do each thing in the interface.** An interactive component inherits `InteractiveBase<TText>`
  (`Lt2.Web.Client/Components`; `TText` is its resource marker; every API client it injects needs its `Http…Api` in
  `ClientServices.AddLt2HttpApiClients`, because the browser builds the island from those, not from the server's
  implementations: a missing one prerenders fine, never starts, and shows as "No root component exists with SSR component ID N"
  in the console when the page is left; `ClientServicesTests` fails on it, `BrowsingConsoleTests` walks Back and Forward). On
  the server those clients only read: a write there throws (`BrowserOnly`, the interface's default), so an island writes only from the
  browser (an event, or a lifecycle method behind `RendererInfo.IsInteractive`). A new server-rendered form that writes
  (`[SupplyParameterFromForm]`, as the feedback form and the MP mail pages) goes on `ServerWriteTests`' list, calls its
  endpoint's handler and applies its checks through `ServerWrites.RefusalAsync` (policy, validator), and its page carries
  the endpoint's rate limit. `RunAsync` for every action (one at a time, failures
  become the message, a timeout too), `StartReadAsync` (one call) or `StartReadOrNullAsync` (several gathered) for a read in
  `OnInitializedAsync` (in the browser a read lost on the network or timed out becomes the message and the island keeps what it
  has, never Blazor's error bar; on the server it passes; `StartReadTests`), `Succeeded`/`Show` for an answer, `Valid` for the shared validator, `IsSignedInAsync`, and
  `ErrorClass`/`Invalid`/`DescribedBy` with `<FieldError For="input-id">` for field errors. A text with placeholders is
  `L.Format(key, …)`; numbers and dates are `Display` (`Number`, `Day`, `DayTime`, `Today(TimeProvider)`), on the
  server pages too. The browser has no ICU data (`InvariantGlobalization`): client code never formats through the
  culture, compares or sorts text by culture (`StringComparer.Ordinal`) or normalises it; Lithuanian collation
  (`BallotList`) runs only on the server; `BrowserGlobalizationTests` (architecture) reads the compiled client, contracts and vocabulary; the moderators' contact address is `Configuration.ModeratorContact()`. A link to a part of the
  same page carries the page's path (`/metodika#following`, never a bare `#following`): the pages carry `<base href="/">`, so
  a bare fragment leads to the front page; `NavigationTests` (integration) walks the served pages and fails on one. Under every member's text (argument, statement, MP's response, comment) the
  actions are one action row (design 8.16.1, the designer's proposal of 2026-11-17): `<div class="act">` holding the toggles
  ("Man svarbu", `CommentThread`'s "Komentarai" summary, "Sutinku" as `.act__item`) and `<MoreMenu>` ("⋯", the browser's
  popover, placed by `js/lt2-menus.js`, which also opens it again when a starting island replaces it) whose `button.menu__item`s close it (`popovertargetaction="hide"`) and open their form
  below the row as `div.act__panel`. In a menu, `VisitorReport` takes `InMenu` and styles its native disclosure as a
  `.menu__item`, so visitors can read the reporting instructions without script. The host sets `HasItems` from the
  actions it offers so an empty menu renders no trigger or popover. `CommentThread` renders `details.discuss` (summary
  only) plus `.discuss__panel`, which
  the row lays below itself. **A moderator's actions on an item (design 8.3, "The screen", owner 2026-11-17)** are always
  `<ModerationMenu>` (`Lt2.Web.Client/Appeals`): the host passes its offered actions in order as `ModerationChoice`s (element
  id `…action-{action}-{id}`, the label, a `Group` heading for a bill's record, `Apart` for hiding or blocking) and the
  `Primary` one (none when nothing stands out); it renders that button and "Kiti veiksmai", both `btn--plain` (`button.menu__trigger`,
  the same popover as "⋯", never disabled; items disabled until the island runs; `data-action` on every button for tests),
  and the chosen action's form opens in place of the row with its title as `<ActionHeading>`, which takes the focus.
  `ModerationActions`, `CommentModerationActions`, `OrgModerationActions`, `ResponseModerationView` and
  `ProfileModerationView` use it, and the three hosts of one item (`ModerationActions`, `CommentModerationActions`,
  `OrgModerationActions`) inherit `ModerationHostBase` (the open action, the statement, the confirmation, the administrator,
  how restricting, locking and the item's own actions end); an administrator's menu there also holds "Užrakinti autoriaus paskyrą" last (design 8.3: where the
  author can be restricted, and on a reported profile; `<LockAuthor>` is its form, with the passkey asked again on the same press; the host asks
  `MyAccountState.IsAdministratorAsync` once per page, never while prerendering); E2E tests choose an action with `E2ESteps.ChooseAsync`.
  A moderator's statement field is labelled by who reads it (design 8.3): `Mod.Statement.Author`, `.Public` or `.Staff`,
  the last two with a `field__hint` under the label (`Mod.Statement.Public.Hint.*`, `Mod.Statement.Staff.Hint`) in the
  textarea's `aria-describedby` (features.md, "Who reads a moderator's explanation"). Icons are `<Icon>` (inline SVG, currentColor). A link to copy is
  `<CopyLink>`; "Atkurti" is `<RestoreForm>`; a queued argument is `<QueueReasonItem>`, a queued statement
  `<StatementQueueItem>`; the two buttons that take a side are `<SideButtons>`; the positions consent before a first side, a first "Man svarbu" or a first supported proposal is `<PositionConsentDialog>` (on `<ModalDialog>`, the site's one dialog: the host renders it to open it and calls `ShutAsync` before taking it away, so the focus goes back; `ForMark`, `ForProposal`; `ForAccount` on the account page, for a consent to an older text), which records the consent itself and then calls `OnGiven`, where the host completes the press, and tells the page's other parts (`MyBillState.TellConsent`, heard with `ConsentTold`); a side is sent through `SideWrites` (scoped), so both pairs of a bill's page wait for one press; the bill page's islands
  share the caller's answers through `MyBillState`, the timeline's (the front page's, `/darbotvarke`'s and `/projektai`'s) through `MyAgendaState` (its `Changed` event tells
  the others after a member's action; a list row is one island, `MyAgendaItem`, that asks only for its own bill, and the
  state gathers the numbers asked in the same turn into one request, so no island carries the page's list of bills), the rows of `/projektai/pasiulymai` through `MyProposalState`; the proposals' island tells the lines beside the sides' numbers what it read (`MyBillState.TellProposals`). These states, `CommentState` and `MyAccountState` keep the person's own answers for one
  page only: in the browser a scoped service lives as long as the tab (enhanced navigation keeps the app), so each forgets them
  when `PageScope.Number` moves on (another path or query; owner, 2026-11-28: Back to the list showed the old sides). A read
  through them that is lost on the network or times out answers null, as a refused one does, and is not kept (`SharedRead`):
  every island awaiting it keeps what it shows, none reaches the error bar, and the next read asks again. A new
  state that keeps the person's answers does both; a state that keeps them by bill keeps them in a `PageCache`. The
  person's own answer on a bill and the writing restriction, read while the server prerenders, are carried into the page
  once for all its islands (`MyBillState.CarriedMine`/`CarriedRestriction`, and for a moderator `CarriedModeration`, a persistent service registered in
  `AddLt2ClientComponents`; in the browser it and all it is built from are singletons, because Blazor restores a carried value
  into the root provider's instance, `ClientServicesTests`); an island never persists them itself (`[PersistentState]` on its own copy would put the texts
  into the page once per island). What an island carries from the server is `[PersistentState(AllowUpdates = true)]`: a state that comes with an enhanced navigation while WebAssembly runs reaches only such a property, and the island would otherwise read again what the server rendered; not where the value fills a form once on start (`MyProfile`, `IntroductionAdmin`, `PledgeAdmin`), and an island that grows its list in place takes the carried value only until it starts (`RecordReasons.CarriedColumns`); `CarriedStateTests` (architecture). **An action never reloads the page (owner, 2026-11-17):** on a bill's page the island
  that acted calls `MyBillState.Announce` (`byModerator` for a moderator's action) and the others read their part again
  (`Changed`), through the state's shared reads (`RecordAsync`, `MineAsync`: one request each for all the islands) and only
  for what neither answer carries; what is new to the reader (design 8.11.8) is `MyBillState.News`, set once per page by `WhatsNew`,
  with "Rodyti tik neskaitytus" as `OnlyNew`/`Keeps` and `NewsChanged` telling the islands; the voting sheet and its repeats before and after the arguments are islands on `LiveRecordBase` (`BillSides`,
  `BillSidesAgain`) that take the bill's live answer (`OnLiveAsync` reads more after it: `BillSides` asks
  `…/record/digests/next` when the threshold is first reached on the page); where the server's part of a page changes (a moderator's
  action, an organisation's profile, an MP's response) the island calls `Navigation.Refresh()`, which reads the page again in
  place and gives the islands new parameters (`FollowButton` takes its count from them again). A full load
  (`forceLoad: true`) is only for a changed session (signing in or out, a passkey or staff session started in place by a
  `<PasskeyStep>` without `Confirmed`, a take-over, the terms, deleting the account). A list whose items
  hold state or re-sort is keyed (`@key`), and an element id is unique on the page (a component shown twice takes an
  `IdPrefix`).
- **A version history shows what changed (design 8.16.2, owner 2026-11-18).** Each version of a text is
  `<TextChanges Old="the version before" New="this one" Class="…" />` (`Lt2.Web.Client/Components`; on server pages
  `<Lt2.Web.Client.Components.TextChanges …/>`): `TextDiff` (Lt2.Vocabulary) compares the two
  laid-out texts line by line and word by word; the component renders `<ins>`/`<del>` (neutral, `.text-changes` in
  `lt2.css`) with hidden "pridėta:"/"pašalinta:", keeps paragraphs and lists, and puts the text before the change whole under
  "Rodyti tekstą prieš pakeitimą" (`details.more`; the text after it is already on the page). The oldest version (`Old`
  null) and an unchanged text show whole, with no disclosure. The text in force opens its
  history with its own changes. Every history lists the newest first; a short value (a name, a website) stays "A → B".
- **Styles, scripts and fonts as sent (design 9.5).** Write comments freely in `lt2.css` and `js/`: a Release build takes
  them out (`src/Minify.targets`, NUglify: comments and whitespace, and in a style sheet values written shorter, `#ffffff` as `#fff`; a file it cannot read fails the build). A changed
  font file needs a new name, ending in the first eight digits of its SHA-256, in `fonts/fonts.css` too
  (`StaticAssetTests`); its stand-ins there (`"Sofia Sans, Arial"` and the like) keep the text from moving while it loads,
  so use the `--font-*` tokens, never a family's name. The logo that turns is `<TurningLogo />`; `js/lt2-logo.js` decides
  whether it does (on phones too; never for a reader who prefers reduced motion).
- **Colours and shapes (design 8.16.3, owner 2026-11-18).** A side is coloured only through `--for` (the light theme's
  link green) and `--against` (its matching red; brighter in the dark theme, `#217740` / `#b4433f`, at least 3:1 on its
  sheet and ground), with `--on-vote` (white) for a word on them; a shape in a side's colour gets no light edge round
  it (owner, 2026-11-18: brighter dark colours instead), the side buttons are light: a 2px outline in the
  side's colour, the tint only on the chosen one; so are the split bars, tints with no outline (design 8.16.3). The threshold's fill is `--progress`; a mark of the current place (menu, drop-down, tabs) is `--link`.
  Every token is set for both themes in `lt2.css`; text keeps 4.5:1 and a control
  3:1 in both. Buttons are straight (no cut); the cut corner is only `.sheet--cut` and `.portrait`. The follow
  control is `.btn--compact` (drawn 24px tall, a 44px press target from its `::after`; only there). A followed thing's
  page wraps its header and body in `.stack--snug` (header 8px above the first part, the body a `.stack--loose`). A `.bubble` is
  a straight box with radius `--cut-s` and a tail pointing up to the name above it: the element right before a bubble
  is always the author's name line (only `NameMark` and `NewMark` beside the name), a stance goes above the name (`.said__side`), marks,
  an MP's faction and dates under the bubble; a bubble with no name above it takes `bubble--nameless` (no tail);
  an argument's or a statement's takes its side's class (`bubble--for`, `--against`, `--remarks`: an edge, on one grey, `--said`).
  Figures in a row (`.pair--keep`, `.totals`, `.analytics-figures`) are a subgrid of five lines at most, top-aligned: a
  figure with more lines needs the span raised.
- **What an action says is `<Messages Message Info />` (design 8.16.6):** it floats at the bottom of the window (`.toasts`,
  `.toast`), one at a time across islands, a confirmation going by itself after `Messages.Stays(text)`, an error staying
  until closed, or until any island's `RunAsync` ends without one (`Messages.HideErrors`); a form that closes calls
  `InteractiveBase.ClearErrors()`, never `Errors = NoErrors()` alone; field errors stay under their fields, and `InteractiveBase` adds the floating "Pataisykite pažymėtus laukus."
  (`Error.Fields`) unless the component overrides `NoteForFieldErrors`. `Inline="true"` keeps it in place for a note about the thing beside it
  (a queue item's done, a list that failed to load, the sign-in steps). Never write a form's `.note` or `role="status"` by
  hand, except a confirmation that replaces its form.
- **A part read in the browser shows `<Preloader />` until its answer (design 8.16.7, owner 2026-12-26)**
  (`Lt2.Web.Client/Components`): `Rows` for a list, `Kind="@Preloader.Cards"` for that shape. Never an
  "Įkeliama…" line by hand and never an empty place, except where the part may turn out not to exist for this reader (then
  nothing until it is there). It goes away when the read fails: `Stopped="@(Message is not null)"`, or a `_read` flag where a
  refusal has no message; the read goes through `StartReadAsync` so a lost one has a message, and its answer through `Succeeded` or
  `Show`, since a service's 503 is an answer, not an exception. Only the statuses that mean it (401, 403, a 404) show "refused" or
  "missing", and a failed list is never `[]` (`FailedReadTests`). After a removal the server acknowledged, take the item out of the
  list first, then read the list again. A read outside `RunAsync` (`InvokeAsync` from a state's event) goes through `StartReadAsync` too:
  a timeout is a cancellation, which `catch (HttpRequestException)` lets through. `ShowMore` shows its own while `OnMore` runs.
- **The menu's items come from one list (design 8.28.2).** A new item of the menu or the footer is one entry in
  `MenuSections.Items` with its name and its line (`Menu.{Key}`, `Menu.{Key}.Line` in `UiText`); the menu, the phone's
  bar, the footer and "Kur ką rasti" follow. Never write a menu or footer link by hand.
- **A new public, server-rendered page puts `<LinkPreview Title="…" Description="…" />` beside its `<PageTitle>`** (design
  8.22.5: the title without " · Lietuva 2.0", one or two sentences, never counts or a member's own text; `Path` when the page's
  own address differs from the requested path; a list of bills or votes gives `List`, its `ListPreview`, instead of a title). A page behind sign-in, a staff page or a token page puts none; such a path
  goes on `SecurityHeaders.IsPrivatePage` so it is not indexed. Only one `<HeadContent>` shows per page: a page with the
  preview has no other. A public page that is the same for every visitor and posts no form goes on `VisitorCache.Pages` (design
  9.5: visitors are answered from a copy kept 10 s) and into `VisitorCacheTests.Every_kept_page_is_the_same_for_every_visitor`.
- **Surfaces (design 8.16).** The ground carries what frames a page: title, lead, the way back, notices (`.note`), an
  introduction, a plain row of links. What a person comes to read or act on lies on a `.sheet`, one unit per sheet (an account screen is one `.sheet.stack--parts`, each part a `.part` under a thin line; a
  list, a table, a part of a bill's page, a form, a queue item); a sheet is never inside a sheet. A form or panel that
  opens inside a sheet is `.sheet--quiet`, and a quiet sheet never stands on the ground. A component used both inside
  and outside a sheet takes a `Panel` parameter and drops its own sheet inside one (`CommentQueueItem`). Filters and sort links of a list sit on the ground directly above the list's sheet, on every
  list page.
- **A list by day is the timeline's day blocks (owner, 2026-11-18):** `section.tl-day` (`tl-past` for votes) with
  `<TimelineDate>` (label, the date in words, the weekday and the day's count) and the rows in `div.tl-rows`; on a narrow
  screen the head is a band of its own (`PlannedDay`, `VotedDay`). A longer day grows by `<ShowMore>` like every list
  (owner, 2026-11-19; `AgendaPaging`: `?diena=2026-11-24:60`, 50 more a press). A vote's majority beside its numbers is
  `<VoteMajorityTag>`, with one `<MajorityHint>` beside the history of votes; the agenda's lists carry none (owner,
  2026-11-21).
- **The moderators' page is tabs (design 8.3, owner 2026-11-25):** `nav.project-tabs.mod-tabs#moderation-tabs`, two
  `.mod-tabs__group`s (work, reference) with a gap and a `--rule` line between them, one row that scrolls sideways under
  54rem; from 54rem it wraps, the reference group whole onto the next line when both do not fit, and the rule (each group's
  `border-inline-start`, the row shifted left and clipped by `clip-path`) shows only between two groups on one line. Each tab is `<a id="tab-{code}" href="/moderavimas?skiltis={code}">` with `aria-current="page"` on the open one; a work
  tab's count is the neutral `.tag.mod-tabs__chip` only when above 0, a reference tab's `.mod-tabs__count` in brackets, muted.
  In the running island a tab opens in place (`data-enhance-nav="false"`, `@onclick:preventDefault`) and replaces the address;
  never enhanced navigation. A list in a tab is its own component that reads its own list; a new action in one calls the
  cascaded `QueueChanges` after it succeeds, so the counts are read again. A new moderators' list is a tab, not a page.
- **A bill's title in a list row is `<BillTitleLink Href Title PlainTitle />`** (design 8.13.1; `Lt2.Web.Client/Components`; on server
  pages `<Lt2.Web.Client.Components.BillTitleLink …/>`): the readable title as the link (`Class`, default `tl-item__title`),
  alone, or the official title where there is none; the row's tags keep their line above.
  Every list row that shows a bill's title uses it; never write that link by hand.
- **A link to the Seimas's own site (lrs.lt, e-seimas) is `<OfficialLink Href Id Class>`** (design 8.13; `Lt2.Web.Client/Components`;
  on server pages `<Lt2.Web.Client.Components.OfficialLink …/>`): a new tab, `rel="external noopener"`. Never write one by hand.
  Links people wrote (organisations, comments, profiles) keep `rel="nofollow ugc noopener noreferrer"` and a new tab.
- **Every public list's heading row stays at the top of the screen (design 8.16.5, owner 2026-11-21):** a new public
  list sheet puts its heading (h2, or h3 in a side column) and any link beside it in `div.row.list-head` as the sheet's
  first child (`position: sticky`, the sheet's colour, a `--rule` line under it, CSS only). The lengths are declared on
  every `.sheet`: `--list-head` (the row's height; an h3 row's sheet sets it itself through `:has`) places the wide
  screen's sticky `.tl-date` under it, and `--list-landing` (plus `--list-wrap` under 54rem) is the `scroll-margin-top`
  of every element with an id after the row, so a new anchor in the list needs nothing. On a bill's and a vote's page the row does not stick (`.bill-page`, `.vote-grid`). Not for prose, a record's
  details, forms or the bill page's side columns. **A list page whose list's sheet has no heading of its own** sticks
  its page head instead: `div.page-head#page-head` with the h1, a direct child of `main` (so it stays while the page's content scrolls past), on the ground's colour with the
  rule; a label or crumbs above it stay outside, and the lead and the filters follow in `div.stack.page-head__rest`. Its
  margins assume `main`'s `.stack--loose` gap. `--page-head` (one line of title, through
  `main:has`) places the dates and the `scroll-margin-top` of every element with an id after it. **The menu's five lists** (owner, 2026-12-28) have
  `<PageHeading Title Hint>` instead, which scrolls away: what the page is goes into `Hint` (the "i"), not a lead, and the
  search and the filters follow in `div.stack.list-top`; the lists with views or `<ListSwitch>` have `div.list-tabs` round the heading, `<ProjectViews>` and the
  switch instead, right before the `.sheet` they stand on, whose first row is the form (`.sheet > .list-filters`). **What is fixed at the bottom of the window** counts in `var(--bar)`, the phone's bar. Under 54rem the head's h1 is `--fs-4`. **A list whose h2 stands on the ground above its
  filters and sheet, in one container with them** (the statistics' comparison), gives that h2 `class="ground-head"`:
  sticky within that container on the ground's colour, `--ground-head` its height for the landings after it.
- **A list's filter form (owner, 2026-12-04, 2026-12-05; design 8.18 "A list's filter form"):** one GET
  `form.list-filters` with `data-enhance` (applying keeps the reader's place; links to another page keep it only inside
  `data-keep-place`, as `ProjectViews` does, `js/lt2-navigation.js`): `<SearchBar>` (field, "Ieškoti" as a magnifier, "Išvalyti"
  when `ClearHref` is set), then `<FilterBox Id Active Tools>` (`Components/Appeals`): one `.list-tools` line, from 60rem beside the search, with the
  orders or ballots (`Tools`: `<SortBox Label Current Options>`, the closed "Rikiuoti: …" or, with a `Count` in each option, "Pagal balsą: …", on the right; its rows and `.part-box__list`'s share one look, a menu's) and the closed
  `details.more.filters__more` whose panel holds the other filters and its own "Rodyti" (`#{Id}-apply`), open with
  "Filtrai (n)" once one is set. The committee is `<CommitteeSelect>`, "Aktualūs" no box but the switch over the
  list, `<ListSwitch>` (`ListPart`: `aktualus=taip|visi`, `BroadInterestOnly`; a member's "Mano", `mano=taip`, `MineOnly`, its number in
  every part: the page's own `mine: true` read with a limit of 1), a closed `details.part-box` at the sheet's edge and, under 48rem, the same links as `nav.part-line` (ids end in `-phone`; CSS shows one of the two); what the part is comes from
  `ListPartWords.Explained` into the heading's `Hint`; on the MPs' and organisations' lists, without the switch, "Tik mano" is a box, `<MineOnlyBox>`. No `ChildContent` gives
  the line alone.
- **Lists of bills show one number a side and nothing under them (owner, 2026-11-21):** no count for accounts older than
  30 days in brackets, no note, no hint, no "not a representative poll"; those stay on the bill's page, the summaries,
  the statistics page and the methodology.
- **A member's name that links to a public profile has `<MemberBadge ProfileId="…" Name="…" />` before it** (design 8.25.4;
  `Lt2.Web.Client/Components`; on server pages `<Lt2.Web.Client.Components.MemberBadge …/>`): a round `span.initials` with the
  initials, `aria-hidden="true"`, colour class `initials--0…7` from the profile's public id, the `--badge-n-bg|ink` tokens in
  `lt2.css` (light and dark, letters at least 4.5:1). Pass `ProfileId` only for a member with a public profile (null renders
  nothing); never for an organisation or an MP. Put it before the link, not inside it, so the link's text stays the name. Size
  is relative to the text (1.6em); it is inline, so it wraps with the name.
- **Every "show more" is `<ShowMore>` (design 8.16.4, owner 2026-11-19)** (`Lt2.Web.Client/Components`; on server pages
  `<Lt2.Web.Client.Components.ShowMore …/>`): `div.row.show-more` with "Rodoma N iš M" (`Total`, status id `StatusId` or
  `{Id}-shown`) and `a.show-more__link`, a plain text link (owner 2026-11-19: not a button's look), to `Href`, the same page
  grown by the address (null: every row shown, no link). How much a press adds is one rule
  (design 8.16.4, owner 2026-11-19): the first page as each list states it, then a list of rows +50
  (`ListPaging.RowStep`), a list of members' long texts +20 (`ListPaging.TextStep`; `Lt2.Vocabulary/ListPaging.cs`); a list's own `Step` constant names one of the two, never a literal. Further links of the list (an
  older page) as its child content, plain `<a>` too. Never
  hidden rows in the page. On a server-rendered page that is all: enhanced navigation (blazor.web.js) fetches the link
  without a reload or a scroll reset (`VoteList`, `BillListPaging`, `AnalyticsList`, `ResponsePaging`, `BallotList`, the
  member page, the agenda's and the front page's days through `AgendaPaging`). In an island pass `OnMore`: once the island runs the link carries `data-enhance-nav="false"` and
  `@onclick:preventDefault`, and the island reads the next page from the API (`limit`, `cursor`), adds it in place and
  focuses the first item added without scrolling (tabindex -1, `FocusAsync(preventScroll: true)`), the `Href` still the grown address (`RecordReasons`,
  `CommentThread`). A link inside a running island must never be left to enhanced navigation: the island keeps its own
  state and the fetched page changes nothing. The words are "Rodyti daugiau", or "Rodyti daugiau argumentų / komentarų /
  atsakymų" for lists of texts that have their own "Rodyti daugiau".


**Explanatory text (design 8.15, owner 2026-11-15).** A screen shows its title, at most one short paragraph that says
what it is, the fields with their labels, and the action; every other explanation is one click away: collapsed on the
page, or on the methodology page (`/metodika`) or the moderation rules, reached by a short link to the part that says
it (the part must exist; give it an `id`). What always stays inline: what becomes public and under whose name, what
cannot be undone, a consent and what it covers, the invented-data notice, "not a representative poll" beside the
numbers on the bill's page, the summaries, the statistics page and the methodology (not under lists of bills), that
summaries are a trial and nothing is sent, status and error messages, labels, a field's hint needed to
fill it (format, limit), and what the design requires beside data (a description's label and date, the 30-day count,
a moderator's statement). **The one collapsing pattern** is the browser's own
`<details class="more stack stack--tight"><summary class="linkish small">…</summary>…</details>`: no script, so it
opens on server-rendered pages and in an island before it starts; an island never sets `open` from code (`js/lt2-disclosures.js`,
loaded on every page, gives a disclosure the person opened before the island started the same state once the island
has replaced the markup; on Back and Forward it reopens, before the paint, what the page had open when it was left (by id; owner, 2026-12-23), and a page reached by a link starts closed, but for the section the address names when its `<details class="props">` carries `data-opened-by-link` (a vote's `#debate`); a patch of the same page keeps open what was opened, by id; both scripts keep what they know per history entry (`navigation.currentEntry.key`; per address in a browser without it); `js/lt2-return.js`
keeps the reader's place on Back and Forward while enhanced navigation patches the page in, in memory only; owner,
2026-11-17; on Back to a link the reader followed it puts that link (the same href inside the same elements with an id, waiting
for an island to bring it) where it stood on the screen and keeps it there for 3 s
while islands fill in above it (a list may have re-sorted, "Jūsų projektai" fills in late; owner, 2026-11-28, 2026-11-29);
until the link is there, or when it is gone (a bill unfollowed on its page), the nearest element with an id around it
stays where it stood instead (owner, 2026-12-03); until the page Back went to is patched in, the page that is there stays where it stands, the browser's own restoring off for the entries enhanced navigation makes (owner, 2026-12-15: the bill's page showed at its bottom for a moment), let go there after 4 s without the place being taken, so a slower page still opens at it; an address it has no place for (the page was loaded again since) opens at its top, owner, 2026-11-30; `js/lt2-navigation.js` shows `#nav-progress` while an enhanced navigation waits and, on a link to another path,
undoes blazor.web.js's scroll to the top at the press and goes to the top once the page is patched in, design 8.21; on Back pressed before the next page has come, to an address with a fragment, it asks Blazor for the page again, since Blazor does nothing then and the next page came in under the old address, owner, 2026-12-27; a link's fragment that a member's island shows only after the patch, an argument or comment further down, is scrolled to when it appears, 8.33.7, and so is one a page loaded in full by such a link lacks at first (`/paskyra#mp-link`), unless the reader has scrolled; a patched-in page
never runs its `<script>` tags, so when it names a script this window did not start with, after a deploy, the page is loaded in full, owner, 2026-12-29, but not while a typed text would go with it (`js/lt2-unsaved.js`): a new
script goes in `App.razor`'s body, for every page, and is never placed by one page alone); the summary
names what opens ("Kaip tai veikia"; a bare "Plačiau" only when it is the only one on the screen).
**New screens follow the rule from the start** (design 8.15).

**A hint (design 8.15): the short answer without leaving the page, the first place for a term or a number.** A term or a
number whose answer fits one or two sentences gets `<Hint Id="…" Text="Kas yra riba?" Answer="…" More="/metodika#…" />`
(`Lt2.Web.Client/Components/Hint.razor`; on server pages write it `<Lt2.Web.Client.Components.Hint …/>`): a dotted-underlined
`<button>` and the browser's own popover, so a press opens it without JavaScript; `js/lt2-hints.js` (every page, listeners
on the document) adds hover and keyboard focus after a delay, the place beside the word inside the screen, Escape back to
the trigger. The answer says what the thing is and does first, then the number; a setting is said as what holds now
("Dabar – 100"), and a bill's own value when it has one. `More` ("Plačiau") only where there is more to say. A longer
explanation, a list of steps or a form stays a `details.more`; how the site works in general stays on `/metodika`; a link
that would leave the page only to explain a term is a hint instead. In a list, one hint beside the list, never one per
row; the lists of bills (front page, `/darbotvarke`, `/projektai`) carry none. The one exception is
`NameMark`, the tick beside each confirmed name (6.2), an icon in place of the words (`Symbol`). An island never opens a hint from code; a hint is phrasing content and may stand in a paragraph.

**A typed date (design 12-decisions 8.15).** A date in a form is a `type="text"` field in `yyyy-MM-dd` (`Display.DatePattern`,
`Display.DateExample`, never `type="date"`), with an id, followed directly by `<DatePick InputId="…" />`, both inside one
`<div class="date-row">` (`Lt2.Web.Client/Components/DatePick.razor`). The button is rendered `hidden`; `js/lt2-dates.js` (every
page, one click listener on the document and an observer that shows buttons rendered later) shows it only where
`showPicker()` exists. A press makes a hidden `input[type=date]` over the text field in the same wrapper, opens the browser's
picker, and writes the picked day back as `yyyy-MM-dd`, firing `input` and `change` on the text field so `@bind` sees it.
Pass `Disabled` with the field's. The picker's date input is made by the script, never rendered by a page. The example day is the placeholder (`Display.DateExample`); there is no hint line under the field, only an error line (`Date.Invalid`) when the text is not a day.
