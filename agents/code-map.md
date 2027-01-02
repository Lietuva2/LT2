# Where the code is

Read when you need to find your way around the solution. [AGENTS.md](../AGENTS.md) has the rules; the design is in [design/](../design/README.md).

```
design/                    the agreed design, one file per section (README.md is the index)
agents/                    working notes read on demand: this map, interface, features, security, testing, Seimas data
src/Lt2.Web                host: API endpoints in Endpoints/<Module>/ (one per file), Blazor server rendering,
                           auth, security middleware (forwarding headers believed only from ReverseProxy:Address,
                           Security/TrustedProxy.cs; no-store on pages answered to a signed-in session; Security/TermsGate.cs,
                           design 8.22.2; Security/BrowserStorage.cs, the inventory of 8.22.1), the layout (Components/Layout:
                           the menu, AccountMenu and StaffMenu (Services/SessionMenuRead) with js/lt2-account.js, the footer, LinkPreview and LinkPreviewText (Open
                           Graph tags, design 8.22.5, images wwwroot/img/link-preview.png and link-preview-home.png;
                           a vote's seat-map image and a bill's title card drawn on request in Previews/, /img/votes/{id}/… and /img/bills/{number}/…, a shared list's card /img/lists/…); js/lt2-invitation.js takes a
                           link's #kodas= and #tikslas= on any page, 8.11.5) and the terms and privacy pages
                           (Components/Pages/Terms, Privacy, LegalText.resx); Jobs/JobsDashboard.cs: the Hangfire dashboard
                           "Foniniai darbai" at /administravimas/darbai (design 3, 6.3; agents/security.md), over the worker's
                           storage through the web host's own pool, no Hangfire server; Endpoints/SecurityTxt.cs: /.well-known/security.txt,
                           only when Site:SecurityContact is set (design 6.7)
src/Lt2.Jobs               the Hangfire job classes (import, agenda documents, aggregates, summaries, follows, AI summaries,
                           clean-ups; FailedJobExpires.cs: a failed import leaves the dashboard after 7 days): the worker runs them, the web host only loads their types so the dashboard can
                           enqueue a recurring job; each takes a CancellationToken (the import's jobs also Hangfire's
                           PerformContext, for their job parameters); ParliamentImportPartsJob: the import's four manual
                           jobs (design 7.2), registered with Cron.Never(); BillCardsJob (`bill-cards`): the bills'
                           search copy refreshed at the worker's start, Cron.Never(); JobsCommand: the worker's "jobs list",
                           "jobs trigger {id}", "jobs outbox-retry" (IOutboxRetry, Outbox/OutboxRetry.cs) and "jobs backup-done" (IPulses) (design 6.3, 9.4), run in the worker's container without a server; SeimasProbeCommand:
                           "seimas-probe", whether the server reaches the open data and e-seimas over IPv4 and IPv6 (design 6.3); SingleRun.cs:
                           JobQueues (the import's jobs carry [Queue(JobQueues.Import)]), [SingleRun] and SingleRunFilter
src/Lt2.Hosting            what the web host and the worker set up the same way: Serilog and OpenTelemetry
                           (Observability.AddLt2Observability), with SecretPaths replacing an MP link's or a member's stop
                           link's token in every log line and trace; no module references it
src/Lt2.Web.Client         Blazor WebAssembly components and HTTP implementations of the API clients (logging at Warning
                           and above only, owner 2026-11-17: no console line per request); the interface's
                           shared pieces: Components/InteractiveBase<TText>, Display (numbers and dates, Vilnius),
                           StringLocalizerExtensions (Format), CopyLink, FieldError, Messages, Preloader, SplitBar, Hint (the short answer in place, js/lt2-hints.js), DatePick (the calendar button of a typed date, js/lt2-dates.js), SeatMap (a vote's seat map, js/lt2-seats.js names its seats, design 7.3),
                           MenuSections (design 8.21: the one list of the menu's and the footer's items
                           with their lines, 8.28.2), MoreMenu and Icon (the action row, design 8.16.1,
                           js/lt2-menus.js), Appeals/ModerationMenu with ModerationChoice, and ActionHeading (a moderator's
                           main action and "Kiti veiksmai", design 8.3), ModalDialog (the one dialog, design 8.16.8), BrowserKeys (the storage keys, design 8.22.1),
                           NameMark (the tick beside a confirmed name, a Hint with the icon "confirmed", design 6.2), MemberBadge and MemberBadges (the initials badge beside a public profile's name, design 8.25.4), TypedText (a typed text's paragraphs and lists, design 8.2) and LongText (a long member's text with "Rodyti daugiau", laid out before it is cut), ShowMore (the one "show more" under a long list, design 8.16.4), TextChanges (one version in a public version history: what changed against the one before it, design 8.16.2), TextLayoutHint (the list hint under a writing box), the joined-button choice (CSS `.switch`
                           over real radios, `.switch__half--for|against|neutral|plain`, `.switch-field` + `.switch--stack`
                           for three options: a bill's sides and a statement's stance only; other choices stay radios and
                           consents plain checkboxes, design 8.16), PasskeyStep ("Patvirtinti prieigos raktu" in
                           place, design 6.2) and MyAccountState (the browser's one GET /me: whether the caller is an MP's
                           own account, design 8.5.4; the first of a page is the answer js/lt2-account.js already has, PageAccount)
src/Lt2.Api.Contracts      DTOs, routes, client interfaces, validators (shared by server, client and tests)
src/Lt2.Vocabulary         the words every layer shares, namespace Lt2.Vocabulary, referencing only the base library
                           (ModuleBoundaryTests), referenced by Lt2.SharedKernel and Lt2.Api.Contracts and so seen by
                           the modules, the hosts, the browser and the tests (each project's global `Using`): the closed
                           sets of codes stored as text and sent as JSON, one definition each (AppealCodes.cs: Sides,
                           BillRecordStatuses, ClosingReasons, ReasonStatuses, ThresholdSetters, DescriptionSources,
                           ReportTargets, ReportGrounds; CommentCodes.cs; OrganisationCodes.cs; MpCodes.cs;
                           ParliamentCodes.cs: the API codes the Parliament module's enums map to in Codes, and the
                           entered agenda's AgendaEntryRefusals and AgendaEntryChanges; ImportCodes.cs: ImportStatuses
                           (the import runs, sent by /meta/imports); DigestCodes.cs:
                           DigestRunStatuses; FeedbackCodes.cs; FollowCodes.cs: FollowKinds; ActivityCodes.cs: the kinds of "Veikla";
                           LockTargets.cs; AccountCodes.cs: VerificationLevels), and the pure helpers: TextExcerpt,
                           TextLayout and TextDiff, ReasonWords, OneTimeCode, AccountScreens, AddressSlugs and
                           MemberAddress, BillTextLinks (every link to a comment or an argument), VoteLinks, ListPaging
                           (how much every "show more" adds: rows 50, texts 20, design 8.16.4)
src/Lt2.SharedKernel       Result type, identifiers (UUID v7), outbox, audit and settings interfaces, `SearchText` (the one folding
                           and word split of every search), connection
                           strings and the one EF Core set-up (Persistence/: UseLt2Npgsql), VilniusTime (the
                           Europe/Vilnius zone and its days), the signed-in account (ClaimsPrincipal.UserId()), the
                           staff actor (StaffActor) and staff statements (StaffStatements), the outbound allowlist
                           (Http/: hosts from Outbound:AllowedHosts plus AddOutboundHost; redirects followed only within
                           it; ClientAddressKey, the key of every per-address rate limit); no clock of its own (TimeProvider is used). The write ports, each taking the caller's
                           DbTransaction (AGENTS.md "Modules"; owner, then caller): IOutbox (Notifications; any module:
                           EnqueueAsync, EnqueueManyAsync, ForgetAsync; Identity, when an address changes: MoveNoticesAsync), IAuditLog.WriteAsync (Audit; any module, the
                           transaction optional), IPositionErasure (Appeals; Identity: consent withdrawn, an account
                           taken over), IAccountData.EraseAsync (Appeals, Notifications; Identity: account deleted),
                           IMemberFollowEnd (Notifications; Identity: profile switched off or deleted), ITagFollows (Notifications;
                           Appeals: a tag renamed, merged or removed), IOfficeCopiesEnd
                           (Notifications; Identity: an office link ends), IOrganisationCodeSwitch (Identity; Appeals: an
                           organisation blocked, unblocked or closed), IOrganisationRoles.EndAllAsync (Appeals; Identity:
                           an MP's profile taken over, its IsOnlyRepresentativeAsync the read before, and
                           RepresentsAsync, whether an account speaks for an open organisation), ISettingEffect.ChangedAsync (Appeals:
                           representatives told of Identity:RepresentativesFrom; Audit: a setting changed), IDigestSource.MarkSummarisedAsync (Appeals;
                           Notifications: a summary sent), IPlannedAgenda.CorrectAsync (Parliament; Appeals: a
                           moderator's planned date). The other ports do not join the caller's transaction.
src/Modules/               Lt2.Identity, Lt2.Notifications, Lt2.Audit, Lt2.Parliament (Seimas open-data client,
                           import, statistics (Statistics/: FactionRule, MpStatisticsRule, and FactionMembershipRule,
                           an MP's faction on a day for the ballots, profiles and summaries, and OutsideFactionsRule, what stands in its place), a moderator's correction of a vote's classification: Domain/VoteClassification,
                           Application/VoteCorrections, design 7.2; who spoke and the summaries of what they said: Speech, Debate,
                           DebateSpeaker, Domain/DebateRules, Application/DebateWrites (IDebateSummaries), the vote page's
                           VoteDebate.razor and the bill page's island Parliament/BillDebates (both with DebateSpeakers, DebateCard, DebateSource), the moderators' form Parliament/DebateDialog (opened by the island VoteModeration) and the tab DebateQueueList, and the server's summaries from the stenogram, Import/Debates/DebateSummaryReader, StenogramParts, DebateAnswers, design 8.29; staff's entry of a day's agenda: Domain/AgendaEntryRules,
                           Application/AgendaEntries, table agenda_entry, design 8.4; the server's read of the days'
                           e-seimas documents: Import/Agenda/AgendaDocumentReader, AgendaDocumentParser, DocumentSearch (runs the search), AgendaSearch (its form and answer), Domain/AgendaDocumentRules; conclusions: Import/Conclusions/ConclusionReader, ConclusionParser; proposals to bills and their short descriptions: Import/Proposals/ProposalDescriptionReader, Domain/Proposals.cs, Infrastructure/BillProposalReads, design 8.33; how a bill ended, design 7.2: Domain/BillOutcomes, Import/Outcomes/BillStatusReader, BillStatusPage, Infrastructure/BillOutcomeWrites; a bill's text and explanatory note for the AI, IBillTextSource: Import/BillTexts/BillTextReader, BillTextPages, MarkedText (struck-out and bold wording), BillSearch (a missing address by the number), both hosts; the newest text a description is checked against, INewestBillTexts: Import/BillTexts/NewestBillTextReader, worker only); Lt2.Appeals (bills' records, positions, arguments, endorsements,
                           reports, moderation, rule-based pre-screening, flags, summaries content, descriptions written
                           by moderators, the AI draft in Ai/ with its public prompt file, the AI summary job
                           (Application/DescriptionSummaries.cs), the moderators' "Projektai be aprašymo", its queue
                           (Application/UndescribedBillReads.cs, Domain/UndescribedRules.cs; the numbers both lists of
                           descriptions order by: BillAttentionReads.cs, followers through IFollowerCounts.BillsAsync,
                           design 8.3), which bills many are likely to care about, design 8.13.4 (Application/BroadInterestRun.cs,
                           Domain/BroadInterestRules.cs), the bills' tags and which bills are alike, design 8.13.5, 8.35.5 (Application/TagRun.cs, BillTags.cs, SimilarBills.cs, Domain/TagRules.cs, SimilarBillRules.cs), which proposals members support, design 8.33 (Application/ProposalSupportService.cs), the server's checks of descriptions, design 8.13.3
                           (Application/DescriptionCheckRun.cs, Domain/DescriptionCheckRules.cs, DescriptionCheckAnswers.cs), the "unavailable" IBillTextSource
                           and INewestBillTexts (for a host without e-seimas), and organisations
                           with their statements on bills, design 8.14.14; MPs' responses, 8.5.5; the one search of bills: `IBillCards`,
                           Application/BillCards.cs, over its copy of the catalogue, table `appeals.bill_card`
                           (Domain/BillCard.cs), design 8.12.5, refreshed by the import jobs in Lt2.Jobs after a run that
                           changed something, by BillCardsJob at the worker's start, by AgendaEntryWrites after an
                           agenda entry, and written with every readable title; the search only reads). Notifications
                           also owns the summaries (Digests/: preparing, review, sending, ChoiceRules, SendingRules), MP mail (MpMail/:
                           the links' tokens, the MPs' choices, the introduction letter, the suppression list, MpSender)
                           and following (Follows/: follows, email switches, bill
                           events, the follow kinds; Rhythm/: how often a member's emails come, design 8.24) and phone
                           notifications (Push/: devices, encryption, sending, design 8.34). Modules talk through interfaces in SharedKernel (IParticipants, IBillCatalogue,
                           IPlannedAgenda, IMpDirectory, IMpMailAddresses (the one way an official address leaves
                           Parliament, for sending), IDigestSource, IPartySupporters, IAccountData (one per module),
                           IPositionErasure, IConfirmedPersons (Identity tells Appeals whose identity is confirmed, in its own transaction; design 6.6), IOutbox, IAuditLog, ISettings, IBillProposals (Parliament; `ListedSinceAsync` for the follow job), IBillNews (Appeals: texts and new arguments on followed bills, and which texts were edited, design 8.11.8, 8.24.2, 8.35.4), IBillInitiators (Parliament: the MPs who initiated a bill, design 7.2), IMpTextFeed (Appeals: comments under an MP's answers and texts naming their proposals, for the MP's news, design 8.35.1), IProposalSupporters (Appeals: who supports which proposal, for the follow job, and for the member's own news, design 8.33.8, 8.35.1), IMpTags (Appeals: the shown texts that mention an MP, for the MP's own news, and their numbers for the summaries, design 8.36), IMemberTags (Appeals: the shown texts that mention a member with a public profile, for their own news, design 8.36), IHandledRejections (Appeals: the bills a moderator reopened after a rejection, read by Parliament), IBroadInterestMarks (Appeals: the bills marked "Aktualus", whose proposals Parliament has described first), IOpenBills (Appeals: of given bills the open ones, with the mark "Aktualus" and their activity, for the active bills under a member's news, design 8.35.1), ISimilarBills (Appeals: open bills like the given ones, design 8.35.5), IBillCommittees (Parliament: the committees that have had a bill, design 8.32.2), IAiAssistant, IBillTextSource, INewestBillTexts (IDigestSource also
                           gives the organisations' statements for a summary's line; Digests.cs holds its pure rule,
                           DigestOrganisationRules, design 8.14.4),
                           IOrganisationDirectory, IOrganisationCodeSwitch, IMpLinks, IMpResponseFeed,
                           IRecordClosureFeed (moderators' closes of rejected or withdrawn bills, and which records are closed now, for the follow emails),
                           ICommitteeAgenda (each bill's next day on its main committee's agenda, for the follow
                           emails; Parliament's CommitteeAgenda, which IMpDirectory.CommitteePlansAsync shares),
                           IBillCheckpoints (each bill's latest Svarstymas result and published adopted act, for
                           "Tikrintini aprašymai", design 8.13.3; Parliament's BillCheckpointReads),
                           IClosingVotes (whether a vote closed a bill's record, for correcting its classification),
                           IWritingRestrictions, IStaffAddresses). The host
                           composes the agenda (GET /api/v1/agenda) and /me/follows from the modules' interfaces.
                           What pages read that is the same for everyone is kept 5 s (Services/SharedReads.cs), and a
                           visitor's whole page 10 s (Services/VisitorCache.cs), design 9.5.
                           Identity also owns MPs' links (Application/Politicians: politician_link, politician_token,
                           design 8.5); "whose official address is this" is IMpDirectory.OfficialAddressOwnerAsync
                           (Parliament's OfficialAddresses, the one definition), and the MP's own account is refused as a
                           participant through MpAccounts.Refusal (SharedKernel) wherever a participant is checked.
                           Identity also owns known browsers (Application/SignIn/KnownBrowsers.cs, design 8.20.2: the
                           __Host-lt2.device cookie, identity.known_device, the code allowance they choose), and
                           changing the account's address (Application/Email/EmailChangeHandlers.cs, design 6.2), and the bot
                           check of registration and code requests (Application/BotCheck.cs, Domain/BotCheckRules.cs,
                           identity.bot_check_use; the browser's side is Lt2.Web.Client/wwwroot/js/lt2-botcheck.js with
                           BotCheckBrowser, design 6.4), and an administrator's full lock of an account (Application/Staff/RoleAdministration.SetLockAsync,
                           AccountLocks and LockAwareSignInManager.CanSignInAsync read where a code or a passkey signs in, design 8.3;
                           every passkey ceremony in Application/Passkeys/PasskeyCeremony.cs; the screen Pages/AccountsAdmin; the lock by an item's author:
                           RoleAdministration.LockAccountByIdAsync with the id Appeals' IAuthorLookup finds, the form Appeals/LockAuthor.razor).
src/Modules/Lt2.Usage      the site's own usage statistics (design 8.27): UsageRules and Sketch (HyperLogLog) pure,
                           UsageCounter in the web host's memory, written every minute; the host feeds it from
                           Services/UsageServices.cs; the screen /administravimas/lankomumas (UsageAdmin; its day bars are
                           DayBars, own CSS size, a label per column on hover and focus, no chart library)
src/Lt2.Worker             Hangfire servers (RecurringJobs registers the jobs of Lt2.Jobs; a sliding invisibility timeout, so a
                           long job is not fetched twice; design 9.1: two workers on the default queue, two on the import's,
                           JobQueues; SingleRunFilter skips a [SingleRun] job's run while an earlier one holds its advisory lock): outbox dispatch loop, the parliament import (and its manual
                           jobs, run only by "Trigger now"), the draft agenda documents (e-seimas;
                           off unless ESeimas:BaseAddress is set; each run first deletes kept texts unread for 90 days), the daily aggregates and closing of the bills' records, summaries
                           (every 15 minutes: prepared Digest:ReviewHours before their time, moderators emailed, then
                           gone at their time: a dry run or sent by Digest:Sending), the follow emails (every 15 minutes, in each member's rhythm: at once, the morning from Follows:ResponsesAt, or Monday), the AI summaries
                           of bills (hourly; makes nothing until a text reader and a provider exist), the night's count of confirmed persons
                           (ConfirmedCountsJob, 03:35, design 6.6), a daily identity
                           clean-up (confirmation attempts too, with the unsent mail of purged registrations and known browsers not seen for a year) and a daily outbox clean-up (failed
                           messages after 30 days); the dispatcher sends the codes stream first (EmailStreams: codes, notices, mp; Outbox/EmailStreams.cs; a code due mid-batch ends the
                           batch), over one SMTP connection per stream (Email:Smtp, Email:Notices, Email:Mp) kept while mail is due, leaves a stream at its
                           daily ceiling (Email:Ceiling*PerDay, StreamCeilings, notify.stream_send) or paused out of the batch,
                           and stores only an error's type and status code (design 6.8); a 5xx refusal of an MP email's mailbox
                           suppresses the address (not from the fifth in a row: notify.mailbox_refusal_run, design 8.19.6), a refusal about the sender or its quota (Transports/SmtpRefusals.cs)
                           pauses the stream for an hour and suppresses nobody, and a mail server that cannot be reached
                           (SendFailure.Unreachable) gives the row back untried and pauses the stream for two minutes
src/Lt2.Migrator           creates the database roles, applies migrations (one Initial per module replaced those before 2026-12-28:
                           SquashedMigrations lets a database that has them all go on and refuses any other old one, as MigrationRunner does tables without a history, before the first change) and grants (with the superuser's connection,
                           lt2_app on the worker's Hangfire tables for the dashboard: DatabaseRoles.GrantHangfireToAppAsync); also seeds invitations, grants
                           the first staff role, empties invented parliament data, switches on registration with an MP's
                           official address without an invitation (--official-addresses-without-invitation) or confirming one's identity (--identity-confirmation; only where
                           Demo:Allowed, the local stack and the trial) and (only where Demo:Allowed) fills the
                           demonstration record on XVP-0412, three invented organisations with statements on it, and an
                           invented AI summary on XVP-0533, a closed invented bill XVP-0707 and thirty more
                           with invented positions (design 8.26.5) (--demo-appeal); gives one named existing account
                           with the positions consent random sides on those closed bills, the address never logged
                           (--demo-sides-for ADDRESS|-); on the trial's real Seimas data (only where Demo:Allowed and
                           Email:Caught) invented members' activity (--demo-activity); one email of every kind
                           (--demo-emails). The --demo-* commands are src/Lt2.DemoData's; run once per deploy
src/Lt2.DemoData           the invented demonstration data (loaded by the migrator only; ModuleBoundaryTests keeps every
                           Demo*/Invented* type out of the modules): DemoModules (the modules registered as the worker
                           registers them, with a clock that can be held at a past moment), ParliamentFacts (bill
                           catalogue, final votes, sitting days, summary recipients: Parliament's interfaces only),
                           InventedMembers (Identity's model; consent and terms rules via IParticipants and TermsOfUse),
                           InventedRecord/InventedActivity/InventedOrganisations (Appeals' model under the bill's lock;
                           closing by ClosingRules.Close with AppealReads' counts, daily aggregates by
                           IAppealsMaintenance.AggregateDayAsync, the AI description by BillRecords, SummaryRules and
                           BillCards), InventedDigests (Notifications' model), DemoEmails/DemoEmailSet (IOutbox);
                           DemoAppeal, DemoClosedBills, DemoSides, DemoActivity and DemoActivityBills hold the invented
                           content. The modules give it InternalsVisibleTo; the parliament data's real-or-invented rule
                           stays ParliamentMaintenance's (IsDataInventedAsync, IsDataRealAsync)
tests/Lt2.UnitTests        rules and validators, plus bUnit tests of components (Components/)
tests/Lt2.IntegrationTests API over HTTP against a real PostgreSQL (Testcontainers); RouteCoverage writes
                           output/route-coverage.txt (API routes no request reached)
tests/Lt2.ArchitectureTests module boundaries, static assets, CodeRuleTests (no system clock, no HTTP client past the
                           factory's allowlist, none of the stack's left-out packages)
tests/Lt2.E2E              Playwright and stack checks against a running compose stack; skipped without one; E2ERun (the run's
                           invitation), E2ETest (every class's base: deletes what a test made), leftovers.sql
tests/Shared/TestOrder.cs  the order tests run in, from LT2_TEST_ORDER (compiled into every test project)
tests/Lt2.Parliament.ImportTests  Seimas client, parsers, register of assumptions (Seimas/ASSUMPTIONS.md), import against
                           the stand-in and PostgreSQL; live contract suite only with LT2_SEIMAS_LIVE=1
.github/                  workflows/ci.yml (build, test, audit, e2e; locked restore), workflows/deploy-trial.yml (by hand: a build job, then deploy jobs, each on another machine if the one before cannot connect: SSH to the trial's deploy command), workflows/codeql.yml, dependabot.yml (design 6.7); actions pinned by commit SHA
deploy/                    Dockerfile (restore layer first, from the csproj and packages.lock.json files, in locked mode; .dockerignore at the root), compose.yaml, Caddyfile, .env (local defaults), trial-deploy.sh (the trial server's forced-command deploy and rollback), init-secrets.py (optional target
                           directory; as root on Linux gives each secret to the container user reading it), secrets/;
                           compose.shared-proxy.yaml and shared-proxy.Caddyfile: behind a server's existing Caddy, with
                           the Mailpit viewer on its own hostname behind Mailpit's password file (design 9.2,
                           README.md; LT2_PROXY_HOST names that Caddy, the only sender whose forwarding headers count);
                           LT2_SECRETS_DIR and LT2_IMAGE_TAG move secrets and tag images
tools/run_tests.py          runs a test project in a chosen order (or each class alone), keeps the TRX report and the order,
                            and for end-to-end runs prints what tests could leave on the stack before and after
tools/Lt2.SeimasStandIn     local and test only: stand-in for the Seimas open data and
                           data.gov.lt's proposals to bills (/datasets/gov/lrsk/pasiulyti_ta/Pasiulymas) and the data
                           portal's Register of Legal Acts (POST /v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query),
                           invented answers; never shipped. Recent/ (container only, never in tests) is its overlay: 141
                           invented MPs in seven groups of the real sizes (the base fixture's 14 kept), the base votes
                           with all 141 ballots, the last four sitting days ({{past:N}}) with ~45 bills a day and their
                           votes, an adoption vote nine days before
                           today on XVP-0707, and the adoption votes of thirty invented bills (2026-03-24 to 2026-11-03)
                           for the analytics page; all sittings listed under the open autumn session
.claude/skills/<name>/SKILL.md browser-agent skills that drive staff pages in the moderator's Chrome: seimas-agenda (enters
                           the agenda, design 8.4), seimas-project-description (fills a bill's description form, unsaved)
                           and seimas-describe-queue (saves descriptions for the "Be aprašymo" tab as an AI agent, 8.13);
                           seimas-debate-summaries (saves the speakers' summaries from the stenograms for "Kalbos be
                           santraukų", as an AI agent, 8.29);
                           seimas-seating reads the Seimas's seating plan PDF and rewrites SeatingPlan.cs on a branch (7.3);
                           they name element ids and labels, so a change to those pages corrects them in the same change
tools/standin_overlay.py    writes every file of Recent/ (fixed seeds; --check compares and names stray files), from
                           invented_seimas.py (the MPs, group-line ballots), demo_closed_bills.py, standin_agenda.py; and the next
                           four sitting days' agendas, src/Lt2.DemoData/DemoAgenda.txt, which --demo-appeal enters (DemoAgenda)
```

## Shared conventions

- Times are UTC in the database; schedules and display use `Europe/Vilnius`. Use `TimeProvider`, never `DateTime.Now`.
  Vilnius days come from `VilniusTime` in SharedKernel (`Zone`, `DateOf`, `Today`, `StartOf`); do not look the zone up again.
- The signed-in account is `principal.UserId()` (SharedKernel); a staff member acting is a `StaffActor`. A module's
  `DbContext` is configured with `UseLt2Npgsql` (SharedKernel/Persistence), nowhere by hand.
- Appeals, Parliament, Notifications and Identity read and write through `IDbContextFactory<TDb>`, a context per operation:
  a page's components render at the same time in one scope, and one context cannot run two operations at once. In
  Identity only the flows that write through ASP.NET Core Identity's `UserManager`/`SignInManager` in the same transaction
  use the request's `IdentityDb`: registration, sign-in by code or passkey, passkeys, staff activation and sessions, an
  MP's link changes, changing the email address and deleting the account (`ConcurrentReadTests` runs the module's reads
  at once in one scope).
- Limits that count rows (codes per address and per known browser, codes of an address change per new address, known browsers per account, one current invitation
  code, one urgent summary a week, follows per account) are counted under a PostgreSQL advisory lock in the same
  transaction (design 6.8); Identity's are in `IdentityLocks`, Appeals' in `AdvisoryLocks`.
- Rules are checked where the data is written (design 6.8), not only by the HTTP validators: a module service enforces
  them for every caller. A moderator's statement goes through `StatementRules` in Appeals and `StaffStatements` elsewhere
  (the same rule); a moderator's action endpoint runs through
  `ModeratorEndpoint.ActAsync` (`src/Lt2.Web/Endpoints/Moderation`).
- **One handler per operation** (every area: Parliament: MPs, bodies, bills, votes, imports, vote classification, agenda
  entry, agenda, analytics; for Appeals, Moderation and Admin: `AppealsReads`, `ModerationReads`, `AdminReads`; for Auth
  and Me: `AuthReads`, `AuthWrites`, `MeReads`, `MeWrites`; for the rest: `CommentReads`, `OrganisationReads`, `MpReads`,
  `MpResponseReads`, `MpMailReads`, `DigestReads`, `FollowReads`, `MemberReads`, `MyProfileForms`, `MyBillsReads`,
  `UsageReads`, `FeedbackReads`, `MpSendingAdminReads`, `AlertReads`, `PledgeReads`). Each `/api/v1` operation's logic is
  written once, in a
  host handler class in `src/Lt2.Web/Services` named `<Area>Reads` or `<Area>Writes` (`ParliamentReads`,
  `VoteClassificationReads`, `AgendaEntryWrites`, `AgendaReads`, `AnalyticsReads`): it takes typed parameters and reads
  them as the API does (the contract's helpers, e.g. `VoteListQuery.Limit(int?)`, `MpVoteLimits.Of(int?)`,
  `AnalyticsBillQuery.Normalised()`), calls the modules, maps to the contract through `<Area>Mapping` (one `ToResponse`
  per module record, `ParliamentMapping`), and answers `Result<T>`; a staff read checks its policy itself
  (`ServerStaff.IsAllowedAsync`, `forbidden`), and so does a member's read of their own (`AppealsReads.MineAsync`,
  `MeReads.InvitationAsync`: `Policies.Member`, `auth.required` without a session). The endpoint only binds (text parameters to the handler's types, e.g.
  `VoteListQuery.Number`), calls the handler and turns its `Result` into HTTP (`PublicJson.From` for cached public reads,
  `ErrorMapper.ToResult(Result<T>)` otherwise; `AccountAnswers` for the account's 204, 202 and WebAuthn JSON), keeping its policy, rate limit and validator on the route. The server
  client (`Server<Area>Api`) calls the same handler and returns `ErrorMapper.ToApiResult(Result<T>)`; it adds only what a
  page needs around it, said in its summary (`ServerAgendaApi`: the front page's kept copy; `ServerMetaApi`: a failed read is
  no notice; `ServerProfilesApi`: the own profile read once per request; `ServerMyBillsApi`: the endpoint's query validator), and the writes it does not implement are refused by the interface (`BrowserOnly.Write`), so it implements only those a server-rendered form sends.
