# Where each feature lives in the code

Read the part for the feature you change, after its design file ([design/README.md](../design/README.md) maps section numbers to files). The design is the rule; this file says how the code carries it out (class, route and test names) and records the owner's decisions as built.

**What is built.**

| Part | What |
|---|---|
| **Foundation** | Solution skeleton, passwordless sign-in, security plumbing, deployment, monitoring. |
| **MP profiles** | Every MP of the current term imported from Seimas open data: mandate, faction, committees, contacts, voting record, statistics (design 7). |
| **Bills and what people ask** | Every active bill open at once, one page per bill, no proposals, requests or approval: people take a side and give arguments; lists and agenda on participation; moderation after the fact (design 8.12). Descriptions with their labels and the AI summary job (8.13). |
| **Reasons to come** | The agenda page (`/darbotvarke`) and the front page built on it, following bills and MPs with emails, the AI draft of a description (Claude API, off until configured), the share line (design 8.11). |
| **Profiles** | The account area as four screens; public profiles by the member's choice, "Apie mane", the name's card, following a member, follower numbers on every followed thing's own page (design 8.21, 8.25, 8.11.2); the supported party on the public page by its own box and consent (8.25.9); "Rėmėjas" by choice once a pledge received money (8.25.10). |
| **Email rhythm** | How often a member's emails come, one delivery for every member email kind, the gathered email (design 8.24). |
| **Comments** | "Komentarai" under arguments, statements and responses, "Sutinku", moderation, the argument author's notice in the rhythm; names link to public profiles (design 8.23, 8.25). |
| **Summaries to MPs** | The MP's link (recognised at once, the take-over, the office) and the response (design 8.5); sending (8.19): `Digest:Sending`, review a day ahead, the real email, preferences without an account, the introduction letter, the suppression list; off by default. The followers' email about MPs' answers and known browsers for sign-in (8.20). |
| **Pledges** | One campaign with a goal, optional milestones; pledges paid through Paysera only, support without one also by a bank transfer (the account on the page); members pledge at once, visitors with an emailed code; the two-part bar; closing emails the outcome and deletes the pledges (design 8.30). Admin page `/administravimas/parama`. |

Voting with delegation is not designed; do not build towards it.

**Emails.**
- Every email is built by `EmailLayout` (Notifications/Templates) and rendered from its outbox kind by one
  `EmailRenderer<T>` registered in `NotificationsModule`; shared texts use the `Email.*` keys of `EmailTemplates.resx`.
  `Build` and `BuildMp` take the footer (`EmailLayout.Footer(l, site.Value.Address)`: the privacy notice's full address,
  design 8.22.3), so no email goes without it. In `Build`'s HTML part (owner, 2026-11-17) a line ending "text: https://…" is that
  text (its last sentence) as a bold green link (in the footer, every link the footer's grey, underlined: `color:#64748b;text-decoration:underline`, the MP footer too), the address not printed (owner, 2026-11-17: noise), any other address a plain link that may break anywhere
  (`EmailLayout.LinkedHtml`). Every HTML part is one shell (`EmailLayout.Shell`: a centred column of at most 36rem, the
  wordmark as text over a thin rule, the footer under a rule; inline styles, no image). `BuildMp` takes `EmailBlock`s (text
  plus optional HTML of its own: `TypedHtml` for the letter, `SignatureHtml`, a bill's card, `SystemHtml` for the
  takeover button and the quiet preferences link); `MpMailTemplates.Closing` builds them, `Digest.TakeoverLead` and
  `Digest.TakeoverButton` are the button's texts, the text part keeps `Digest.Takeover` with its address; `EmailLookTests`
  also writes samples to `output/email-samples/`; a template writes an action line with `EmailLayout.LinkLine(label, url)`; the plain part is unchanged
  and nothing is rewritten or tracked. An email of the member's rhythm is built by `EmailLayout.BuildNotice` (design 8.24.1):
  its footer holds the reason (`*.Reason` keys, no link), "Keisti laiškų dažnį arba atsisakyti laiškų" (`Email.Notices.*`;
  plain part "Keisti laiškų dažnį: … · Atsisakyti laiškų: …") and the privacy line, with the stop headers.
  Deleting an account or purging a pending one calls `IOutbox.ForgetAsync` in the same transaction; it deletes by the row's
  `recipient`, which `OutboxWriter` writes from the payload's `to`. An email that names a member sets
  `OutboxMessage.AboutMembers` (stored in `about_members`, also on each `GatheredNotice`): `IMemberFollowEnd` takes such emails
  out by that column (`OutboxWriter.ForgetAboutMemberAsync`), so a new kind naming a member must set it.
  An emailed code sets `OutboxMessage.ReplaceKey` (`replace_key`), and whoever replaces it calls `IOutbox.WithdrawAsync` with the key
  before writing the new one (design 6.8); one that was due is emptied instead of deleted (`OutboxWriter.Replaced`), for the alert on codes.
  The dispatcher reads every row again just before it starts it (`CurrentAsync`) and sends what it holds then; the `StaffKinds`
  only to an address of `IStaffAddresses`, and deleted only while still addressed to the one it asked about (or a demonstration address where `Email:Caught`). Whoever takes notices out or moves them holds `OutboxWriter.DeliveryLockSql`, as
  `NoticeDelivery` does while it writes. A changed address takes the kinds of `OutboxWriter.KindsFollowingTheAddress` with it
  (`IOutbox.MoveNoticesAsync`; a unit test compares the list with the notice parts). A code also sets
  `OutboxMessage.UsefulUntil` (`useful_until`): past it the dispatcher gives the row up (`GiveUpUselessAsync`, error `Expired`),
  `OutboxRetry` leaves it and the daily clean-up deletes it after a day. Tests count codes
  issued with `CodesSentAsync`, not the outbox's rows.
- **Four streams (design 8.19.3, owner 2026-11-19; `alerts`, design 9.4).** The stream of an outbox kind is chosen in one table, `EmailStreams`
  (Notifications/Outbox), and the dispatcher stamps it on the message (`EmailMessage.Stream`); `EmailStreamTests` fails until a
  new kind is in the table. **`codes`** (sender `Email:Smtp:FromAddress`, account `Email:Smtp`): `email.sign-in-code`,
  `email.account-notice` (passkey added, role granted or activated, account reset, MP link and office changes),
  `email.email-change-code`, `-taken`, `email.email-changed`, `email.email-restored`, `email.organisation-code`,
  `email.mp-takeover-link`. **`notices`** (`Email:Notices:FromAddress`, `Email:Notices:Smtp` when its host is set, else the common
  account; secret `notices_smtp_password`): every other `email.*` kind (follow, gathered, comment, moderation, report-decided,
  writing-restriction, feedback reply and notice, organisation notice, profile notice, MP-response notice, office
  invitation, digest-review). **`mp`**: the three `email.mp-*` kinds (`Email:Mp`). **`alerts`**: `email.alert` and
  `email.alert-test` (`Email:Alerts`, secret `alerts_smtp_password`), no ceiling. Each other stream has a daily ceiling, the
  settings `Email:CeilingCodesPerDay`, `Email:CeilingNoticesPerDay`, `Email:CeilingMpPerDay` (0 = none, group "Laiškų siuntimo
  ribos" on the settings screen), the rule `StreamCeilings.Remaining`; the dispatcher counts `notify.stream_send` (one row
  per email sent, purged after two days by the daily clean-up) and the rows under an unexpired claim, in one statement under an
  advisory lock, and leaves a stream at its ceiling out of the batch (`kind <> ALL(held)`), its rows untouched. The dispatcher
  (`OutboxDispatcher`, design 6.8) claims (`ClaimAsync`: `FOR UPDATE SKIP LOCKED`, then `notify.outbox.claimed_until` = now + `Lease`,
  15 minutes, each stream's share cut to its ceiling), sends the rows by `Outbox:Senders` (4) loops at once
  (`SendRowsAsync`, sharing one `Batch`; tests of an order or of a stream's stops set 1), with no transaction open, each loop over a connection kept from batch to batch
  (`_held`; closed when a call claims nothing or sends nothing, a loop's own when it breaks off; `SmtpEmailTransport` holds one SMTP connection per
  account, shared by the streams without their own, and, when the server dropped a kept one, connects again once for that message), and finishes each row in its own
  transaction matched on its lease (`SentAsync`, `FailedAsync`, `SuppressAsync`, `ReleaseAsync`); a finish that fails is logged and
  leaves the row claimed until the lease runs out; rows not started within `StartWithin` (10 minutes), of a stream paused
  mid-batch, or left when the worker stops go back untried; so does the rest of a batch when a code comes due while it is going
  out (`CodesWaitingAsync`, asked before each non-code row after a loop's first, not while the codes stream is held or paused). `SmtpRefusals.Classify` (Notifications/Transports) says whether a
  failed send is about the recipient's `Mailbox`, the `Sender` (a failed login, a reply to `MAIL FROM`, enhanced 4.7.x or
  5.7.x, reply text about a limit, quota or rate), `Unreachable` (the mail server could not be reached or talked to: socket,
  TLS, timeout, a broken reply, a 421 about no policy or limit) or `Other`: `Mailbox` deletes the row and, on an MP kind only, suppresses
  the address, for the first four in a row of a stream (`notify.mailbox_refusal_run`, counted in the finish's transaction, reset by `SentAsync`;
  `SmtpRefusals.IsDeadMailbox`): the fifth and later are failed attempts with backoff and, on the MP stream only, pause it for `StreamPause`
  (`EmailStreamDispatchTests.Five_mailbox_refusals_in_a_row_…`); 5.1.7 and 5.1.8 are `Sender`; `Sender`
  leaves the row due and untried and pauses that stream for `SmtpRefusals.StreamPause` (one hour, in the worker's memory)
  while the others go on, and `Unreachable` does the same for `SmtpRefusals.UnreachablePause` (two minutes), so an outage
  fails no row. A row that gives up is logged as an error (`LogFailed`: the kind, no address) and counted on the last line of `jobs list`; one that gave up after `Outbox:MaxAttempts` is due again by the worker's `jobs outbox-retry`
  (`IOutboxRetry`, `OutboxRetry`: attempts back to 0, its MP delivery back to `queued` or `introduced`; `JobsCommandTests`). Tests: `EmailStreamTests` (unit), `EmailStreamDispatchTests` (integration, a fake transport, or real SMTP to `FakeSmtpServer`
  in `Infrastructure/` for the kept and dropped connection).
- **Whether emails go (design 9.4).** `GET /health/email` (`EmailHealthCheck`, Web/Services/Problems.cs) asks `IOutboxHealth`
  (`OutboxHealth`, Notifications/Outbox/OutboxAlerts.cs, in the web host: the worker may be what has stopped) and answers 200 `ok` or 503
  with the words of `EmailAlertCodes` (Lt2.Vocabulary), its answer kept for `EmailHealth:KeepSeconds` (10; 0 in tests). The rule is `OutboxAlertRules.Stopped` over each stream's `StreamState`;
  the dispatcher writes `notify.pulse` (`Pulse.Outbox`) at most every `PulseEvery` (30 seconds). Tests: `OutboxAlertRuleTests` (unit),
  `EmailAlertTests` (integration).
- **The site's own alerts (design 9.4).** The kinds are `AlertKinds`; each is one `IAlertSource` (SharedKernel) in the module that owns
  its data: `ImportLateSource` (Parliament), `RegistrationsSource` (Identity), the rest in `Notifications/Alerts/AlertSources.cs`
  (`SiteCertificate` reads the certificate of `Site:Address`). `AlertsJob` (every 5 minutes) runs `IAlertCheck`
  (`AlertCheck`): the pure `AlertRules.Take` says which email a reading calls for (`AlertSteps`), one `email.alert` per moderator or administrator
  who chose the kind (`notify.alert_receiver`; the address from `IStaffAddresses`), with `ReplaceKey` `alert:{kind}:{user}`. A job or a command says how its run went through `IPulses`
  (`PulseNames`; `AgendaDocumentsJob`, `jobs backup-done`). An alert's sentence is `Alert.Detail.{kind}`
  in `EmailTemplates.resx`, written into `notify.alert.detail` so the page shows the same. A new alert: a constant in `AlertKinds`, its source, and its texts (`Alert.Name.`,
  `Alert.Detail.`, `Alert.What.`; `AppealUi` `Alerts.Kind.`, `Alerts.When.`), which `AlertTemplateTests` asks for. The page is
  `AlertsStaff.razor` over `IAlertsApi` (`/api/v1/moderation/alerts`, `AlertReads`, `IAlertChoices`). Tests: `AlertRuleTests`,
  `AlertTemplateTests` (unit), `AlertsTests` (integration).
- **Demonstration emails (owner, 2026-11-20).** `migrator --demo-emails` (`DemoEmails`, `src/Lt2.DemoData`, through `IOutbox`) queues one email of every
  outbox kind in `EmailStreams`, and of each variant a kind has, from invented data to `NAME@pavyzdys.test`, written with the real
  payload types and `OutboxMessage.Create` through `OutboxWriter`, so the worker renders them with the real renderers and Mailpit
  lists them by name. Refuses unless `Demo:Allowed` and `Email:Caught` are both true (the migrator gets `Email__Caught` from
  `LT2_MAIL_CAUGHT`); writes outbox rows only. `DemoEmailTests` fails for a kind without a demonstration, renders every one and
  checks no bare long address, every linked address also in the plain part, no placeholder left. How to look: `agents/testing.md`.


**Navigation (design 8.21, built 2026-11-16; owner, 2026-11-17, 2026-11-19; 8.28.2).** **One list,** `MenuSections.Items`
(`Lt2.Web.Client/Components`), holds every item of the menu and the footer: its address, its `MenuPlace` (`Bar`: the menu and the
phone's bar; `Menu`: the menu and "Daugiau"; the account item; the footer's "Apie" and "Dalyvauti"), and its texts in `UiText`:
`Menu.{Key}` the name and `Menu.{Key}.Line` the one line that says what the page is. The menu, the bar, the
footer and "Kur ką rasti" on `/metodika` (`Components/Parliament/WhereToFind`, `#where-to-find`, 8.28.4) are drawn
from it; element ids are `nav-{Slug}`, `bar-{Slug}`, `foot-{Slug}`, `where-{Slug}`. Unit `MenuTests` fails for an item
without a name or a line. The menu has one level (owner, 2026-12-28): `a.top__link` for "Projektai", "Balsavimai", "Seimo nariai", "Suvestinės",
"Statistika", from 48rem, and before them a member's "Veikla" (`MenuPlace.Member`, `#nav-activity`, `#bar-activity`, in no visitor's page); under it they are `Layout/PhoneBar` (`nav#phone-bar`, fixed at the bottom, three items, a member's four, and the disclosure
`details#bar-more`, closed by `js/lt2-account.js` like the account item through `data-nav-menu`). `--bar` in `lt2.css` is the bar's
height, 0 on a wide screen: whatever is fixed at the bottom of the window stands above it. `MenuSections.CurrentMark` says
`page` on an item's own address and `true` under it (a vote, a bill, a profile, a summary's date page). The five lists are headed by
`Layout/PageHeading` (their own name and the "i" `#page-what`) with the views and the switch in `div.list-tabs` on the list's sheet, or the search and filters in `div.stack.list-top`; "Projektai" has the views
"Artimiausi", "Svarstomi", "Pasiūlymai", "Baigti" (`<ProjectViews>`). The
account item (`Layout/AccountMenu`, `#account-menu`) and, in a staff session, `Layout/StaffMenu` (`#staff-menu`) are `<details
data-nav-menu>` the server renders whole: the four account screens (`AccountTabs.Screens`, `#nav-profile` …), "Atsijungti" (the
server-rendered sign-out form), `#nav-terms`, `#nav-staff-key` (`StaffSessionPage.Link` with the page to come
back to); the staff screens `#nav-queues` … `#nav-jobs`. An MP's list is the header link `#nav-mp-bills` ("Kreipimaisi"; in a staff session it is in the account item, `MenuOffer.MpItem`). What a session is offered is `IIdentityModule.GetSessionMenuAsync`
(`SessionMenu`, from the request's one `SessionFacts` read), read by the middleware `Services/SessionMenuRead` (`MenuOffer`) before the page renders, as
`InventedDataNotice` is; beside it the middleware reads the organisations the person represents (`IOrganisations.MineAsync`, not the closed ones), links
under "Organizacijos" (`[data-own-organisation]`). `js/lt2-account.js` closes them (Escape, a press outside, focus leaving). The button is the person's own name (`[data-account-name]`: the display
name, or the address while there is none), cut by CSS at 10rem; under 68rem it is `<Icon Name="person">` and the name is `#account-name` in the
panel. `Hello` puts a saved name there, and `AccountSecurity` a changed address, through `IPageAccount.ShowNameAsync` (`lt2Account.named`); after a staff role's
activation `AccountSecurity` reads the page again in place (`Navigation.Refresh()`), which brings `#staff-menu`. **No other member's name or address is in it**, and
the rest of the header is the same for every member without a role apart from the antiforgery token (`NavigationTests`). A new staff screen goes on `StaffMenu`'s list. The footer, on
every page (token pages from emails included), holds "Naršyti" (the menu's sections in its order, `MenuSections.Browse`, ids `foot-tab-…`, `foot-mps`, `foot-statistics`,
nothing marked current; owner, 2026-11-19: no scrolling back to the top; the heading awaits a native read), "Apie"
(Metodika, Moderavimo taisyklės, Naudojimo taisyklės, Privatumas, Kontaktai), "Dalyvauti" (Organizacijos, Atsiliepimai), the theme
switch and the trial line. `/metodika` is called "Metodika".

**Contacts (design 8.37).** `/kontaktai` (`Components/Pages/Contacts.razor`) and the account on `/parama` (`#pledge-transfer`) read `OperatorDetails`;
`LegalText.resx` repeats the name and code (`NavigationTests` compares them).

**Terms of use (design 8.22.2).** `/taisykles` and `/privatumas` are static pages from `LegalText.resx` (drafts for the lawyer;
"[bus įrašyta]" marks what the owner has not given). Registration has the required box "Sutinku su naudojimo taisyklėmis"
(`CompleteRegistrationRequest.AcceptsTerms`, checked by the validator and again in `CompleteRegistrationHandler`); the accepted
version is a consent of kind `terms` (`TermsOfUse.Version`, SharedKernel; the client's `TermsText.Version` is the same). A changed
text gets a new, later version: every member is asked again. A member whose accepted version is missing or behind
(`TermsOfUse.NeedsAcceptance`; `GET /me` says `termsRequired`) is sent to `/taisykles/sutikimas` after signing in and by
any island refused with `terms.required` (`InteractiveBase`); until they accept, reads work and every API write is refused in
one place, `Security/TermsGate` (before authorization, so a new write route is covered by default; one statement per write,
`TermsHandlers.RequiredAsync`, the rule `TermsHandlers.Required`; `TermsTests` sweeps every mapped write), except `TermsExemptions.Routes` (accepting, signing out, deleting the account, the MP mail token routes, a
member's stop link `POST /notices/{token}/stop`, the old address's link back `POST /me/email/restore` (design 6.2), and
(owner, 2026-11-17) withdrawing a consent: `DELETE /me/profile/public`, `DELETE /me/consents/positions`,
`DELETE /me/party-support`, `DELETE /me/party-support/public`; giving one again stays refused, and so does the "Profilis"
form, `PUT /me/profile`, even when it only unticks a box). The export is a read. The version stays 2026-11-17 until the
launch although the text changed while building (owner, 2026-11-17): nobody accepted an earlier one. The server-rendered feedback form asks the same question. Pending accounts accept with their registration;
the invented demonstration members get the consent like their others (`--demo-appeal`, repeatable).

**The sign-in page's passkey offer (design 6.2).** The form of `Pages/SignIn.razor` carries `data-passkey-offer` (the options' address);
`js/lt2-passkey.js` (every page, a few lines) then fetches `js/passkeys.js` and calls its `offer`: a WebAuthn request with
`mediation: "conditional"`, without the options' `timeout`, which 1Password is reported to obey. `SignInFlow PasskeyOnly` takes the picked one with
`Passkeys.OfferedAsync` (`offered`), signs in, and on `passkey.invalid` asks again once with new options (the button's way).
The page's form stands for one visit in that module: who waits is settled with null when it is left (`stopOffer`), and a picked passkey goes only to
the taker of the same form. `create` and `get` end a waiting offer first; a password manager may ignore that or answer with nothing, and both are
handled there. The script and the island must import the one unfingerprinted `/js/passkeys.js`, or they would not share its state.
The options have their own limit (`RateLimitPolicies.PasskeyOptions`). Tests: `SignInComponentTests`, `RateLimitTests`, `PasskeyTests` (E2E: the
virtual authenticator answers the offer at once, so `SignInWithPasskeyAsync` presses nothing; `PasskeyBrowser.AnswerAsync(false)` leaves it waiting).

**Bot check (design 6.2, 6.4).** `GET /api/v1/bot-check/challenge` (`BotChallengeEndpoint`, `ApiRoutes.BotCheck.Challenge`,
`BotChallengeResponse` in `Lt2.Api.Contracts/Auth`) and `botCheck` on `RequestCodeRequest`, which
`RequestCodeHandler` checks first through `BotCheck.CheckAsync` (`Identity/Application/BotCheck.cs`,
rules in `Domain/BotCheckRules.cs`); `IIdentityModule.RequestSignInCodeAsync(CodeRequest)` and `NewBotChallengeAsync`. The
sign-in page's server form (`data-botcheck`) is solved by `js/lt2-pledge.js`, as the pledge form. The
island: `SignInFlow` calls `BotCheckBrowser.PrepareAsync` when first shown (interactive, not signed in), takes the
solution with `SendCheckedAsync` for asking for a code and asking again, retries once on `bot-check.failed`
with a new solution, shows `BotCheck.Working` only after 400 ms, and prepares the next solution after each request; the script
is `Lt2.Web.Client/wwwroot/js/lt2-botcheck.js` (`prepare`, `take`; no worker, no storage; `crypto.subtle` in batches of 256).
Settings `BotCheck:Enabled` / `MaxNumber` / `ChallengeMinutes` in "Saugumo ribos". Tests: `BotCheckRuleTests` (unit),
`BotCheckTests` (HTTP), the island's in `SignInComponentTests`, `BotCheckScriptTests` (architecture); `TestBrowser.PostAsync`
solves a challenge for a `RequestCodeRequest` whose `BotCheck` is null (`BotCheckSteps`), and a test of the
refusal sends `BotCheck = ""` or a raw string body; end-to-end steps that post straight to the API use `E2ESteps.BotCheckAsync`.

**One form for signing in and registering (design 6.2, owner 2026-12-28).** `Components/Pages/SignIn.razor` (Lt2.Web, static)
is a server form (`#sign-in-form`, `[SupplyParameterFromForm]`) that posts to `/prisijungti` and calls
`IAuthApi.RequestCodeAsync` on the server (`ServerAuthApi`; on `ServerWriteTests`' list of form writes), then renders
`<SignInFlow Email=…>` from the code on; its passkey button is `<SignInFlow PasskeyOnly="true">`. `RequestCodeHandler`
(`Identity/Application/SignIn`) is the one request for new and known addresses: `POST /auth/code` and the form; there is no
`/auth/register`. The last step (`Step.Complete`) carries `#registration-steps` and, when `MeResponse.InvitationNeeded`,
`#complete-invite`. The page and the endpoint share `RateLimitPolicies.CodeRequest` (`Posts(…)`: only a POST counts; a page's
refused post gets `PageLoad.WriteShortPageAsync`). `lt2-invitation.js` fills the form's hidden invitation field and, on a page
marked `data-posted`, makes a reload a plain GET. Tests: `SignInComponentTests`, `RegisterTests`, `RateLimitTests`;
`SignInFormSteps.PostSignInFormAsync` posts the page's form in an integration test.

**Accounts.** Registration is by email only, by invitation during the closed trial (an MP office member's invitation counts
as one, owner 2026-11-17, design 8.5.3), with a self-declared age of 18 or older. An account is pending until its address is proven; the display name, the age declaration and the terms of use are
asked after the code, never before. One account per normalised address. Each account has a level worked out by `PersonConfirmationRules.LevelOf` and never stored (`email` once proven; `none` stays on an account registered on a trial site
without email, `Registration:WithoutEmail`, where `RequestCodeHandler` signs a new address in and answers
`RequestCodeResponse.SignedIn`; `RegistrationWithoutEmail` refuses to start without both `Email:Caught` and `Demo:Allowed`; `RegistrationWithoutEmailTests`,
and `AccountHeader` asks for a passkey, `#passkey-needed`, by `MeResponse.EmailProven`); `person` while the
identity is confirmed, next paragraph). Every member has one personal invitation code (replaceable; uses unlimited unless
`Registration:PersonalCodeUses` is set) and sees only how many registered with it; administrators see numbers per day,
code and level, and every team code (`InvitationStats.TeamCodes`, usable first; `#inv-team-table`, one statement field for
its switches), never who invited whom, and can switch codes off. Invitations are never combined with sides.
While `Registration:RequireInvitation` is off nothing asks for a code (owner, 2026-12-24): `IAuthApi.GetRegistrationAsync`
(`AuthReads`, `RegistrationInfoEndpoint`) tells `SignIn` (`#invitation-needed`; a link's code gives `#invitation-brought`), `SignInFlow` (`InvitationRequired`), `Home`
(`#home-trial`) and `Terms` (`LegalDocument.Without`); `MyInvitationResponse.Needed` hides the typed code; `RequestCodeHandler` (always) and
`CompleteRegistrationHandler` pass over a code that does not work while no invitation is needed (`OpenRegistrationTests`); `SignIn` drops one too long to be a code.
A member changes the display name with the "Profilis" form (`PUT /me/profile`, `ProfileHandlers.SaveAsync`, design
8.28.5; the designer's proposal awaiting the owner): the registration's rule (60 characters, empty allowed), refused under a
writing restriction (asked of Appeals through `IWritingRestrictions`), as often as the member likes (owner, 2026-11-16; the
form's rate limit guards against a runaway script), audited without the names (`profile.display-name-changed`), no earlier
names kept. Names are read live everywhere, so a
change shows beside older arguments too.

**Confirming one's identity** (design 6.2, 6.6; owner, 2026-12-24; off: `Identity:Enabled`). Identity `Application/Confirmation/`:
`PersonConfirmationHandlers` (start, complete, remove; by hand `ConfirmByHandAsync|RemoveByHandAsync`, the code read by `LithuanianPersonalCode`), `IPersonProvider` with `Authentigate` (OpenID Connect, Microsoft.IdentityModel; claims
read: country, personal code, age over 18; nothing else) and `TrialPersonProvider` (`Identity:InventedProvider`, refused without `Demo:Allowed`), `PersonKeys`
(the hash; `Security:PersonHashKey`), rules `PersonConfirmationRules`; every write that depends on who is confirmed, the account's deletion included, under `IdentityLocks.ConfirmationsAsync`; tables `person_confirmation`, `person_confirmation_attempt`.
Routes `GET|DELETE /me/identity`, `POST /me/identity/start|complete` (`IdentityRoutes`), administrators' `POST /admin/accounts/identity/confirm|remove` (`IdentityByHandEndpoints`, the form `AccountIdentity` on "Paskyros"); pages `MyIdentity` (`#identity` on "Saugumas ir
duomenys"), `IdentityReturn` (`/paskyra/tapatybe`, an island: it posts `state` and `code`, drops them from the address and leads back to where confirming was started: links to confirming are `IdentityRoutes.ConfirmLink(path)`, whose page stays in the address until `IdentityOrigin.KeepAsync` puts it, marked, in the tab at the press that starts; `IdentityOrigin.TakeAsync` reads it back; the way back `AfterConfirming`; forms on
that page post to `FormAddress`, never the query) and `InventedIdentity` (`/paskyra/tapatybe/bandymas`). Appeals is told through `IConfirmedPersons` in Identity's
transaction; `ConfirmedPersons`, `ConfirmedCounts` and `ConfirmedRules` count at night (job `confirmed-counts`, 03:35) into
`bill_record.confirmed_for|against` and `confirmed_support`, read as `SideCounts.ForConfirmed|AgainstConfirmed` and shown by `SideConfirmed`; none read or counted while `Identity:Enabled` is off (`SettingRules.ConfirmedMinimumAsync`, null then; `IdentityConfirmationResponse.Counting` for the account's part).
Locally: `deploy/standin.env` has the invented provider and `--identity-confirmation` switches the setting on; `--demo-appeal` marks three in ten of
XVP-0412's invented people (`DemoConfirmed`). The one note under a side's number, confirmed persons or older accounts: `SideNotes.OfConfirmed` (Vocabulary), `SideNote.razor`, `SurgeNote.razor`, the MP email's `SideNote`. Tests: `IdentityConfirmationTests`, `ConfirmedRuleTests`, `PersonConfirmationTests`, `MyIdentityTests`.

**Invitation to confirm** (design 6.2, 8.12.1): `MeResponse.IdentityInvited` (decided in `AccountHandlers`), shown by `Hello` (`#identity-invite`) and, after a press, by `SidePicker`
(`#side-identity`; the voting sheet's also after a press of the pair by the arguments, `MyBillState.Changed`).

**Confirmed name** (design 6.2; owner, 2026-12-29; off: `Identity:ConfirmedName`, and only with `Identity:Enabled`: `SettingRules.ConfirmedNamesAsync`). The box
`#identity-show-name` in `MyIdentity` sends `IdentityStartRequest.ShowName`; the attempt keeps `with_name`, the provider is asked for `given_name family_name` only then,
`ProfileRules.ConfirmedName` writes it as a name, and `PersonConfirmationHandlers.TakeNameAsync` sets `profile.display_name` with `name_confirmed`. The mark is cleared by
`ProfileHandlers.SaveAsync` (a changed name) and `EraseAsync` (a removed confirmation). Shown by `<NameMark>` (a `Hint` with the icon `confirmed`) from `ReasonResponse.NameConfirmed` and
`CommentAuthorResponse.NameConfirmed`, read with the name in one row through `IParticipants.ShownNamesAsync` (no mark while switched off), by `MemberPage` (`#member-name-confirmed`)
and `Hello` (`MeResponse.NameConfirmed`). `MyProfile` asks before it changes such a name (`#name-change-warning`). `IdentityConfirmationResponse.NameTaken` is the stored fact, whatever the
switch. The write checks under the locks that the attempt still has its session (`EraseAsync` ends all of them) and that the name may be shown. Tests: `ConfirmedNameTests`,
`PersonConfirmationTests`, `ProfileRuleTests`, `MyIdentityTests`.

**Speaking for an organisation** (design 6.2, 8.14.14; owner, 2026-12-24; `Identity:RepresentativesFrom`, "off" or a day; kept together with
`Identity:Enabled` by `SettingKeys.Conflict`). Rules `RepresentativeRules` (Identity `Domain`), the session's standing
`RepresentativeAccess` (`IRepresentatives`), codes `RepresentativeCodes`. `OrganisationReads.RepresentativeAsync` makes the
`Representative` every speaking method of `IOrganisations` takes; `IComments` takes `organisationRefusal`. `RepresentativeNotices`
(Appeals, `ISettingEffect`) emails the representatives when a day is set. Pages: `RepresentingStep` in place of the action
(`OrganisationPositions`, `OrganisationManage`, `NewOrganisation`, `OrganisationInvite`, `CommentThread`); `PasskeyLock` around "Sukurti prieigos
raktą". A lost passkey: `POST /me/identity/start` with the purpose `passkey`, or an administrator's `POST /admin/accounts/identity/passkey-code` and the
member's `POST /me/identity/passkey-code`; then `PasskeyHandlers.ReplaceAsync`. Tests: `RepresentativeRequirementTests`, `RepresentativeRuleTests`,
`RepresentingStepTests`.

**Changing the email address (design 6.2; owner, 2026-11-19: "Yes, build it", the five points in `design/12-decisions.md`).**
`Identity/Application/Email/EmailChangeHandlers` behind four routes (`Lt2.Web/Endpoints/Me/EmailChangeEndpoints`), codes only in
bodies: `POST /me/email/proof-code` (202) sends the code to the address in use: the account's own sign-in code
(`SignInCodeIssuer`, its limits and known-browser allowance) with `SignInCodeEmail.Purpose` = `email-change`, which only changes
the email's words (`EmailProofCode.*`); `POST /me/email/change` (`EmailChangeRequest`: `email`, `proofCode`; 202, empty) checks
the address (`email.invalid`, `email.disposable`, `email.same` by `EmailAddress.Same`, normalised), then the proof
(`EmailChangeRules.Proof`, pure, `EmailChangeRuleTests`): a passkey session whose passkey proves it
(`EmailChangeRules.PasskeyProves`, owner 2026-12-14: `identity.user_passkey.added_in_proving_session`, set by
`PasskeyCeremony.StoreAsync` when `PasskeyHandlers.AddAsync` runs in such a session, or Identity's `Data.CreatedAt` at least
`PasskeyProofAge` ago; read into `SessionFacts.SessionPasskeyProves`, `PoliticianState.PasskeyProves`, `GET /me`
`passkeyProvesEmailChange`); otherwise, as a code session, only with `proofCode`
(`email.proof-required` without it, `auth.code-invalid` on `proofCode` for a wrong one, used up by `SignInCodeUse`, shared with
the code sign-in); a staff account only its staff-passkey session freshly confirmed (`passkey.staff-required`,
`passkey.confirmation-required`), the MP's own account only a passkey session (`mp.passkey-required`). Then, under
`IdentityLocks.EmailChangeCodesAsync` (the account; confirming, putting back and deleting the account take it first too, so a deletion
reads the address the waiting emails are at) and, after it, `EmailAddressAsync` (the new normalised address), the sign-in code's two settings count every row of
`identity.email_change` to that address (beyond them nothing is sent, same answer); the account's earlier rows are replaced; a
code goes to the address (`email.email-change-code`, `EmailChangeCodeEmail`), or, when a member's account holds it, that
account's own address is told and no code is made (`email.email-change-taken`, a row without a hash still counted).
`POST /me/email/confirm` (`EmailConfirmRequest`, 200 `EmailChangedResponse`) takes the newest open row, only from the session that
asked (`session_id`), with `SignInCodeRules.Check` (ten minutes, five attempts, single use; `auth.code-invalid` for all), and in
one transaction: an account only pending on the address is deleted with its unsent emails (`outbox.ForgetAsync`), a member's
account that took it meanwhile refuses; `profile.normalized_email`, Identity's `Email`/`NormalizedEmail` and the security stamp
change (`UserName` is the id, not the address); every open sign-in code and change code ends; the other sessions are deleted;
`identity.email_restore` gets the old address with the hash of a `OneTimeCode` (seven days, `EmailChangeRules.RestoreLifetime`);
audit `account.email-changed` (`proof`, `sessionsEnded`, `pendingAccountRemoved`; no address); the old address is told
(`email.email-changed`, `EmailChangedEmail`: when, `EmailAddress.Mask` of the new one, `/paskyra/el-pastas/grazinti#CODE`, the
page and the code to type). After the commit the session is signed in again under a new key as what it was
(`SessionSignIn` with the row's method and passkey). Passkeys, known browsers, invitation codes, an MP's link stay (the link back
removes passkeys, below); the MP offer
reads the current address (`PoliticianHandlers.MineAsync`). `POST /me/email/restore` (`EmailRestoreRequest`, 204;
`AllowAnonymous`, the group's antiforgery and Origin filter, `RateLimitPolicies.OneTimeCode`, on `TermsExemptions.Routes`)
puts the old address back under the account's lock and then the address's, refuses with one answer (`email.restore-invalid`) an unknown, malformed, used or
expired link and an old address a member's account holds by then (an account only pending on it goes), ends the account's
other links back, its codes and every session (and signs the asking browser out if it was that account), removes the passkeys
added since the change was asked for (`email_restore.change_started_at`, `EmailChangeRules.RestoreRemoves`; a staff passkey
among them is cleared from the profile), audits `account.email-restored` (`sessionsEnded`, `passkeysRemoved`; no actor, no address) and tells the address it replaced (`email.email-restored`). The four emails are
`EmailChangeTemplates` (Notifications). The maintenance job deletes change rows after a day and links back once used or
expired; both tables go with the account and are withheld from `lt2_readonly`; the export holds only the address in use.
The part is `MyEmail` (`Lt2.Web.Client/Pages`, `#email-address`, first on "Saugumas ir duomenys"): it reads `GET /me` in the
browser only (nothing personal in the served page), "Keisti adresą" opens the steps in place (proof: `PasskeyStep` with its
`Text`, or "Siųsti kodą"; in a passkey session whose passkey does not prove it, with the note `EmailPart.PasskeyRecent`
(`#email-passkey-recent`); a staff account's step is the staff `PasskeyStep`; then the address; then the code), a staff
account's `passkey.confirmation-required` is answered by a passkey confirmation and the same press again, and on success the
part shows the new address and the page reads its sessions again (no reload). The link's page is `EmailRestore`
(`/paskyra/el-pastas/grazinti`, no sign-in, `<CodeEntry>` without a `#`, one press "Grąžinti ankstesnį adresą", then a full load
to `/prisijungti`). Tests: `EmailChangeTests` (integration, E2E), `EmailChangeRuleTests`, `EmailChangeTemplateTests`,
`MyEmailTests` (bUnit).

**A full lock of an account (design 8.3; the owner, 2026-11-19: administrators lock, the recommendations as written).**
`POST /admin/accounts/lock` and `/unlock` (`AccountLockEndpoints`, `Policies.Administrator`, `FreshConfirmation`,
`AccountLockRequest`: `email`, `statement`, validator in `Lt2.Api.Contracts/Admin/RoleDtos.cs`) call `IIdentityAdministration.LockAccountAsync|UnlockAccountAsync` (`RoleAdministration.SetLockAsync`,
Identity): `StaffStatements.Check`, the account by address (`account.not-found`), not oneself (`account.lock-self`), no active
staff role by `StaffAccess.ActiveRolesAsync` (`account.lock-staff`: reset it first), then in one transaction `identity.profile.locked_at`
set by a conditional update (`account.locked` / `account.not-locked` when it changed nothing), the account's sessions deleted and
its open codes used up, audit `account.locked` (`statement`, `sessionsEnded`) or `account.unlocked` (target the id, no address),
and an `AccountNoticeEmail` (`AccountNotices.AccountLocked|AccountUnlocked` with `Statement` and `Contact` = `Moderation:ContactAddress`;
`AccountNoticeTemplate`: the lock's text says to write to the team and that erasure is asked for by writing, no "was it you"
line). The lock is read where the account would sign in or be sent a code. Every sign-in asks `SignInManager.CanSignInAsync`, which is
`LockAwareSignInManager` (registered in place of Identity's own) and refuses a locked account; every passkey ceremony goes through
`PasskeyCeremony` (Application/Passkeys: `VerifyAssertionAsync` checks the assertion, `CanSignInAsync`, the expected account and passkey,
then stores the signature counter; `VerifyAttestationAsync` checks the attestation, the account and `CanSignInAsync`, and the flow stores
the passkey with `StoreAsync` in its own transaction), so passkey sign-in (`passkey.invalid`), the passkey and staff sessions started in
place (`passkey.invalid`, `passkey.staff-required`), the fresh confirmation (`passkey.staff-required`), adding a passkey, the MP's
take-over and the office acceptance (`passkey.not-added` for a passkey made now, `passkey.invalid` for one the account has) all refuse it,
each with its own answer for any failure (`AccountLockTests`). Where the decision comes before that check, `AccountLocks` is read
directly: `IsLockedAsync` in `SignInCodeIssuer.IssueAsync` (code request, email-change code:
nothing sent, same answer) and `RegistrationTakeoverLinks`, `IsLocked(profile)` in `CodeSignInHandler` before the code is used up
(`auth.code-invalid`) and in `RequestCodeHandler`'s trial sign-in; public profiles by `PublicProfileDirectory` (`locked_at IS NULL` in every
query, `FindAsync` answers `Retired` so the page and `GET /members/{id}` say 410) and `ProfileModerationHandlers.ReportAsync`;
follow emails by `ParticipantFacts.IsLocked` (`ParticipantDirectory`), skipped in `NoticeDelivery.WriteAsync`. Statements of reasons
and report notices still reach a locked account (they use `IParticipants.FindAsync`, not the follow path). The screen is
`AccountsAdmin` (`/administravimas/paskyros`; its first section ends an MP's link, design 8.5.2: `GET /admin/mps/links`
(`EndMpLinkEndpoint`, `MpLinkList` joins `IPoliticians.LinkedAsync` with `IMpDirectory.MpsAsync`, `AdminMpLinkResponse`: slug, name,
since, nothing of the account) fills `Links`; "Baigti ryšį" opens one statement form at a time under its MP (`_ending`), `EndMpLinkAsync`
with the same passkey dance, then the list is read again; `MpLinksScreenTests` (integration), `AccountsAdminPageTests`);
`Nav.Accounts` in `Layout/StaffMenu`): it asks `GET /me` for an active administrator role (`Administrator` persistent state), else `#accounts-refused`
and the staff `PasskeyStep`; address and statement, "Užrakinti paskyrą" / "Atrakinti paskyrą", the staff passkey asked on the same press
when `passkey.confirmation-required`, the fields kept until the action goes through and then cleared (the address is never shown
again). Tests: `AccountLockTests` (integration), `EmailRhythmTests.A_locked_accounts_follows_send_nothing`, `AccountsAdminPageTests`
(bUnit), `NotificationTests` (the lock's email).

**The lock from an item and the list of locked accounts (design 8.3; the owner, 2026-11-19: administrators cannot find an address to type).**
Same file `AccountLockEndpoints` (`Policies.Administrator`, `FreshConfirmation` through the one `ActAsync`): `POST /admin/accounts/lock-author`
(`AuthorLockRequest`: `targetKind` of `LockTargets` = `reason`, `comment`, `statement`, `profile` (`Lt2.Vocabulary/LockTargets.cs`); `targetId`; `statement`; validator in `Lt2.Api.Contracts/Admin/RoleDtos.cs`) goes through `AuthorLock.LockAsync`: for the first three
kinds `IAuthorLookup.AuthorOfAsync` (Appeals, `AuthorLookup`: `reasons.author_user_id`, `comments.author_user_id`,
`organisation_statements.written_by_user_id`, the same columns the writing restriction reads; `reason.not-found`, `comment.not-found`,
`statement.not-found`), for `profile` the id is the moderation id `ProfileModerationResponse.Id` (the account id the profile queue already
carries); then only the id goes to `IIdentityAdministration.LockAccountByIdAsync` (the same `SetLockAsync` as by address: statement, not
oneself, no active staff role, one transaction, audit, one email; `account.not-found` for an id no completed account holds). The kinds
are exactly the places the restriction reaches an author, plus the profile; an MP's response has none, an organisation's statement locks
the person who wrote it (`written_by_user_id`), as `RestrictWriterOfStatementAsync` does. `GET /admin/accounts/locked`
(`LockedAccountResponse`: `id`, `displayName`, `lockedAt`, `statement`; `IIdentityAdministration.LockedAccountsAsync`, newest first) and
`POST /admin/accounts/{id}/unlock` (`StatementRequest`, `UnlockAccountByIdAsync`) serve the list; the statement is kept in
`identity.profile.locked_statement` (cleared on unlock). The menus: `MyAccountState.IsAdministratorAsync`
(`GET /me` active role `administrator`, asked once, never while prerendering) lets `ModerationActions` (argument, where "restrict" is
offered), `CommentModerationActions`, `OrgModerationActions` (a statement where "restrict" is offered) and `ProfileModerationView` add
`lock` last, after hiding in the one run set apart; `<LockAuthor>` (`Lt2.Web.Client/Appeals`) is the form (the sentence `Acc.Lock.Sentence`,
the statement, the passkey asked again on the same press, then the same request once more, the statement kept). `AccountsAdmin` shows the
list ("Užrakintos paskyros": `Reasons.Anonymous` for a person without a name, `Acc.Locked.*`) between the MPs and the address form
(the secondary way, "Pagal el. pašto adresą"); "Atrakinti" opens one statement form at a time. Tests: `AuthorLockTests` (integration),
`LockAuthorTests` and `AccountsAdminPageTests` (bUnit).
**The account screens (design 8.21; the owner, 2026-11-16: "split into several forms", replacing the one page in four
parts; under `/paskyra`, the owner, 2026-11-16: "the url sveiki reads strange, change it"; `/sveiki` is gone, no redirect).** Four screens, each its own page with its own forms, joined by `<AccountTabs>` (`Lt2.Web.Client/Components`, the
`#account-parts` tabs in the look of `ProjectViews`, plain links on the screen's one `.sheet`, whose parts are `.part`, the words after the first in `.account-views__rest`, hidden on a phone), with the same title and the terms note:
"Profilis" `/paskyra` (one form, `MyProfile`, below; `Hello` gives it the level and staff roles beside "Vardas" and what stands under them, and after the form `MyMp` and `MyInvitationCode` `#my-invitation`), "Pranešimai" `/paskyra/pranesimai` (`AccountNotices`: `PhoneNotices`, `#phone-notices`, and `NoticeChoices`, `#follow-notices`, in one part; `EmailRhythm`, `#email-frequency`), "Organizacijos" `/paskyra/organizacijos`
(`MyOrganisations`), "Saugumas ir duomenys" `/paskyra/saugumas`
(the email address `MyEmail` `#email-address`, passkeys, a staff role's activation, sessions, known browsers `#known-browsers`, the positions consent
`#positions-consent` for any consent not withdrawn, export and deletion `#my-data`, signing out). What the person follows is a view of "Veikla" (below).
The addresses are `AccountScreens` (`Lt2.Vocabulary/AccountScreens.cs`): links in emails, legal texts and pages are built from it, never
written by hand. A visitor sent to sign in from one comes back to it (`LandingPath` accepts `/paskyra…` and `/veikla…`). Without a page to
return to, signing in, a staff session and accepting the terms land on the front page `/` (owner, 2026-11-17); a
registration just completed lands on "Profilis" with the mark of that visit (`AccountScreens.AfterRegistration`,
`/paskyra#po-registracijos`, only when `SignInFlow` falls back to it; one begun from a bill's page ends on the bill), the MP's
take-over on "Profilis", `#mp-link`. Every screen is
`no-store` and carries `<NeedsScript />`; `IslandsBeforeStartTests` walks all four.

**"Profilis", one form (design 8.28.5).** `MyProfile` (`Lt2.Web.Client/Pages`) is one `.sheet` holding one form with one
button (`#profile-save`): the display name (`#name`), "Apie mane" and "Viešas profilis" (`#public-profile`, gone for the MP's
own account), the party with its consent box and "Rodyti viešame profilyje" (`#party-support`, offered while the form's switch
is ticked). Each consent is its own box, unticked until ticked, with its text inline before it is given. `GET /me/profile`
answers the whole form (`MyProfileResponse`: the name, "Apie mane" and its hiding, the public id and address, both consent
versions in force, `Texts:MaxLength`, the party, the parties to choose from, whether it is shown, `Digest:PartyGroupMinimum`;
composed by the host's `MyProfileForms` from `IMemberProfiles.MineAsync`, `IMpDirectory.PartiesAsync` and the setting).
`PUT /me/profile` takes the whole form (`ProfileRequest`: `displayName`, `about`, `public` + `publicConsentVersion`, `party` +
`partyConsent`, `partyPublic` + `partyPublicConsentVersion`; `start`, what the page opened with) and saves it whole or not at all (`ProfileHandlers.SaveAsync`):
`ProfileFormRules.Check` (Identity `Domain`, pure, `ProfileFormRuleTests`) finds every refusal first, each with the request's
field; an unchanged part is not checked, written or audited (`ProfileFormRules.Changes`), nor one the page did not touch (`ProfileRequest.Start`, `ProfileFormRules.Untouched`; the party's box ticked beside another party than the one held is `party.changed`), so a writing restriction refuses only a
changed name or a written text. One refusal answers with its own status and code; several answer 400 `validation`; either way
`errors` names every refused field (`Error.Refusals`, `Error.All`; `ErrorMapper` keeps a field's own status). What changes is
written in one transaction with each part's consent and audit entry (`profile.display-name-changed`, `profile.about-changed`,
`profile.public-on|off`, `party.public-on|off`). The HTTP validator holds only technical ceilings, so the module names every
field. The separate writes (`PUT /me/display-name`, `PUT /me/party-support`, `PUT /me/party-support/public`) and
`GET /me/party-support` are gone; the withdrawals stay (`DELETE /me/profile/public`, `PartyWithdrawalEndpoints`:
`DELETE /me/party-support`, `DELETE /me/party-support/public`). On the visit after a registration (`#po-registracijos`, read
by the island in the browser, nothing stored) `#profile-optional` says that all of it is optional, "Praleisti" (`#profile-skip-top`,
`#profile-skip` beside `#profile-save`) is a link to `/`, and a successful save, an empty form
included, navigates to `AccountScreens.ProfileSavedHome` (`/#profilis-issaugotas`); a refusal stays. `ProfileFormTests`
(integration) cover the whole form.

**Public profiles (design 8.25; the owner, 2026-11-16: "implement those", before comments).**
- A profile on under an earlier consent text stays on (owner, 2026-11-19; design 8.25.1): `AccountHandlers.MineAsync` sets
  `AccountSummary.OlderPublicProfileConsent` (the profile is on and `PublicProfileConsents.CurrentAsync` finds no live consent to the
  text in force), `MeResponse.PublicProfileConsentOutdated` carries it to the person alone, `Hello` hands it to `MyProfile`
  (`ConsentOutdated`, `ConsentAccepted` re-reads `GET /me`), which shows `#profile-consent-outdated`, "Skaityti galiojantį tekstą"
  (`#profile-consent-read`) and in place the text, a box and "Sutinku" (`#profile-consent`); a save that switches the profile on or off
  settles it locally. `PUT /me/profile/consent` (`ProfileConsentRequest`, `MemberEndpoints`, `IMemberProfiles.AcceptConsentAsync`,
  `ProfileHandlers.AcceptConsentOwnAsync`, behind the terms like any write) refuses another version (`profile.consent-outdated`) and a
  profile that is off (`profile.not-public`); otherwise under `IdentityLocks.ProfileAsync` it ends the earlier `public-profile`
  consents, records one to `PublicProfileConsent.TextVersion` and audits `profile.consent-accepted` (no details); accepting twice
  changes nothing. Tests: `ProfileConsentVersionTests` (integration), `SignInComponentTests` (bUnit).
- Only by the member's box "Viešas profilis" in the "Profilis" form (`PUT /me/profile`), which is the consent `public-profile`
  (`PublicProfileConsent.TextVersion`, SharedKernel; the form's text in `UiText` under that version): the page `/nariai/{name-slug}-{id}`
  (a random ten-character id, `ProfileRules.NewId`; the name part from the current display name by `AddressSlugs.Of`,
  the one slug function MPs' `/p/{slug}` use too; owner, 2026-11-16), indexed, followable, with "Sekėjai: n". The id
  decides: any other name part (a renamed member, the id alone) answers 301 to the current address
  (`Components/Members/MemberAddresses`, before the page); a retired id 410 and an unknown one 404 whatever the name part.
  Every link is `ProfileRoutes.Page(id, name)` (`MemberAddress.Page` in the modules), and the profile's answers carry
  `address`. Switching off withdraws the
  consent and, in one transaction, retires the id (`identity.retired_profile_id`: it answers 410 for ever, never reused),
  ends every follow of it (`IMemberFollowEnd`, Notifications) and removes the link beside every text. An id never issued
  answers 404. Switching on again makes a new id. A display name is needed while public (`profile.name-required`).
- "Apie mane" (`about`): plain text up to `Texts:MaxLength`, written while off too and shown only with the profile;
  `https://` links shown with their host, `rel="nofollow ugc noopener noreferrer"`; own contacts allowed; a personal code
  refused (`ProfileRules.CheckAbout`, `about.personal-code`); a writing restriction blocks writing or changing it (an existing
  text stays); clearing it and switching off stay open (owner, 2026-11-17). "Viešas profilis" off alone is
  `DELETE /me/profile/public` (`ProfileHandlers.SwitchOffOwnAsync`); taking over an MP's profile switches it off too. Reported on the page (`POST /members/{id}/report`, `identity.profile_report`); a moderator hides it with a statement
  emailed to the person, keeps it or restores it (`/moderation/profiles…`, `ProfileModerationView`); a hidden text shows
  nowhere until the person writes another.
- The initials badge (design 8.25.4, owner 2026-11-19): `<MemberBadge ProfileId Name />` (`Lt2.Web.Client/Components`; pure rules `MemberBadges.Initials`
  and `MemberBadges.Colour`, tests `MemberBadgesTests`, `MemberBadgeTests`) stands before every name that links to a profile: an argument (`RecordReasons`),
  a comment's author and the "Sutinka" names (`CommentThread`), the follows list (`FollowList`) and beside the page's heading (`MemberPage`, `div.member-head`).
  It renders only for a non-null profile id and a name with a letter; colour from the profile's public id (not the account id); no picture, no column, no
  API field. Not in the hover card, the moderators' queue, or beside organisations and MPs. Members have no uploaded picture.
- The page (`Lt2.Web/Components/Members/MemberPage`, composed by the host from Identity, Notifications and Appeals) shows the
  name, "Apie mane", the follower number and the member's texts (`IMemberTexts`, Appeals): published arguments and the
  comments they wrote in their own voice that the bill's page shows, on bills whose record is not hidden, newest first, 10 and "Rodyti daugiau" +50 by `?rodyti=` (`ProfileLimits.More`, no script). Never sides, "Man svarbu", follows, invitations,
  organisations, anything written as an organisation or MP, "Sutinku" (the designer's proposal), counts of the person's
  texts, or who follows.
- **The party on the page (design 8.25.9, owner 2026-11-17).** The party already on "Profilis" (`identity.party_support`,
  the form's party), never a free field, shown as "Palaikoma partija: …" on `/nariai/…` only while the profile is public and
  the box "Rodyti viešame profilyje" is on: its own versioned consent `party-public` (`PartyPublicConsent`, SharedKernel; the
  form's `PartyPublicLimits.ConsentVersion`), given by the form's `partyPublic` (`PartySupportHandlers.GiveShownAsync`),
  withdrawn by unticking it or `DELETE /me/party-support/public` (`PartySupportHandlers.HideAsync`, on `TermsExemptions.Routes`), read for the page only through `IPublicProfiles.ShownPartyAsync`
  (`MemberProfileResponse.Party`, null otherwise). Unticking, removing or changing the party and switching the profile off
  (`ProfileHandlers.SwitchOffAsync`, also on deletion and take-over) withdraw it at once; switching on again does not bring it
  back. Never in the card, beside a text or in any list; nothing for the MP's own account (`mp.takes-no-part`); the party
  group rule and `IPartySupporters` unchanged. Audited `party.public-on|off` without the party; in the export.
- Beside an argument, a comment and a "Sutinku" name, the name of a member with a public profile is a link with a card
  (`js/lt2-cards.js`; `RecordReasons` with one `<template>` per profile id from `BillRecordResponse.Cards`, `CommentThread`
  with one per person and thread from `CommentThreadResponse.Cards`); `ReasonResponse.AuthorProfileId`,
  `CommentAuthorResponse.ProfileId` and `CommentAgreerResponse.ProfileId` are null for everyone else (and for an
  organisation's or MP's voice), and no public answer carries an account id. The moderators' queue keeps the plain name. The MP's own account cannot switch a profile on (`mp.takes-no-part`).
- Following a member (`follow` kind `member`, key the profile id; `PUT|DELETE /members/{id}/follow`; `member.not-found` for
  anything not public): a line by email when the member publishes an argument or an own-voice comment (bill number, title,
  link, never the text; the designer's proposal), in the follower's rhythm (`MemberNotices`), the switch `members` ("Kai
  sekamas narys paskelbia argumentą ar komentarą"). Exported and deleted with the account; the profile, the text, the
  consent and the reports a person made are in the export.

**MP profiles.** Compiled automatically from Seimas open data for every MP, joined or not. Two statistics:
participation (share of recorded votes in which the MP voted for, against or abstained) and voted with the faction
(only votes where at least two thirds of the faction's voting members chose the same option; free votes are excluded
and their count shown). No expenses, rankings or scorecards. An MP takes over a profile through a link sent only to the
official `@lrs.lt` address from open data; the link is tied to the Seimas person id (details below). Each MP's ballot on a vote is listed
in one place, the vote's page (`/seimas/balsavimai/{id}#ballots`, design 8.17: `VoteBallots`, filtered by `BallotList` in
Lt2.Web.Client): a name search without case or diacritics, a faction dropdown (with "Be frakcijos"), the ballot, 10 rows
then 50 more, its state in the address (`q`, `frakcija`, `balsas`, `rodyti`) with no script; a closed bill's page only
links to it. The history of votes (`/seimas/balsavimai`, design 8.18: `VoteHistoryPage`, its address state in
`VoteList.Seimas` in Lt2.Web.Client, `GET /api/v1/votes` read and counted in the database a part at a time) groups votes by
Vilnius day, 30 then 50 more up to 300, with no participants' numbers; its rows share `VotedItemMain` with the start
page's "Balsuota". Its heading and form scroll away and the days' dates stick at the top (design 8.16.5); an MP's votes
(`MpVotes`) keep their h1 in the sticky `div.page-head#page-head`, the crumbs above it.

**A vote on a group of items (design 7.2; owner 2026-12-01).** The proceedings list it only under the group's discussion
(`kl_gr_id`, no `kl_stad_id`, `nr` the items' agenda numbers); `SeimasParsers.Proceedings` keeps the vote's
`ParsedVoteReference.GroupId` and the group (`ParsedItemGroup`: the normalised numbers, `SeimasParsers.AgendaNumber`, and
the proceedings' items with that `kl_gr_id`), and `ParliamentImporter.ApplyProceedings`/`GroupBillsAsync` writes one
`parliament.vote_bill` row (table `VoteBill`) for each bill: the item's own, then the group's in the
agenda's order; `vote.bill_id` is the first, the vote's main bill. Every reader of a bill's votes joins `vote_bill`:
`BillCatalogue` (active, final votes, rejections, stage results for the follow emails and the closing job),
`ParliamentQueries.BillsAsync`/`BillAsync` (each row's `VoteRef.Bill` the bill asked for), `VoteHistoryAsync` and
`StageResultsOfLastDaysAsync` (a row per vote and bill), `StageResultsOfAsync` (the lists' rows' results, by bill and day); the lists by vote (an MP's, a faction's, the split votes,
`VotesAsync`) carry the main bill, and `VoteLink.OtherBills`/`SplitVoteResponse.OtherBills` (`ParliamentMapping.OtherBills`)
the count of the rest, shown by `VoteRow` and the split votes as "+3 projektai" (`Formats.OtherBills`). `VoteRef.Bills` holds every bill of the vote (main first, then by number); the analytics'
compared bill takes its title from it, and `VoteResponse.Bills` (with readable titles) is the vote page's
`#vote-bills` list under `ParliamentText` `Vote.Bills`, shown when there is more than one. Register lines E14-E16; parser
version 9. Tests: `ParserTests.A_vote_listed_only_under_a_group_*`, `ParserTests.An_agenda_number_matches_*`,
`ImportTests.A_vote_on_a_group_of_items_is_on_every_bill_of_the_group`, integration `GroupVoteTests`.

**Bills considered together (design 7.2, 8.12.1; owner 2026-12-07).** No open-data field marks a package or an
alternative; the agenda numbers a package's bills as sub-items of one item ("1 -  4. 1." …). `TogetherRules.Key` (the
number less its last ". n", after `SeimasParsers.AgendaNumber`) and `TogetherRules.Together` (other bills with the same key
in the same sitting) are pure; `ParliamentQueries.BillAsync` reads the numbered items of the bill's sittings in one query
(`TogetherAsync`) and adds the other bills of its votes (`vote_bill`), so `BillDetail.Together` and
`BillResponse.Together` (with readable titles) list them by number. `BillPage` shows them in "Kelias Seime" after the
committee as `#together` (`Formats.Together`: a closed `<details>` naming how many; a single bill in the line itself). The e-seimas draft
agenda's numbering is not entered (`planned_item` keeps none), so the list fills on the sitting's day. Tests:
`TogetherRulesTests`, integration `TogetherTests`; `BillPageReadTests` counts its one query.

**Proposals to bills (design 7.2, 8.12.1; owner 2026-12-14).** From data.gov.lt dataset 2611 (agents/seimas-data.md):
`bill_proposal` (id = the row's `_id`, or `source_id` when that differs: `ProposalRules.Match` ties a row to a proposal by id, bill and document;
revision, date, e-seimas link, withdrawn, institution unless the Seimas; `gone_at` while unlisted: every read filters it) and
`bill_proposal_author` (position, name as given, MP when matched). `IParliamentQueries.ProposalsAsync` (one command for a
bill with none). On the MP's profile (design 7.3, owner 2026-12-15): `IParliamentQueries.MpProposalsAsync` (one command,
grouped by bill in memory), `GET /api/v1/mps/{slug}/proposals?limit=` (`GetMpProposalsEndpoint`,
`ParliamentReads.MpProposalsAsync`, `MpProposalsResponse`: per bill the latest date, count, withdrawn, joint; total = bills),
`MpProfile` section `#proposals` "Pasiūlymai projektams" after the votes, `?pasiulymai=`; no total of proposals, no
ranking. Integration `MpProposalsTests`. Tests: unit `ProposalRulesTests`, import `ProposalImportTests`, integration
`ProposalsTests`; `BillPageReadTests` counts its queries.

**Supporting proposals (design 8.33; owner 2026-12-22, 2026-12-23).** Parliament owns the proposals and their descriptions
(`proposal_description`, `proposal_attempt`): `IBillProposals` (SharedKernel; `BillProposalReads`, open or decided by
`ProposalRules.IsOpen`; the bill's end by `BillDecision.IsPending`, shared with the closing job, and Appeals' `IHandledRejections`), `IProposalDescriptions` (a moderator's; `ProposalDescriptionWrites`) and `IProposalDescriptionRun`
(what the Seimas decided: the pure `ProposalVoteRules` in `Domain/ProposalVotes.cs`, `ProposalOutcomes`, matched on read in `BillProposalReads.DecisionsAsync`; `Settles` says when it closes; a vote's own proposal: `ProposalVoteRules.VotedOn`, `IBillProposals.OfVoteAsync`, `VoteResponse.Proposal`, `#vote-proposal` on `VotePage`; the main committee's opinion: the pure
`ProposalOpinionRules` in `Domain/ProposalOpinions.cs`, `BillProposalReads.OpinionsAsync`, `#proposal-opinion-{id}`, `#proposal-again-{id}`;
`Import/Proposals/ProposalDescriptionReader`, job `proposal-descriptions`, worker, hourly at :35, 7-22 Vilnius;
`MarkedText` (`Import/BillTexts`) marks struck `[-…-]` and bold `[+…+]` wording; `ProposalDescriptionRules` holds the order (marked bills first, from Appeals' `IBroadInterestMarks`), the
retries and the answer's reading; one proposal is done by `ProposalDescriber`, which takes its place in the day's number first and checks it again before the provider is asked (`Place`, `KeepAsync`), for the run and for
a moderator's "Parengti su DI": `IProposalAiDescriptions`, and `IBillConclusions` (`Application/BillConclusions`) for the bill's conclusions, asked by both buttons with it, both registered by `AddParliamentProposalTexts` in the web host; `IAiAssistant.DescribeProposalAsync`, `Ai/proposal-description.prompt.md`). Appeals owns the
support (`proposal_support`): `IProposalSupports` (`ProposalSupportService`: under the person's lock, the refusals of a side;
`CountsAsync` gives each side's number only from `Proposals:SideMinimum`). The host composes them in `ProposalReads`
(`Services/ProposalServices.cs`, orders in the pure `ProposalOrder`), called by `ProposalEndpoints`, `ServerParliamentApi` and
`ServerProposalsApi`; the client is `IProposalsApi`. `SideProposalRules.Top` picks the line beside a side's number
(`BillProposalsResponse.For`/`Against`). On `BillPage`: `Appeals/BillProposals.razor` (`#proposals`, the disclosure
`#proposals-details.props`, `#proposals-summary`, `#proposals-list`; opened by `?pasiulymai=`, so links are
`BillTextLinks.ToProposals`), its rows `ProposalRows.razor` (`#proposal-{id}`, `#support-{id}`, `#proposal-count-{id}`),
the moderators' `ProposalDescriptionForm.razor` (`#describe-ai-{id}`) and `ProposalAiAll.razor` (`#proposals-ai-all`, `-progress`, `-stop`), and `SideProposalLine.razor` in `BillSides` (`#proposal-for`,
`#proposal-against`) and the summaries. The list is `Components/Appeals/ProposalList.razor` (`/projektai/pasiulymai`, one
`ProposalRows` island a bill, `#proposal-search`, `#proposal-filters`, the caller's own through `MyProposalState`). Summaries: `DigestSource.ProposalsAsync`,
`DigestProposalRules` (at most three, described before preparation; `DigestProposalMinimums` kept on `digest_run` at preparation), `digest_item.proposals`,
`MpMailTemplates.Proposals`, `DigestProposalLines.razor`. Tests: unit `ProposalSupportRulesTests`, `ProposalVoteRulesTests`, `ProposalOpinionRulesTests`, `BillProposalsTests`,
`MpMailTemplateTests`; integration `ProposalSupportTests`, `ProposalDescriptionRunTests`.

**What became of a supported proposal (design 8.33.8; owner 2026-12-27).** The follow kind `ProposalNotices` (Notifications,
`Follows/ProposalNotices.cs`; `bill_event` kind `proposal`, switch `proposals`, `#notice-proposals`); the pure `ProposalNewsRules`:
`Of` (what there is to tell), `Told` (the lines, with what was known before once the bill ended), `IsRecent`, `IsSendable`, and the
event's key: the proposal's id, a letter for what happened and a hash of its content. Supporters come from `IProposalSupporters` (Appeals'
`ProposalSupporters`), read by the follow job alone; `ProposalFacts.WithdrawnAt`, `ProposalDecisionFact.HeldAt` and
`ProposalOpinionFact.KnownAt` say since when. Outbox kind `email.proposal-news` (`ProposalNewsEmail`, `ProposalNewsKinds`,
`FollowTemplates.Proposal` and `ProposalsPart`, order 70); no text of it says that the person supports the proposal. Withdrawing
the positions consent calls `IOutbox.ForgetKindAsync`, which takes unsent emails of one kind out, alone or inside a gathered one, and the phones' waiting notifications that hold it.
Tests: unit `ProposalNewsRulesTests`, `FollowTemplateTests`, `GatheredEmailTests`; import `ProposalImportTests`; integration
`ProposalNewsTests`.

**New proposals and new arguments on followed bills (design 8.33.9, 8.24.2; owner 2026-12-29).** The follow kind `NewProposalNotices`
(`Follows/NewProposalNotices.cs`; `bill_event` kind `proposed`, one a bill a reading of the source; switch `new_proposals`,
`#notice-new-proposals`), over `IBillProposals.ListedSinceAsync` (`bill_proposal.listed_at`); `FollowRules.ProposalIsNews`,
`ProposalsAreSendable`, `MaySendToday` (the one-a-day limit it shares with "planned"). Outbox kind `email.follow-proposals`
(`FollowProposalsEmail`, `FollowTemplates.NewProposals` and `NewProposalsPart`, order 28). Arguments are no kind: `NoticeDelivery.WriteAsync` asks
`Rhythm/ArgumentCounts` for the people who get an email anyway (`IBillNews.ArgumentsAsync`, `follow.arguments_told_at`, the pure
`ArgumentCountRules`) and puts them in `GatheredNoticesEmail.Arguments`; with one notice the gathered email takes that notice's own
subject (`INoticePart.SubjectOf`). So a test that expects an email of one kind for a person on whose bills others wrote arguments
gets a gathered one. Tests: unit `ArgumentCountRulesTests`, `FollowTemplateTests`, `GatheredEmailTests`; import `ProposalImportTests`; integration
`NewProposalNoticeTests`.

**Mentioning proposals in a text (design 8.33.7; owner 2026-12-23).** `reason.proposal_ids` and `comment.proposal_ids` (Appeals,
`uuid[]` with a GIN index; no foreign key, the proposals are Parliament's). `AppealReads.NameableProposalsAsync` checks them where the text is
written or edited, `NamedProposalsAsync` reads the titles and makers for a page of texts (`IBillProposals.TitlesAsync`: listed and described only).
`IProposalMentions` (`ProposalMentionReads`) counts and excerpts the shown texts of each proposal, in one repeatable-read transaction; `ProposalReads` puts them on
`BillProposalResponse.Mentions` (`ProposalLimits.Mentions` each, `AllMentions` for the one asked by `?proposal=`). Interface:
`MentionPick.razor` in the writing and edit boxes (`#reason-mention…`, `#edit-mention-{id}…`, `#comment-mention-{key}…`:
`-open`, `-search`, `-list`, `-option-{id}`, `-chosen`, `-remove-{id}`) with `MentionChoices` (what the words find, MPs and proposals) and
`Lt2.Web.Client/wwwroot/js/lt2-mention.js` ("@": the caret, the list's keys, the title put into the text through an `input` event), `MentionLines.razor` (`#reason-about-{id}`, `#{comment}-about`, the MPs' `…-mps`), `ProposalMentionsList.razor`
(`#proposal-mentions-{id}`; the keys: E2E `ProposalMentionTests`); `BillTextLinks.ToProposal` (`?pasiulymas=`) opens `BillProposals` with `Linked`. The proposals' island
tells the boxes whether to offer it (`MyBillState.OfferProposals`), and they tell it to read again (`TellProposalNamed`).
Summaries: `DigestReason.Proposals`, frozen in the snapshot. Tests: unit `RecordReasonsTests`, `BillProposalsTests`,
`MpMailTemplateTests`; integration `ProposalMentionTests`.

**Mentioning people in a text (design 8.36; owner 2027-01-01).** `reason.mp_ids` and `comment.mp_ids` (Appeals, `bigint[]` of Seimas person
numbers with a GIN index), written and read where `proposal_ids` are (`IMentioningText`): `AppealReads.MentionablePeopleAsync` checks slugs at writing
(sitting MPs, and those the edited text already had), `MentionedAsync` reads all kinds for a page of texts. The list: `GET /bills/{number}/mps`
(`ParliamentReads.BillMpsAsync`, `IBillInitiators` first). `IMpTags` (`MpTagReads`) gives an MP's own feed the shown texts. The same components as for
proposals. The summaries' line of numbers: `DigestService.TextsAsync` (each recipient's own moment), `IMpTags.CountsAsync`, `MpDigestEmail.Texts`, in no stored row. Tests: unit `MentionChoicesTests`, `RecordReasonsTests`; integration `MpMentionTests`, `MpSendingTests.A_summary_tells_an_mp_…`.
Members with a public profile: `profile_ids` (`text[]`, GIN) holds public profile ids, never accounts; `PublicProfileFacts.Mentionable` (`PublicProfileDirectory`: `mentions_off` and a consent since
`PublicProfileConsent.MentionsSince`) decides at every read and write, so nothing is cleaned up when someone leaves. `GET /bills/{number}/people` (`AppealsReads.PeopleAsync`): `IAppealsModule.MentionableWritersAsync`, or
`IPublicProfiles.MentionableByNameAsync` with `PlainLetters.Words`. `MentionPick` asks it again 250 ms after the last letter. News: `IMemberTags` (`MpTagReads`), `NewsKinds.Mentioned`. Tests: `MemberMentionTests`.

**Acts the Seimas adopted (design 7.2, 8.12.1; owner 2026-12-16).** From the Register of Legal Acts through the data
portal (agents/seimas-data.md): `legal_act` (id = TAR's `dokumento_id`, number, kind, title, adopted, published, TAR code,
in force, TAR's note, repealed, e-tar.lt link), tied to no bill. `ParliamentQueries.BillAsync` works out the bill's act
(`ActAsync`: no query for a bill without an adoption-stage result, else two) with the pure `LegalActMatch` (title key, then
the amended act, each unique among the day's acts and bills) and returns it as `BillDetail.Act`, `BillResponse.Act`
(`BillActResponse`). `BillPage` shows it in "Kelias Seime" as a fourth stage card `#stage-in-force` ("Įsigaliojimas", owner 2026-12-16:
kind and number linking to e-tar.lt, "Įsigalioja"/"Įsigaliojo"/"Negalioja nuo" against today in Vilnius, outlined while
ahead) and under the cards `#act` ("Paskelbta TAR", `<details>` "Kitos įsigaliojimo datos", hint and source;
`ParliamentText` `Bill.Act*`, `Bill.InForceStage`). Tests: unit
`LegalActMatchTests` (rule and parser), import `LegalActImportTests`, integration `LegalActsTests`.

**The Seimas import's jobs (design 7.2; owner 2026-11-18).** The scheduled `parliament-import` (`ParliamentImportJob`,
every 15 minutes, imports when `IParliamentImport.DueAsync` says so) is unchanged; when not due it logs "Parliament import
not due (last start …); skipped" and sets the Hangfire job parameter `Skipped`, shown on the job's page of the dashboard.
Four manual jobs, `ParliamentImportPartsJob` (`MembersAsync`, `SittingsAsync`, `VotesAsync`, `EverythingAsync`; ids
`parliament-members`, `parliament-sittings`, `parliament-votes`, `parliament-everything`), are registered with
`Cron.Never()` (listed with "Trigger now", never scheduled) and English `[JobDisplayName]`s, as the dashboard's own text is
English; each calls `RunAsync(ImportParts.…)`, sets the parameter `Outcome`, and fails the job when the run was skipped
(another import holds the lock) or failed. Both kinds refresh the bills' search copy (`IBillCards.RefreshAsync`, design 8.12.5)
only after a run with `Changes > 0` (`BillCardRefresh.AfterImportAsync`; a failed refresh is logged, never fails the run);
`BillCardsJob` (`bill-cards`, `Cron.Never()`) refreshes it once when the worker starts (`RecurringJobs` triggers it) and by
"Trigger now". The search itself never writes: whatever else adds bills (the integration tests' `ParliamentSeed` and SQL
inserts) calls `RefreshBillCardsAsync`. The jobs' triggers are audited as `jobs.dashboard-action` like any other. Tests:
`ImportTests.Forcing_*`, `Only_one_import_runs_at_a_time_a_forced_one_included`, `ImportScheduleTests`,
`ParliamentImportJobTests`, `JobsDashboardTests.The_imports_manual_jobs_are_listed_never_scheduled_and_an_administrator_triggers_one_audited`.

**What each run brought (design 7.2, owner 2026-12-03).** `ParliamentImporter.ApplyStoredAsync` notes, before it saves,
what the change tracker holds (`Import/ImportChangeNotes.cs`, kinds `ImportChangeKinds` in `Lt2.Vocabulary/ImportCodes.cs`)
as `parliament.import_change` rows in the same transaction; `ApplyApprovedAgendasAsync` notes a changed approved day;
`ImportAsync` counts `import_run.changed_answers`. Read: `IParliamentQueries.ImportLogAsync`
(a Vilnius day's runs, the first `ImportLog.ItemsShown` (10) things of each kind looked up) → `ParliamentReads.ImportLogAsync`
(readable titles) → `GET /api/v1/meta/imports/log?day=` (`GetImportLogEndpoint`, `IMetaApi.GetImportLogAsync`). Page:
`Components/Parliament/ImportLogPage.razor` at `/seimo-duomenys` (`VisitorCache.Pages`), folding what says the same into one line by the pure `Lt2.Web.Client/Parliament/ImportLogRules.cs` (`ImportLogLineKind`); `SourceLine` and the methodology link to it. Why a run failed: pure
`Domain/ImportRunProblems.Of(status, error)` (`ImportProblems`; the importer writes errors in its forms:
`UnavailablePrefix`, `UnreadablePrefix`, `SomeUnreadableError`, `Abandoned`; anything else is `internal`, no text) →
`ImportLogRun.Problem/ProblemDetail`, shown as "Kodėl: …" (`ImportLog.Problem.*`). The day's `reading_problem` rows →
`ImportLog.Problems` → the "Ko nepavyko perskaityti iš e-seimo" list (`ImportLog.Reading.*`, `ImportLog.ReadingDetail.*`,
`ImportLog.Cause.*`). Tests: `ImportLogTests`
(import), `ImportLogRulesTests`, `ImportRunProblemsTests`, `ParliamentApiTests.The_import_log_lists_*`, `ParliamentPageTests.The_import_log_*`.

**A moderator corrects a vote's classification (design 7.2, owner 2026-11-20).** Storage: `parliament.vote` keeps the
correction apart from the rules' result (`kind_override`, `stage_override`, `overridden_at`, `overridden_by`,
`override_statement`), and `kind`/`stage` hold the classification in force,
written only through the pure `VoteClassification.Effective` (Parliament `Domain/VoteClassification.cs`, with
`Corrected`, `CheckCorrection`, `CheckReturn` and the codes) by `ParliamentImporter.ApplyProceedings` on every parse and by
the moderator's action, so every reader (the queries, `BillCatalogue`, the closing job, analytics) needs nothing of its
own. The action: `IVoteClassifications` (`VoteClassifications.cs`), `Application/VoteCorrections` (`StateAsync`,
`CorrectAsync`, `ResetAsync`: `StaffStatements`, the codes by `Codes.VoteKindOf`/`StageOf`, the vote's row locked `FOR
UPDATE`, the rules recomputed from the stored wording and the agenda item's stage, audited `vote.reclassified` /
`vote.classification-reset` with before, after and the statement in the same transaction); whether the vote closed a
record is Appeals' `ClosingVotes` (`IClosingVotes` in SharedKernel: any record whose `closing_vote_id` it is). Routes
`ParliamentRoutes.VoteClassification` (`GET`/`PUT`/`DELETE /api/v1/moderation/votes/{id}/classification`,
`Endpoints/Parliament/VoteClassificationEndpoints`, policy `Moderator`, `ModeratorEndpoint.ActAsync`), contracts
`VoteClassificationRequest`/`VoteClassificationResetRequest` with their validators and `VoteClassificationResponse`
(`Lt2.Api.Contracts/Parliament/VoteModerationDtos.cs`), `IVoteModerationApi` (`ServerVoteModerationApi` in
`ParliamentServices.cs`, `HttpVoteModerationApi`). The page: `VotePage` asks whether the caller is a moderator and renders
`Lt2.Web.Client/Parliament/VoteModeration` in `.share-line` before `ShareButton` (`#moderate-vote`, `ModerationMenu` `#vote-mod-more`, a
shield, with `reclassify`/`reset` and, where the debate stands, `summaries`/`remove-summaries`; the note
`#vote-classification-closing` in the menu in place of the first two on a record's closing vote), which opens
`VoteClassificationDialog` (`#vote-action-dialog`, the form `#vote-action-form`, radios `#vote-kind-{code}`/`#vote-stage-{code}`,
`#vote-statement`; `AppealUi` `VoteMod.*`) or `DebateDialog`; both are a `VoteDialogBase<TDraft>`, which keeps typed text in
`ModerationDrafts` (lines `#draft-{action}-vote`); everyone sees
the hint `#classification-corrected` ("Klasifikaciją pataisė moderatoriai", `VoteResponse.ClassificationCorrected`,
`ParliamentText` `Vote.Corrected*`) beside the stage, and `/metodika#stages` says so (`Method.Classification.2`). Tests:
unit `VoteClassificationTests`, `VoteModerationTests`; integration `VoteClassificationTests`; import
`ImportTests.A_moderators_correction_of_a_votes_classification_survives_a_re_parse_and_a_full_re_import`.

**What was said in the sitting (design 8.29, owner 2026-12-01).** The import keeps each speech of a discussion whose item
has a vote (`SeimasParsers.Proceedings(...).Speeches`, register E17-E25; `parliament.speech`, replaced per item on a
re-parse; `ParserVersion` 11). The rules are pure, `DebateRules` (Parliament `Domain/DebateRules.cs`): `SpeakerKey`
(`mp:{asm_id}` or `name:{name}`), `Speakers` (one per person, in the order of the first speech), `Place` (the motive
recorded from the stenogram, then an MP's ballot; a presenter, one without an `asm_id`, stands in "Pristatė", any other in "Kiti kalbėtojai"), `Post` (a presenter's post; an MP listed without an `asm_id` is found by name when the debate is read, `ParliamentQueries.NamedMpsAsync`, and keeps the `name:` key), `SourceAfterSave` (as descriptions:
`ai`, `ai-draft`, `moderator`), `IsStenogramUrl` (the rule of `OfficialTextAddress`). Reads: `ParliamentQueries.DebateAsync`
into `VoteDetail.Debate` / `VoteResponse.Debate` (skipped when the item has no speech), on one of the item's votes only
(`DebateRules.VoteOf`: the stage result, else the latest); the others have it as `DebateVote` and a link (`#debate-elsewhere`). Writes: `IDebateSummaries`
(`Application/DebateWrites`; `parliament.debate` and `debate_speaker`, saved all at once under the item's row lock,
audited `debate.summary.written`/`removed` with the vote and the source, never a text), `ParliamentRoutes.VoteDebate`
(`GET`/`PUT`/`DELETE /api/v1/moderation/votes/{id}/debate`) and `Debates` (the queue, last 30 days; counted as
`ModerationCountsResponse.Debates`). Page: `Components/Parliament/VoteDebate` (`#debate`, with summaries in `#debate-details`, closed on a narrow screen, `.debate-fold`, `#debate-presenter`, columns `#debate-for`,
`#debate-against`, whose headings are only read out, `#debate-other`) with the client's `DebateSpeakers`, `DebateSource` and `DebateCard` (an answer, `.debate__reply`, stands under its question in the
asker's card: `debate_speaker.reply` and `replied_by`, `DebateRules.IsReply`, `DebateReplyResponse`); moderators:
`Lt2.Web.Client/Parliament/DebateDialog` (from `VoteModeration`'s menu, `#debate-edit`; `#debate-dialog`, form `#debate-form`, hidden `#debate-by-ai`; who
answered goes between its text and the speaker's key through `DebateSpeakerNames`, which tells namesakes apart; a kept draft holds that key, and
text about a speaker no longer listed waits in `#debate-unlisted`) and `DebateQueueList` (tab `kalbos`). The skill
`.claude/skills/seimas-debate-summaries` fills the form from the stenogram (the fallback). The server writes them
(design 8.29.4, "Summaries from the stenogram"): `Import/Debates/DebateSummaryReader` (`IDebateSummaryRun`, run by
`DebateSummaryJob` `debate-summaries`, hourly at :50, 10–22 Vilnius) reads `sitting.stenogram_url` (parsed from
`Stenograma/@stenogramos_nuoroda`, register P9–P10), splits the text with `StenogramParts` (by "HH.MM val." headings,
finds the item by `BillNumbers.All` and `StagesOf`; one its own sitting's stenogram does not hold is looked for in the day's
others, since an item moved to another sitting stays listed under its own: vote -61450; an item without a bill number by its first
speech's time, `StenogramParts.RunningAt` (none when two parts of that minute fit): votes -61189, -61449, -61458; `StenogramParts.Read` gives null for a document that is not a whole
stenogram, noted `fetch-failed` "incomplete"), asks `IAiAssistant.SummariseDebateAsync` (a default method answering
"not configured"; `ClaudeDebateMapping` with the public prompt `Lt2.Appeals/Ai/debate-summary.prompt.md`, model
`Ai:DraftModel`), reads the answer with `DebateAnswers` and saves with `IDebateSummaries.SaveAsync(..., moderator: null)`
(the system: refused with `debate.exists` over saved summaries). After the queue it rewrites older AI summaries that hold
questions without answers: `DebateRules.IsRewritten`, `IDebateSummaries.RewritesAsync` and `RewriteAsync`,
`DebateSummaryRules.MayRewrite` (two tries at most); then the debates older than the queue without summaries, on bills not finished
(`IDebateSummaries.OlderAsync`, two tries, none of it noted). `parliament.debate_attempt` holds each item's last try
(`DebateAttemptOutcomes`, `DebateSummaryRules.NextAt`; `nobody-spoke`, from `StenogramParts.AnyoneSpoke`, takes the debate off
the votes' pages and the queue: vote -61461); `DebateWrites.RemoveAsync` marks it `removed`, and it and the reader's
`AttemptAsync` take the agenda item's row lock (`DebateWrites.LockAsync`), so a try under way never reopens the item. Tests: unit `DebateRulesTests`, `DebateAnswersTests`,
`ClaudeDraftMappingTests`; import
`ParserTests.Proceedings_keep_each_speech_under_its_agenda_item_with_the_mp_or_the_post_and_vilnius_times`,
`ESeimas/RecordedStenogramTests` (the real stenogram of 2026-12-17's evening sitting); integration `DebateTests`,
`DebateSummaryReadingTests`. On the bill's page (design 8.29.5): `BillResponse.Debates` has the counts, `ParliamentRoutes.BillDebates`
(`IParliamentQueries.BillDebatesAsync`, the host's `ParliamentReads.BillDebatesAsync`) the debates; the island
`Lt2.Web.Client/Parliament/BillDebates` (`#debates`, closed `#debates-closed` with `#debates-show`, read `#debates-details`,
`#debates-list`, each `#debate-{vote id}`) is opened by `?kalbos=visos` (`BillTextLinks.DebatesParameter`), which it puts in the
address with `PageAddress.PutAsync` (`Components/PageAddress`: changes one parameter and keeps the others, read from the bar
itself, and only while the bar is still on the page it was asked for, so a late answer never writes on another page; the proposals' "Rodyti daugiau" uses it too). Tests: unit `BillDebatesTests`, `PageAddressTests`.

**Staff enter the agenda a day at a time (design 8.3, 8.4 "Entering a day's agenda", owner 2026-11-25).** The rules are
pure, `AgendaEntryRules` (Parliament `Domain/AgendaEntryRules.cs`): `Parse` (`number | stage | title`, exactly three
fields, blank lines ignored; `BillNumbers` for the number; the stage by `AgendaParser.StageOf`; title non-empty, at most 2 000; a number's first line kept; refusals with their 1-based line and a code of
`AgendaEntryRefusals`), `DayAccepted` (today to today+31, Vilnius), `Source` (https on `e-seimas.lrs.lt` or `www.lrs.lt`)
and `Diff` (each line `AgendaEntryChanges` added / stage-changed / unchanged, the numbers taken off). The service
`IAgendaEntries` (`AgendaEntries.cs`, `Application/AgendaEntries`): `DaysAsync`, `PreviewAsync` (no writes; refused lines in
the outcome) and `SaveAsync` (one transaction under the day's advisory lock `lt2.agenda-entry:{day}`; only
`planned_item` rows with source `entry` of that day: seen again, replaced on a changed stage, `gone_at` when missing; unknown
bills inserted `ON CONFLICT DO NOTHING` with the line's title and no e-seimas link; `parliament.agenda_entry` keeps the text
as sent and the counts; audit `agenda.entered`, target `agenda:{day}`, the address and counts). Refusals
`AgendaEntryProblems` (`agenda-entry.day`, `.source`, `.lines`, `.empty`, `.too-long`, each on its field; `.approved` on
`day` when the day has `approved` rows). The source values
of `planned_item` are `PlannedSources` (`Domain/AgendaEntry.cs`; module-internal);
`PlannedAgenda.Current` keeps the moderator's row first, then an `approved` row, then the row seen last, and
`PlannedDate.Approved` (and `PlannedDateResponse.Approved`) says one from the
approved agenda. Reads: `AgendaReadAsync` is the later of the last good read of a document and the last save, and
`ParliamentReads.BillAsync` links an entered date's own document as `PlannedAgendaUrl`.
Routes `ParliamentRoutes.AgendaEntries`, `AgendaEntryPreview`, `AgendaEntryDay` (`Endpoints/Parliament/AgendaEntryEndpoints`,
policy `Moderator`), contracts and validators in `Lt2.Api.Contracts/Parliament/AgendaEntryDtos.cs`, `IAgendaEntryApi`
(`ServerAgendaEntryApi` and `AgendaEntryWrites` in `Services/AgendaEntryServices.cs`, which refreshes `IBillCards` after a save
that created bills; `HttpAgendaEntryApi`). The page `/moderavimas/darbotvarke` (`Pages/AgendaEntryStaff.razor`, `AppealUi`
`AgendaEntry.*`, linked `#agenda-entry-link` above the queue's tabs), ids a browser agent drives: `#agenda-day` (text +
`DatePick`), `#agenda-source`, `#agenda-lines`, `#agenda-preview`, `#agenda-save` (only for a preview without refused lines of
exactly the form's day, address and text), `#agenda-result` (`data-saved`, `#agenda-counts`, `#agenda-bills` with
`data-change`/`data-created`, `#agenda-removed`), `#agenda-errors` (`data-line`, `data-reason`), `#agenda-days` (each day's
last save's changes, `EnteredDay.LastChanges` / `AgendaEntryDayResponse.LastChanges`, from the pure `AgendaEntryRules.SaveDiff` of
that save's text against the day's save before it; `#agenda-days-{day}-changes` with `data-changed`, and `-added`,
`-stage-changed`, `-removed` inside its `<details>`). Tests: unit
`AgendaEntryRulesTests`; integration `AgendaEntryTests`.

**The server reads the draft agenda documents (design 8.4 "Reading the draft agenda", owner 2026-12-21).**
`Import/Agenda/AgendaDocumentReader` (`IAgendaDocuments`, run by `AgendaDocumentsJob` `agenda-documents`, hourly at :25,
07–22 Vilnius) first runs the e-seimas document search (`DocumentSearch`, `AgendaSearch`: GET `portal/documentSearch/lt`, the form read as a
browser leaves it, kind `clsDHSSort.181` and title words filled by the end of the field name, PrimeFaces partial POST with
the GET's cookies, sent by hand since the `e-seimas` client has `UseCookies` off; hits = TAK rows whose title is a sitting
day's agenda, a day once), then reads each upcoming day's newest found document, and the TAK document of each day's last
`agenda_entry` from today that the search did not list (`Documents`; `DocumentId` accepts only an
https `e-seimas.lrs.lt` portal or `rs/legalact` TAK address). It fetches `rs/legalact/TAK/{id}/` with the `e-seimas` client
(`ESeimas:BaseAddress`, `LT2_ESEIMAS_BASE_ADDRESS`; empty: off; its host joins the allowlist), keeps the text
in `agenda_snapshot`, parses it (`AgendaDocumentParser`, the skill's
script in C#), previews it through `IAgendaEntries` (`unchanged` only when the snapshot is the same, the day's last entry names this
document and the preview changes nothing; otherwise a failed, held or out-of-range day is tried again), applies the pure `AgendaDocumentRules.Hold` (codes
`AgendaDocumentHolds`) and calls `SaveAsync(…, staff: null)`: `agenda_entry.entered_by` and `planned_item.confirmed_by` null,
audit `agenda.entered` with no actor. Outcomes `AgendaDocumentOutcome`, statuses `AgendaDocumentStatuses`
(`Lt2.Vocabulary/ImportCodes.cs`); a failed search is one `failed` outcome with the search address. Each failed or held
outcome carries a `ReadingProblems` code and a server-made detail (`Reason`: `HTTP n`, `timeout`, `no-connection`,
`paused`, `host-not-allowed`, `no-form`, `no-results`; counts "a/b"; the day named) and is noted in
`parliament.reading_problem` (`NoteAsync`, one row per problem, document and Vilnius day, `times` counted; 90 days). Tests: unit
`AgendaDocumentRulesTests`; import `AgendaDocumentParserTests`, and against the recorded exchange in `ESeimas/Recorded`
`RecordedAgendaTests`, `RecordedSearchTests`; integration `AgendaDocumentTests`.

**The approved agenda replaces the day's draft (design 8.4 "The approved agenda", owner 2026-11-29; sittings dated from
the agenda feed, owner 2026-12-01).** `ParliamentImporter.ApplyAgenda` stores the items, marks `AgendaItem.Listed` (the
sitting's latest agenda lists it; an answer with no item changes none) and the sitting's `PlannedStartsAt`/`PlannedEndsAt`
(`SeimasParsers.AgendaTimes`). After the agendas, every run calls `ApplyApprovedAgendasAsync`: for each day from today on
(a sitting's day is `ImportSchedule.SittingDay`, `StartsAt ?? PlannedStartsAt`) with a started sitting and a bill (pure
`ApprovedAgendaRules.Bills`, `.Decides(day, today, started, bills)` in `Domain/ApprovedAgendaRules.cs`; the listed items of
all the day's sittings, an unstarted but dated evening included, each bill at its furthest stage), in its own
transaction, the day's `PlannedSources.Approved` rows follow `AgendaEntryRules.Diff`, its `entry` and `agenda` rows get
`gone_at`; moderator rows untouched; added and taken-off rows count as the run's changes. `source_url` is null,
so `ParliamentReads.BillAsync` links no agenda page and the bill page's hint answers `Planned.Answer.approved`.
`FollowRules.PlannedIsSendable` sends no date first seen on its own sitting day. Tests: unit `ApprovedAgendaRulesTests`,
`FollowRuleTests`; import `ApprovedAgendaTests` (the 2026-12-01 cases: morning started and evening dated, before the start,
the evening changed, the request bound), `ImportScheduleTests` (`UpcomingSittings`, `SittingDay`); integration `AgendaEntryTests` (the refusal), `PlannedDateTests`.
The line of what the approval changed, on the agenda page and the front page (design 8.11.1): `ApprovedAgendaRules.Changes`,
`IPlannedAgenda.ApprovedChangesAsync` (the draft: the day's `entry`/`agenda` rows in force when the first `approved` row came),
`AgendaDayResponse.Approved` (`AgendaDayChangesResponse`, `AgendaBillResponse`), component `Agenda/DayChanges.razor` in
`PlannedDay` (both pages), ids `#day-{date}-changes` (front page `#home-day-{date}-changes`), `-added`, `-dropped`, keys
`Agenda.Changes*`. Integration `AgendaTests.An_approved_day_lists_what_the_approval_added_and_left_out_…` (both pages).

**MPs on the platform (design 8.5, built 2026-11-15: the link 8.5.1–8.5.4, then the response 8.5.5–8.5.7).**
- The official address: an "El. p." contact of open data on `lrs.lt` (not a sub-domain), compared ignoring case, of an MP
  whose mandate has not ended; listed for two or more such MPs, it belongs to nobody (`OfficialAddresses` in Parliament,
  also used for the summaries' recipients). An account whose own address is one gets the offer in its own `GET /me`
  (`mpOffer`), shown on "Profilis" by `MyMp` and (owner, 2026-11-17) as the
  notice `#mp-offer-notice` under the header of every page but the take-over page (`MainLayout`, hidden markup
  the same for every member, shown by `js/lt2-account.js` from one `GET /me` per page load), in the browser only; the page the
  server renders holds nothing of it (`ServerMeApi` leaves `mpOffer` and `mp` out). Nothing is linked or public before the take-over.
- `Registration:OfficialAddressesWithoutInvitation` (off by default; on for the local stack and the trial site, owner
  2026-11-19): both invitation gates ask `OfficialAddressGate`. The local `.env` and the trial's deploy switch it on
  through the migrator (`--official-addresses-without-invitation`).
- Owner, 2026-11-27: registering with the official address is the take-over. `RequestCodeHandler` asks
  `RegistrationTakeoverLinks` (Identity, `Politicians/`) before sending a code to a pending account that may register: when the address is the
  official address of an MP nobody has taken over, it stores a `PoliticianTokenKinds.Registration` token (the sign-in codes'
  two limits counted over these tokens of the account; a new one replaces only the account's own earlier one) and sends
  `MpTakeoverLinkEmail` with `AtRegistration` (`MpTemplates`, keys `Mp.Registration.*`) in place of the code. `POST
  /mps/registration-sign-in` (`RegistrationSignInEndpoint`, `MpRegistrationSignInRequest`, `IPoliticians.SignInWithRegistrationLinkAsync`)
  signs the pending account in with it and proves the address; refused once the account is completed. `MpTakeover.razor`
  signs a visitor in with the link (or the code typed), completes the registration through `<SignInFlow ReturnTo=…>` and
  then takes over with the same token (`PoliticianRules.Check` lets a `register` token take over). Claim tokens are not
  counted with them nor replaced by them. On a trial without email an official address is never signed in at registration.
  Tests: `MpLinkTests` (`Registering_an_official_address_…`, `Registering_again_…`), `RegistrationWithoutEmailTests`,
  `MpLinkRuleTests`.
- "Perimti profilį" (`POST /mps/{slug}/claim`) sends a 24-hour one-time link (its secret a typeable one-time code, hashed, a
  new one replaces the old, three a day per MP) to the account's own address; the email also gives `/seimo-narys/perimti` and
  the code to type there. `POST /me/mp/takeover` (token and passkey) does everything in one
  transaction: token and address checked, the passkey stored and the others removed with their sessions, the link made,
  the account's sides on records not closed withdrawn (`IPositionErasure.WithdrawOpenSidesAsync`; the front page's copy
  marked stale), its representative roles ended with its unused links (`IOrganisationRoles.EndAllAsync`, Appeals; refused
  with `mp.only-representative` while it is the only representative of an organisation not closed, asked first through
  `IsOnlyRepresentativeAsync` before the passkey is stored; owner, 2026-12-14), audited, the official address told; the session becomes a passkey session under a new key
  (`SessionSignIn`). A lost passkey: the same again; the link stays.
- One account per MP and one MP per account; an office member of at most one MP, five per MP, by a seven-day one-time
  link accepted in a passkey session. The MP's account may have the site email it (`MyMp`: an address typed, used only for the
  outbox row; `POST /me/mp/office/invitations` with `email`, `MpOfficeInvitationEmail`), or take the link and code; at most ten
  invitations a day per MP (`mp.office-invitation-limit`). The invitation counts as the closed trial's invitation
  (`OfficeInvitationGate`, Identity, in both registration gates; `RequestCodeRequest`/`CompleteRegistrationRequest.OfficeInvitation`;
  the account keeps only a level, one below the MP's account). Owner, 2026-11-17: the link's page `/seimo-narys/biuras#…` (`MpOfficeInvitation`) does
  everything: `<SignInFlow ReturnTo=… OfficeInvitation=…>` asks only for the address, with the office title and "Atsiųsti kodą" (a new address registers; one with an account gets a sign-in code), signs in or registers there and reloads the page with its `#` intact; a code session
  sends `NewPasskey` (made now) or `Passkey` (an assertion) with the token in `POST /me/mp/office/acceptance`, checked before
  anything is stored, and the session becomes a passkey session under a new key (`SessionRotation`); `GET /me` says
  `passkeySession`. Giving the profile up (`DELETE /me/mp`), an administrator's end
  (`POST /admin/mps/{slug}/link/end`, statement, fresh confirmation; the screen is the first section of `AccountsAdmin`, below) and deleting the account end the
  link and the office with it; deleting a linked account needs a passkey session too (`PoliticianRules.MayDeleteAccount`,
  `mp.passkey-required`; the account page's confirmation shows `PasskeyStep` in its place). An office member gets copies of the MP's summaries by their own choice (owner, 2026-11-17; see
  "Copies for the MP's office" under Summaries to MPs); any end of the office link ends them. Every change is audited and told to the MP's account's own address (`AccountNotices.Mp*`),
  never naming an office member.
- The MP's own account takes no part (decided by the owner, 2026-11-17): no side, argument, "Man svarbu", party
  support or organisation (`mp.takes-no-part`, `MpAccounts` in SharedKernel: also in `OrganisationsService.ActingAsync` for
  every representative's action but leaving and closing, in `CodeAccessAsync`, and in `CommentRules.Voice` before an
  organisation's voice); it follows like anyone; office members are not
  restricted. Its forms are not shown to it (design 8.5.4): the islands ask `MyAccountState.IsMpAccountAsync` (the browser's
  `GET /me`, `mp.part` = `mp`, never while prerendering, so the served HTML is the same for every member) and the front
  page's rows `GET /me/bills`'s `mpAccount`; `SidePicker` shows one line to the responses instead, `RecordReasons` the
  number without "Man svarbu" and no "Rašyti argumentą", `MyAgendaSide` the numbers only; `MyProfile`'s party part (unless a party
  is still set) and its public profile part, `MyOrganisations`'s "Registruoti" and `/organizacijos/nauja`'s form go; `CommentThread` already
  hides by `MyComments.MpAccount`. The server's refusal stays the safety net.
- The only public trace: "Profilį tvarko Seimo narys arba jo biuras" with the date on the profile (`managedSince` of
  `GET /mps/{slug}`). A profile nobody took over says nothing about joining. Who is linked and who the office members are
  is in no public answer, page or log.
- Texts carrying an MP's name put it in the nominative after a colon ("Tvarkote Seimo nario profilį: {0}.", "Seimo narys:
  {0}."): names are not declined by the software.
- **The response** (8.5.5): one per MP per bill (`appeals.mp_response`, keyed by the Seimas person number and the bill's
  number, withheld from `lt2_readonly`; `written_by_user_id` is never public and is emptied with the account, which also
  exports the responses it wrote). The host composes it (`Lt2.Web/Services/MpResponseServices.cs`): `IPoliticians.SpeakerAsync`
  says whom the account speaks for and whether the session may write (read from the database per request), Parliament gives
  names, factions and whether the mandate has ended, Appeals (`MpResponsesService`) stores it. Writing needs the MP's account
  or an office member in a passkey session, an MP whose mandate has not ended, an open bill (until the adoption vote, as a
  side) and no writing restriction; a response a moderator hid is the moderators' to restore (`response.hidden`). Public at
  once; every change keeps the replaced text as a public version (`revision`, kind `response`, without a person), shown
  with what it changed (`TextChanges`, design 8.16.2, as are the description's, the statements' and the letter's); a withdrawn
  one stays as "Atsakymas atsiimtas" with its versions; written again it is the same row. After the adoption vote the MP's
  ballot at it is given beside it ("Atsakė: … Balsavo: …", `nebalsavo`, consensus said so); nothing adds answers and ballots
  up anywhere. Never counted: no count, threshold, list, statistic or summary changes (`MpResponseTests`).
- Moderation as for statements: flagged by pre-screening and not yet seen, or reported, it is in the queue
  (`GET /moderation/responses`, `ResponseModerationView` in the moderators' tabs `atsakymai` and `paslepti`); "Palikti" (`keep`),
  hide with a statement shown in its place and emailed to the MP's account's own address (`MpResponseNoticeEmail`, through
  `IMpLinks`), restore while the bill is open. Report target `response`.
- Where it shows (8.5.6): the bill's page part `BillResponses` (its own sheet, the first of the texts at the page's full width
  before the organisations and the arguments, and only when an MP answered (owner, 2026-11-17); server-rendered and the
  same for everyone; the counts line; "už", "prieš", "neapsisprendė", by last name, then withdrawn and hidden ones) and the
  profile's `MpAnswers` (newest first; no part without responses); both show 10 and "Rodyti daugiau atsakymų" (`<ShowMore>`, +20, `MpResponseLimits.Step`) by `?atsakymai=` landing
  on `#response-{n}` (`ResponsePaging`). Each item is `MpResponseItem` with the one mark "Seimo narys arba jo biuras". The
  linked account's form is the island `MyMpResponse`, filled in the browser only (on an open bill nobody answered yet it
  stands alone with `Section`, bringing the part's sheet and heading for a linked account); reports are `ReportResponse` islands.
- `/seimo-narys/projektai` (8.5.7, `MpBills`, linked from the header and `MyMp`; `GET /me/mp/bills`): the bills in summaries now in the
  summaries' order (`Lt2.Notifications.DigestLists.InSummariesNow`), each named by its readable title with the official one small under it (`MpBillResponse.PlainTitle`
  through `IReadableTitles`, `#mp-bill-official-{number}`; owner, 2026-12-31), with both sides' numbers, one each
  (`#mp-bill-counts-{number}`; no count for accounts older than 30 days and no `#not-a-poll`, owner 2026-11-21; the API
  still returns them), those waiting for an answer first (`MpBillResponse.Waiting`:
  none, or withdrawn; `#mp-bills-list`, a filled "Atsakyti"), the answered after them (`#mp-bills-answered`, the tag "Atsakyta: …", a
  compact "Keisti"; owner, 2026-12-31); then in the same part (owner, 2026-11-17) every other bill the MP answered, any state, newest first, without the counts ("Dabar suvestinėje nėra",
  a button only while open); a code session may read it; nothing about other MPs. The sheet's `h2#h-mp-bills` stays
  visually hidden; the page's h1 is its sticky `div.page-head#page-head` (design 8.16.5). A first response follows the bill for
  the account that wrote it (`MpResponseReads.SaveAsync`, as `TakingSides` for a first side; never refused or undone by the
  follow; editing or withdrawing adds nothing).

**Appeals (design 8.12, decided by the owner on 2026-11-14; replaces proposals, requests and initiators).**
- The bill and the appeal are one object: the bill's page `/seimas/{number}`. Every active bill (in the catalogue, no
  final vote) is open at once: anyone signed in takes a side, writes and marks arguments, follows, shares, reports.
  Nobody proposes, opens, asks for or approves an appeal. The old `/seimas/{n}/kreipimasis` addresses redirect.
- The Appeals module keeps one record per bill (`appeals.bill_record`: open, closed or hidden), created when first needed (the
  first side, argument or description, or a moderator's action) under the bill's lock and a unique index. It has no
  initiator, and nothing public says who took part first. Answers for an active bill without a record are the empty open
  state, not "not found".
- The code calls that row the bill's record (design 8.12, owner 2026-11-15): the entity `BillRecord`, columns `record_id`,
  error codes `record.*`, the stored kind `record`. "Appeal" in the singular names no object in the code; the module,
  its schema `appeals`, the `Appeals:` settings and the word *kreipimasis* stay.
- One position per person per bill, private, changeable until the record closes (the final Seimas vote, or a
  moderator's close of a rejected or withdrawn bill, below).
- Reasons: plain text, public with the author's display name, for either side, whatever the
  author's own (no side needed; the writing box preselects the author's side if any). Nothing public may tell whether
  a reason is on its author's side. The author can withdraw their own reason while the bill is open. Writing a reason
  needs no positions consent: it is the author's own deliberate publication, public with name and chosen side.
- **Too short arguments (owner, 2026-11-17; design 8.3).** Fewer words than `Appeals:MinReasonWords` (3; 0 = off; `ReasonWords`
  in Lt2.Vocabulary): `RecordReasons` asks in place before publishing ("Papildyti", "Vis tiek
  skelbti"); the server adds the flag `too-short` (`AppealsService.ReasonFlagsAsync`, writing and editing) and the argument
  waits for a moderator ("Per trumpas"). Arguments only.
- **Editing until someone reacts (owner, 2026-11-17; design 8.2, 8.23.3).** The author edits a reason's text and side
  (`PUT /reasons/{id}`, `AppealsService.EditReasonAsync`) or a comment's text (`PUT /comments/{id}`, `CommentsService.EditAsync`,
  in the voice it was written in) while the bill is open and nobody reacted: `AppealRules.CheckEdit` (no "Man svarbu", no
  comment under it, hidden ones included; `reason.reacted`), `CommentRules.CheckEdit` (no "Sutinku"; `comment.reacted`).
  Checked under `AdvisoryLocks.ReasonAsync` (taken by "Man svarbu", a comment under the reason (which reads its target after
  the lock), the withdrawal and `ModerationService.OnReasonAsync` too; a merge takes both reasons' locks in id order;
  `ReasonLockTests`) or the comment's lock.
  The rules of writing hold (length, pre-screening: a flagged reason waits again, `AppealRules.StatusAfterEdit`; a writing
  restriction); every edit clears the reason's `seen_at`; `edited_at` makes it new again (8.11.8) and moves the last
  activity; no earlier text kept; audited `reason.edited` / `comment.edited` without text. "Redaguoti" in "⋯" only for ids in
  the caller's never-cached `MyBillRecordResponse.Editable` / `MyCommentsResponse.Editable`, never shown disabled.
- **One length for members' texts (owner, 2026-11-16):** `Texts:MaxLength` (characters, 2 000; 0 = no limit) for
  arguments, organisations' statements and MPs' responses (and comments and "Apie mane"), checked where each
  is written (`AppealRules.CheckReasonText`, `OrganisationRules.CheckStatement`, `ResponseRules.CheckResponse`, all through
  `AppealRules.TooLong`; the refusal names the number); the one technical ceiling, 20 000 (`MemberTextLength.Ceiling` =
  `SettingKeys.MemberTextCeiling` = `MemberTextLimits.Ceiling` in the contracts), holds whatever the setting says and is all
  the shared validators check. The columns are `text`. A lower number later shortens nothing. The forms read the number
  from `AppealRulesResponse.TextMaxLength`. A bill's description, moderators' statements, reports, feedback, names and
  links keep their own limits. A long text shows its beginning and "Rodyti daugiau", opened "Rodyti mažiau" under the
  rest (`TextExcerpt`, one file in Lt2.Vocabulary; `Components/LongText`): an argument
  about 300 characters, a statement or a response about 1 500; the moderators' queue keeps texts whole.
- "Man svarbu" endorses a reason of either side, with or without a side of one's own, never one you wrote, and needs the
  positions consent, whose text (version 2026-12-28) names the marks, the supported proposals and the emails about them (`PositionConsent.TextVersion`, `Consent.*` in
  `AppealUi`, `PositionConsent.*` in `UiText`; a consent to an older text counts as none: `CurrentPositionConsent.Of`;
  the account page shows any not withdrawn, `CurrentPositionConsent.Live`, with its withdrawal, and for an older text
  (`MeResponse.PositionConsentOutdated`, owner 2026-11-19) the line `#consent-outdated` and the text in force in place,
  `PositionConsentDialog ForAccount`, accepted through `PUT /me/consents/positions`; the public-profile consent is asked the same way,
  below)
  (owner, 2026-11-18; 2026-11-17 for one's own: `AppealRules.CheckEndorsement`, `endorsement.own-reason`,
  `consent.required`; the island disables it on one's own argument from the never-cached answer and asks for the consent in
  a dialog, `PositionConsentDialog ForMark`, before a first mark; a merge drops a mark that would land on its giver's own
  argument). **A mark counts only while its giver's current side is the argument's side** (`AppealRules.MarkCounts`):
  `AppealReads.EndorsementCountsAsync` joins `endorsement` to `reason` and `position` on read (the bill's page counts all
  its published arguments' marks once, over that record only: `CountedMarksOnRecordAsync`, used by `ReasonOrderAsync`
  for the order and the figures), so the figure, the order on
  the bill's page, `MineAsync`'s own arguments, the similar arguments, the moderators' merge candidates and the summaries'
  pool (`DigestSource.ReasonPoolAsync`, hence `ChoiceRules` and the snapshot) all use counted marks; nothing is stored, so
  taking, changing or withdrawing a side (`TakePositionAsync`, `ClearPositionAsync`) deletes no mark. Editing until someone
  reacts counts every mark (`AppealReads.ReactionCountsAsync`, `EditReasonAsync`), and so does the limit. The caller's own
  uncounted marks are `MyBillRecordResponse.Uncounted`; `RecordReasons` shows them pressed with a note under the row
  (`Reasons.Uncounted.NoSide.{side}` / `.Other.{side}`, `#mark-note-{id}`, the button's `aria-describedby`). Withdrawing
  the consent (`PositionErasure`) still deletes marks. How often marks do not count (owner, 2026-11-18), counts only, no
  person; run as the owner role (`endorsement` and `position` are withheld from `lt2_readonly`); the last row (no bill) is
  the total:

  ```sql
  SELECT b.bill_number,
         count(*)                                                    AS marks,
         count(*) FILTER (WHERE p.side = r.side)                     AS counted,
         count(*) FILTER (WHERE p.side IS NOT NULL AND p.side <> r.side) AS other_side,
         count(*) FILTER (WHERE p.side IS NULL)                      AS no_side
  FROM appeals.endorsement e
  JOIN appeals.reason r ON r.id = e.reason_id
  JOIN appeals.bill_record b ON b.id = e.record_id
  LEFT JOIN appeals.position p ON p.record_id = e.record_id AND p.user_id = e.user_id
  GROUP BY ROLLUP (b.bill_number)
  ORDER BY b.bill_number NULLS LAST;
  ```
- **Sides by pressing (design 8.7, owner 2026-11-18).** `SideButtons`, used by `SidePicker` and `MyAgendaSide`: the pressed button, pressed again,
  sends `DELETE /bills/{n}/record/position` with `{ side }` (`IAppealsApi.ClearPositionAsync(number, PositionRequest?)`;
  the module's `ClearPositionAsync` withdraws only that side, `AppealRules.WithdrawalApplies`, so a late or stale press is a
  no-op; no body withdraws whatever side there is). No "Atsiimti" for sides (`Side.Withdraw`, `Agenda.Withdraw` removed);
  `Side.PressAgain` is only the pressed button's `title` (owner, 2026-11-19: no line under the buttons, after a press
  either; a later onboarding is to explain it, design 12-open).
  Disabled while a request runs (`Busy`); `SidePresses.Ignored` drops a double click's second press (`MouseEventArgs.Detail`).
  The pair (`.sides`) carries `aria-busy` while disabled for waiting (`Locked`; `Waiting` in a row, until its first
  read ends), which keeps the buttons in full colour (lt2.css "Waiting", owner 2026-11-18). **An early press** (owner, 2026-12-28):
  prerendered buttons are not disabled but carry `data-early-press`; `js/lt2-early.js` (in `App.razor`, before Blazor) remembers the
  pressed id and the bill's number and writes `Side.Early` into `.sides__early`; the island asks `lt2Early.take(number, ids)` on its first render and calls
  `ChooseAsync` once the member's answer is read, never to withdraw; a press on the chosen button, or another page, forgets it. A side is sent
  through `Appeals/SideWrites`, which both pairs of a page watch. The buttons' fill means chosen only: no fill on hover or focus (`lt2.css`, "sides").
  Tests: `SidePickerTests`, `MyAgendaTests`; E2E `EarlyPressTests`.
- **The arguments a page at a time (design 8.12.1, owner 2026-11-19).** `GET /bills/{n}/record` carries each side's first
  two (`ReasonLimits.First`) and `ReasonTotals`; `GET /bills/{n}/record/reasons?side=&cursor=&limit=` (`GetReasonsEndpoint`,
  `IAppealsModule.ReasonsAsync`, ordered in SQL by the counted marks, then `CreatedAt`, then id; `ReasonLimits.Max` 100)
  the rest; `GET /reasons/{id}` (`GetReasonEndpoint`, `ReasonAsync`; one 404 `reason.not-found`) one published argument.
  `RecordReasons` keeps each side as a column (`Columns`, a `ReasonPageResponse` per side, persisted from the prerender;
  `ReasonPaging`, unit-tested): the address asks how many (`?argumentai-uz=` / `?argumentai-pries=`, `ReasonLimits.Parameter`,
  read on the server, and in the browser up to it should enhanced navigation have grown it before the island started);
  "Rodyti daugiau argumentų" under each column is `<ShowMore>` (`#reasons-more-{side}`, status `#reasons-more-{side}-shown`),
  the island's `MoreAsync` reads 20 more (`ReasonLimits.Step`) in place and focuses the first added without scrolling. The linked argument (`?argumentas=`), one a comment link or
  `?komentarai=` names, and the one just published are pinned first in their side (`ReasonPaging.Pin`), read alone when
  their pages would not bring them; "Rodyti tik neskaitytus" reads the new ones the pages lack (`NewTexts.Reasons`) and adds them
  last. The server renders the discussions of every argument it shows; one a later page brought reads its own on opening.
- A "Man svarbu" moves nothing on the page: `RecordReasons` keeps the shown order
  after the person's own action (`ReasonPaging.Refresh`: each column read again through as many as it had read, the
  order by marks returns on the next read) and gives the pressed button
  the focus back without scrolling. It is a toggle whose button stays neutral, only the heart (`Icon` `heart`, `.icon__fill`)
  filling in the brand's green while marked (owner, 2026-11-17); a visitor's is a `LandingPath.SignInLink` back to the bill
  of the same look. One hint, the circled "i" beside the first shown "Man svarbu", "Kas yra „Man svarbu“?" (`Reasons.EndorseWhat`, owner
  2026-11-17; an icon since 2026-12-28), says when it can be marked (either side, not one's own argument, counted only on the side one asks for; owner,
  2026-11-18), "Plačiau" to
  `/metodika#arguments`; the same served markup for everyone, gone for the MP's own account once the island runs.
- **The bill's page (design 8.12.1, owner 2026-11-17).** The header: "Projektai / Įstatymo projektas XVP-0412" (no label
  line), the title, one `.follow-line` of two groups (`__what`: the stage tags, `OfficialTitle`; `__do`: `FollowButton`, `BillModeration`, `ShareButton`); header and body in a
  `.stack--snug` (8px apart, owner 2026-12-30). Then one `.bill-grid` whose parts stand in a phone's order (owner, 2026-12-28):
  `.bill-grid__about`, `.bill-grid__result`, `.bill-grid__sides` (round `#sides`, sticky), `.bill-grid__stages` (`#stages` with
  `#planned-source` and `DateFlagForm`); then in one `.stack`
  `BillSidesAgain`, `WhatsNew`, `BillResponses`, `OrganisationPositions`, `RecordReasons`, `BillDebates`, `BillProposals` (a phone's order; on a wide screen `.bill-rest` shows the last two right after `BillSidesAgain`), the votes and `#digests` (side by side in `#bill-lists`), `SourceLine`; lt2.css places the first ones in two columns.
  `#sides` is one island, `Lt2.Web.Client/Appeals/BillSides`: `SidePicker` (after a side `#side-write`, which raises
  `MyBillState.WriteAsked` for `RecordReasons`, and `#side-invite`, which opens the share sheet or copies the link, `lt2Share` of `js/lt2-share.js`, said in `#side-invited`; `ShareLine` only when neither worked), `SideCounts` (`#count-for`,
  `#count-against`; the Seimas's too, `#seimas-numbers`, from `SeimasVoteView`), `SidesNote`, `SideProposalLine`, `ThresholdLine` in
  `#threshold`, `#not-a-poll`. `BillSidesAgain` (`#sides-again`, ids prefixed `again-`; right under the two columns, first in the box it is sticky in) shows while `BillPage._askAgain`: an open record with
  speeches, proposals, statements or arguments. The e-seimas link stands once: in `#description-source` or under `#no-description`
  while the page has the voting; only the full-width `StagesSheet(inGrid: false)` (hidden record, finished bill nobody
  took part in) carries "Projektas e. Seime" (owner, 2026-11-18). Then at the page's full width: `BillResponses`, `OrganisationPositions` (each only
  when there is something to show) and `RecordReasons` (always). An argument reads name, text, action row; "Komentarai"
  opens in its side's column (no stacking of the sides); a chosen action of "⋯" opens under the row, above an open
  discussion (`.act > .act__panel` before `.discuss__panel` by `order`).
- Reasons and marks per person per bill are settings (`Appeals:ReasonsPerPerson`, `Appeals:EndorsementsPerPerson`);
  0 = no limit, the default. A limit switched on later removes nothing and counts only shown or waiting reasons.
- **Threshold:** one for all bills, `Digest:ThresholdDefault`, never below `Digest:ThresholdMinimum`; a moderator may set
  a bill's own number with a public statement (who set it: `default` or `moderator`). A bill once in a summary really sent
  stays eligible. No objection flow in the product and no automatic override before a vote.
- **Descriptions** ("Apie ką projektas", design 8.13): one per bill, written or corrected by a moderator on any active
  bill with a statement, or made by the summary job from official text, shown at once, with a public history; labelled
  "Sukurta DI · žmonių neperžiūrėta" (the job's, read by nobody), "Sukurta DI · taisė žmonės" (a moderator confirmed or
  corrected AI text), or "Parašė moderatorius". Beside it: the day it was made, the official text it was made from when known, the history and "Pranešti
  apie klaidą"; a report reaches the queue, where a moderator confirms (an `ai` text becomes `ai-draft`), corrects or
  removes it. A description a person ever wrote, corrected or removed is never written over by the job. Without one the
  page says so and links to the Seimas page. Descriptions never go to MPs.
- **The description's public statement** (design 8.13, owner 2026-11-25): writing, correcting, removing (required) and
  confirming (optional) take a public statement, stored as an `appeals.revision` row `statement` with the action's time
  (beside `description`, `plain_title`, `description_url` when the address changed, and `description_source` `ai` →
  `ai-draft` for a confirmation), so an address-only change and a confirmation are history entries too.
  `AppealsService.HistoryAsync` groups the rows of a time into `DescriptionRevision` (`UrlChanged`/`OldUrl`/`NewUrl`,
  `Confirmed`, `Statement`); `RecordHistory.razor` shows them (`.history-url` "A → B" through `OfficialLink`,
  `.history-statement` through `TypedText`, " · aprašymas patvirtintas be pakeitimų"). The moderators' log keeps its own
  copy. The summary job's entry carries the AI's statement.
- **The AI's document choice and statement** (design 8.11.4, 8.13, owner 2026-11-25): `IBillTextSource.ReadAsync` gives a
  `BillReading`: the address of the version read (null while none is known) and its `BillDocument`s (`BillDocumentKinds`: explanatory note, bill text; `pasted` for the form's text;
  `explanatory-note-earlier` from `BillTextReader.NoteIdAsync` when this version has no note: `BillTextPages.EarlierVersion`, `SourceAddress` gives the bill's text's address for it); on a "not enough" answer,
  or a valid one with `DraftAnswer.WantsComparison` (the line "Lyginamasis variantas: reikia", or a statement naming that version),
  `DescriptionDrafting.AskAsync` (the job's and the draft's one way to ask) reads `ReadComparisonAsync` for that address (the comparison version, `MarkedText`)
  and asks once more (`AiDraftRules.WithComparison`, from all that was read, not only what the first request sent; it drops the note before the bill's text; an answer naming it gets the bill's text's address, `SourceAddress`);
  `DraftStatements.Publishable` takes claims that a document was missing out of either answer's statement;
  `AiDraftRules.Sendable` keeps them whole within 200 000 characters together (`ReadMaxLength`; pasted text 20 000,
  `SourceMaxLength`); `ClaudeDraftMapping.UserMessage` numbers them in `<document>` elements; `DraftAnswers.Read(answer, documents)` wants the title, the description, `Šaltinis: N` and
  `Paaiškinimas:` with the statement, or it is a failure. The draft (`DescriptionDraftResponse.Statement`,
  `.DescriptionUrl`) fills the form's statement and, for a read document, "Oficialaus teksto adresas"; without pasted text
  it reads the documents only where a reader exists (`AiStatusResponse.ReadsOfficialTexts`; `draft.source-unavailable`
  when none can be read). The job stores the named document's address (the description's address rule) and the statement.
  Both keep the note's own address (`bill_record.explanatory_note_url`; a draft's in `ai_draft_request` until the description is saved),
  so `BillRecordResponse.DescriptionFromNote` lets `BillPage` name the link `#description-from` "Aiškinamasis raštas"
  (`RecordRules.IsFromExplanatoryNote`, `NoteOf` on a moderator's save; "Projekto tekstas" when it is the bill's own address, else `What.MadeFrom`). An earlier version of the bill
  (`BillTextAddresses.IsBillText`) is `What.Earlier`, and has no link once `BillRecordResponse.DescriptionCompared`
  (`DescriptionCheckRules.ComparedSince`: a checkpoint of 8.13.3 passed after the address was given, and the text was made anew or checked after it;
  kept in `bill_record.description_compared_at` by `DescriptionCheckReads.KeepComparedAsync`, so a third version does not undo it).
  Whether two addresses are one e-seimas document is `BillTextAddresses.Same` (SharedKernel), never a comparison of the strings.
  A version, or a first address, that comes during a try (`BillCheckpoints.VersionUrl` is not the reading's address) makes it `overtaken`, however it ended, and it is asked again on the next run.
  The reader is `Lt2.Parliament` `Import/BillTexts/BillTextReader` (pure page reading in `BillTextPages`), added to both
  hosts by `AddParliamentBillTexts` (it replaces Appeals' `UnavailableBillTextSource`); `CanRead` = `ESeimas:BaseAddress`
  set. A bill without `e_seimas_url` is searched for by its number (`BillSearch`, the field ending `:paramAdoptionNo`; the TAP
  row of the latest revision) and the address stored, unless the import stored one meanwhile, which is then read. Tests:
  `RecordedSearchTests`, `RecordedBillTextTests` (import, on the recorded e-seimas pages), `BillTextReadingTests` (integration, a
  stand-in e-seimas); the job and the draft use stand-in readers.
- **An AI agent in the moderator's form** (design 8.13, owner 2026-11-25): "describe" has a checkbox
  `#describe-by-ai-{Key}` (`name=writtenByAi`, `tabindex=-1`) inside `.visually-hidden` `#describe-by-ai-box-{Key}`, label
  `AppealUi` `Mod.WrittenByAi`; it sends `ModeratorDescriptionRequest.WrittenByAi`, and
  `RecordRules.SourceOfModeratorText(fromDraft, writtenByAi, current)` makes a changed text or title `ai`. Two browser
  skills drive this form on the bill's page (a dialog, design 8.12.3), finding fields by their labels (`{Key}` is the record's id once one
  exists, else the number): `.claude/skills/seimas-project-description` fills it and leaves the box unticked for the
  moderator to save; `.claude/skills/seimas-describe-queue` works through the "Be aprašymo" tab (`#undescribed`,
  `#undescribed-ai-{Number}`), ticks the box and saves, and recognises its own earlier saves by the statement's fixed
  first sentence in `/seimas/{Number}/istorija`. They rely on the labels and messages they quote (the fields, "Kiti veiksmai",
  "Rašyti/Taisyti aprašymą", `Mod.WrittenByAi`, `Mod.Done.describe`, the source labels); keep them in step.
- **The readable title** ("Trumpas pavadinimas", design 8.13.1, built; owner, 2026-11-24): `bill_record.plain_title`, at most
  90 characters and one line, kept with the description (same source, label, day and history; a history entry holds both,
  `DescriptionRevisionResponse.TextChanged`/`TitleChanged`). The moderator's form (`ModerationActions`, "describe") has the
  field `describe-title-{Key}` above the description (parameter `CurrentPlainTitle`; the draft fills it) and sends
  `ModeratorDescriptionRequest.PlainTitle`. A list row is `BillTitleLink` (`Lt2.Web.Client/Components`): the readable title as
  the link, alone (the official one is only on the bill's and a vote's page, and in the MP's own list), the row's tags above; used by `TimelineItem` (front page,
  agenda, `/projektai`), `VotedItemMain` (front page and `/seimas/balsavimai` through `VoteTimeline`), `VoteRow` (MP votes,
  MP profile, faction and committee pages), `MyBillRow` (`Mano projektai`, the front page's own bills) and the statistics
  list. The titles come from the Appeals module once per answer (open and closed records only): with each row's state where the
  host reads one (`BillRecordState.PlainTitle` from `IAppealsModule.BillStatesAsync`, `ClosedRecordFacts.PlainTitle`), else with
  `IAppealsModule.PlainTitlesAsync`: `AgendaReads` (`AgendaItemResponse.PlainTitle`, `AgendaVoteResponse.PlainTitle`, from the
  states), `ParliamentReads` (`BillLink.PlainTitle` on every list of votes), `FollowReads` (`FollowedBillResponse.PlainTitle`),
  `AnalyticsReads` (`BillComparisonResponse` from the closed records, `SplitVoteResponse` from the discussed bills' states and
  `PlainTitlesAsync` for the rest); the Appeals lists carry `BillRefResponse.PlainTitle`. Inside the module every list's row
  (active, closed tab, `BillStatesAsync`) is composed by one `AppealReads.RowStatesAsync` (counts, threshold, arguments). On the
  summaries (email, `DigestPage`, `DigestModeration`) it leads with the official one small under it: `DigestCandidate.PlainTitle` from
  `IReadableTitles`, kept in `digest_item.plain_title`. The MP's own list (`MpBills`) does the same, live. Not on MP responses, the moderation queues' bill lines or emails to MPs. Members' emails take it through
  `IReadableTitles` (SharedKernel, implemented by Appeals' `ReadableTitles`; none while a report about the description is
  open): the follow notices with `IBillCatalogue.FindManyAsync(titles, …)`, Appeals' notices with `AppealReads.MailBillAsync`. The bill's page (`BillPage`): the
  readable title is the `<h1>` and the `<PageTitle>`, then `OfficialTitle.razor` (`details#official-title`, last in `.follow-line__what`; owner, 2026-12-28 and 2026-12-30), with no
  label of its own (the source's label is the description's, `#description-source`, owner 2026-11-29); the link preview carries it
  and the description whatever their source, unless a report about the description is open
  (`BillRecordResponse.DescriptionReported`, owner, 2026-11-26). The vote's page (`VotePage`, `ParliamentReads.VoteAsync` titles `VoteResponse`'s bill too):
  the readable title is the `<h1>` and the `<PageTitle>`, then the same `#official-title`, the wording as the lead; no source tag;
  the link preview carries it unless `RecordDescriptionResponse.DescriptionReported` (read with `IAppealsApi.GetRecordDescriptionAsync`, `GET /record/description`: the record's description only, no counts or arguments; the vote's and the bill's preview images read the same, the bill's page passes `RecordDescriptionResponse.Of` its whole record; `BillPageReadTests`). The history page (`RecordHistory`) leads with it and shows a title change under "Trumpas
  pavadinimas" (and the description under "Aprašymas" when both changed). Tests: `ReadableTitleTests`, `LinkPreviewTests`,
  `AnalyticsTests` (integration); `BillTitleLinkTests`, `ModerationActionsTests` (unit).
- **The summary job** (worker, every five minutes, 07–22; `DescriptionSummaries`): the bills on "Projektai be aprašymo" are its
  queue (`UndescribedBillReads.OrderedAsync`, the list's order, a finished bill members asked about too; owner, 2026-12-22),
  then the other active bills without a description, planned first (soonest first), then the newest by number (`SummaryRules.Order`); at most `Ai:SummariesPerDay` a Vilnius
  day (30; 0 = off), a third of it kept for the list (`SummaryRules.LeftForUnlisted`); the text comes only through `IBillTextSource`
  (e-seimas, when `ESeimas:BaseAddress` is set; otherwise nothing is read and it says so once in the log). An unavailable or insufficient text waits seven days, a failure or a bill without an address (`no-address`) one. Audited per summary with the system as
  the actor, never the text. Only the bill's number, title and official text go to the provider.
- **Moderation after the fact:** nothing waits for approval except arguments flagged by pre-screening or reports. Hiding
  a bill's record closes taking part on it (sides and arguments kept unseen; "Atkurti" brings them back). A moderator
  in a staff-passkey session gets the queue's argument actions on the bill's page too (owner, 2026-11-14), from the
  moderators-only answer `GET /moderation/bills/{number}`; nobody else sees a control or anything from it.
- **"Palikti" on a bill answers its reason (design 8.3, owner 2026-11-26).** `KeepRecordAsync` closes date flags (reports close
  with the action) and stores `agenda_kept_for`/`_stage`/`_participants` and `surge_kept_at`. The queue's agenda reason is
  `RecordRules.UnderThresholdOnAgendaDue` (back when the date or stage changes, or at `NearThreshold`, half the threshold, after
  being kept below it); its surges are `AppealReads.QueueSurgesAsync` (positions after `surge_kept_at`; the page and summaries
  keep `SurgesAsync`). `HasOpenItems` (queue and `BillStateAsync`) offers "Palikti" for any of them; `ModerationActions.Primary`
  is keep, else release on a held bill, else confirm or publish. Tests: `RecordRuleTests`, `ModerationActionsTests`,
  `PlannedDateTests.Kept_on_the_agenda_…`, `AppealStatsTests` (surge).
- **The moderators' page is tabs (design 8.3, owner 2026-11-25).** `/moderavimas` (`Pages/Moderation.razor`), the tab in
  `?skiltis=` (`Lt2.Web.Client/Appeals/ModerationTabs`: the codes, the order, `Open` the pure rule for the tab without one,
  `ModerationTabRuleTests`): work tabs `projektai` (`RecordQueueList`), `argumentai` (`ReasonQueueList`), `organizacijos` and
  `pozicijos` (`OrganisationQueueView`, `Statements`; one answer holds both), `atsakymai`, `profiliai`, `komentarai`; reference
  tabs `be-aprasymo` (`UndescribedList`), `paslepti` (`HiddenList`, which holds the other kinds' hidden views) and `apribojimai`
  (`RestrictionList`). The counts come first from
  `GET /moderation/counts` (`ModerationCountsResponse`, numbers only; `ModerationCountReads` in `Lt2.Web/Services` asks each
  module's counts one after another: `CountsAsync` of `IAppealsModeration`, `IOrganisationModeration`, `IMpResponseModeration`
  and `ICommentModeration`, and `IMemberProfiles.ModerationCountsAsync`). Each count is its own query, built by the same
  private builder as its list (`DueReasons`, `HiddenRecords`, `DueOrganisations`, `DueStatements`, `DueResponses`,
  `ReportedComments`, the profiles' `Reported` and `Hidden`, `WritingRestrictionReads.Unlifted` …), so it is the total the
  list states without reading the list; a list composed in memory (the records' queue, `DueRecordsOfAsync`; "Projektai be
  aprašymo", `UndescribedBillReads.ListedAsync`) is decided by one method that the list and the count both call, and the count
  maps no row. The counts: the queue's two, the organisations' two, the responses' and comments' queues, reported profiles,
  "Projektai be aprašymo", every hidden item (records, arguments, blocked organisations, hidden statements, organisations kept
  out of summaries, responses, "Apie mane" texts, comments) and the restrictions. Only the open tab's list is read: the queue answer takes `?list=records|reasons`
  (`QueueLists`; the other list comes empty with a total of 0; without it, both; another value is `queue.list-invalid`).
  A tab is a link (`ModerationTabs.Link`); in the running island it opens in place (`data-enhance-nav="false"`, the click
  prevented) and the address is replaced (`history.replaceState`), so a refresh, Back to the page and a copied link keep it.
  After an action the item's component calls the cascaded `QueueChanges` (`ModerationActions`, `CommentModerationActions`,
  `OrgModerationActions`, `RestoreForm`, `RestrictionList`, `ResponseModerationView`, `ProfileModerationView`) and the page
  reads the counts again. Tests: `ModerationTabsTests` (integration), `ModerationPageTests` (unit, bUnit).
- **"Projektai be aprašymo" (design 8.3, owner 2026-11-25).** The tab `be-aprasymo` (`Appeals/UndescribedList.razor`), from
  `GET /moderation/undescribed` (`GetUndescribedEndpoint`,
  moderators only; `IModerationApi.GetUndescribedAsync`, `IAppealsModeration.UndescribedAsync`, handler
  `Application/UndescribedBillReads`). Bills without a description, whose record (if any) is not
  hidden, that members asked a description for (any bill, finished too) or, while active, that have some activity (a
  participant, a published argument or a follower); the rule is `Domain/UndescribedRules` (`WantsDescription`, whether the asks stay;
  `IsListed(asks, active, …)`: an ask, or active with `BillListRules.Activity` above 0; `Order`: the most asks first, then
  `BillListRules.Order` by activity, the most first, then the soonest planned date, then the number; `UndescribedRuleTests`).
  The numbers come from `BillAttentionReads` (shared with "Tikrintini aprašymai"; followers through
  `IFollowerCounts.BillsAsync`, Notifications, numbers only), planned dates through `IPlannedAgenda`,
  the asked finished bills' facts through `IBillCatalogue.FindManyAsync`. At most 100 rows with the total (`<QueueCut>`);
  each row `#undescribed-{number}`: the number, "Baigtas" (`#undescribed-finished-{number}`),
  `<BillTitleLink>`, "Aprašymo paprašė: n" (`#undescribed-asks-{number}`, when any), "Dalyviai: n · Argumentai: n ·
  Sekėjai: n", the planned date; the links lead to the bill's page, where the description is written.
  Tests: `UndescribedBillsTests`, `DescriptionAskTests` (integration).
- **"Tikrintini aprašymai" (design 8.13.3, owner 2026-12-16).** The tab `tikrinti` (`Appeals/DescriptionCheckList.razor`),
  from `GET /moderation/description-checks` (`GetDescriptionChecksEndpoint`, moderators only;
  `IModerationApi.GetDescriptionChecksAsync`, `IAppealsModeration.DescriptionChecksAsync`, handler
  `Application/DescriptionCheckReads`). Shown records with a description, due by `Domain/DescriptionCheckRules.Of`
  (the later of `description_at` and `description_checked_at` before the latest consideration-stage result, or before the
  Vilnius start of the adopted act's publication day or the later `legal_act.published_read_at`; the later point is the
  `Checkpoint`, `DescriptionCheckpoints`; the row's `Since` stays the publication day);
  order `DescriptionCheckRules.Order` (oldest point first, then number). After them every other `ai` text on a shown record,
  which nobody has read (`DescriptionCheckRules.IsUnread`, checkpoint `unread` without a `Since`; owner, 2026-12-22), in the
  order of "Projektai be aprašymo" (`UndescribedRules.Order` over `BillAttentionReads`; the numbers in
  `DescriptionCheckResponse.Unread`); `DescriptionCheckRuleTests`. The points come from
  the Parliament module through `IBillCheckpoints` (`Infrastructure/BillCheckpointReads`, which finds acts with
  `LegalActLookup`, the same lookup as the bill page's act). Count `descriptionChecks` in the queue's counts. Rows
  `#description-check-{number}`: number, `ai` label (not on an unread row, whose reason says it), "Baigtas", `<BillTitleLink>`, "Parengta … · Patikrinta …"
  (`#description-check-made-{number}`), and `#description-check-why-{number}` ("Yra naujesnė projekto redakcija" (checkpoint `version`: `bill.version_changed_at`,
  set by `ParliamentImporter.UpsertAgendaItems`, which keeps each item's `agenda_item.bill_document_id`, and `DescriptionCheckRules.Versions`), "Po svarstymo {date}", "Paskelbta TAR
  {date} · {kind} Nr. {number}" linking the act, or "DI tekstas neperžiūrėtas", with `#description-check-asks-{number}` and
  `#description-check-counts-{number}`). The bill page's action `check` ("Patikrinta, netikslumų nėra",
  `POST …/description/check`, `DescriptionCheckRequest` with the required statement and the hidden `writtenByAi` box,
  `ModerationService.CheckDescriptionAsync`) sets `bill_record.description_checked_at` and adds the revisions
  `description_check` (`DescriptionCheckers`: `person`/`ai`) and `statement`; audited `moderation.record.check`, answers no
  report. The history shows "aprašymas patikrintas, netikslumų nerasta" (`History.Checked`/`History.CheckedByAi`), the bill
  page "Patikrinta {date}" (`#description-checked`) when later than the text's day. `.claude/skills/seimas-describe-queue`
  section 5 works the list by hand. Tests: `DescriptionChecksTests` (integration), `ModerationActionsTests` (unit).
- **The server's checks of that list (design 8.13.3 "The check job", owner 2026-12-22).** `DescriptionCheckJob`
  `description-checks` (worker, hourly at :10, 07–22 Vilnius) calls `IDescriptionCheckRun` (`Application/DescriptionCheckRun`):
  the due rows (`DescriptionCheckReads.DueAsync`, never the unread ones), at most `Ai:DescriptionChecksPerDay` asked of the
  provider a Vilnius day (30; 0 = off; counted by the attempt's `asked_on` and `asks`), apart from the summaries. An answer is
  stored only while the same check is still due (`DescriptionCheckReads.IsSameAsync`: the same point, the same act); one that came
  to nothing meanwhile is `overtaken` too (`StandingAsync`), so it does not wait a day. The text comes through `INewestBillTexts`
  (`NewestBillTextReader`: e-seimas before publication, the register's `tekstas_lt` by `BillCheckpoints.ActId` after publication).
  The provider answers `Ai/description-check.prompt.md` through `IAiAssistant.CheckDescriptionAsync`;
  `DescriptionCheckAnswers.Read` applies the named places exactly or refuses the whole answer, `DescriptionCheckTexts` writes
  the statement and the findings. `DescriptionCheckRules.MayCorrect` (`ai` only) decides between correcting and telling
  moderators; `MayTry`/`RetryAfter` when a bill is taken again. The last try per bill is `appeals.description_check_attempt`
  (`DescriptionCheckOutcomes`); its word (`DescriptionCheckNotes`) and findings show through `Appeals/CheckNote.razor` on the row
  (`#description-check-note-{number}`) and on the bill's page (`#moderate-description-check-note`). Audited `description.check.made`.
  Tests: `DescriptionCheckRuleTests`, `DescriptionCheckAnswerTests` (unit), `DescriptionCheckRunTests`,
  `NewestBillTextTests` (integration).
- **"Aktualus" (design 8.13.4, owner 2026-12-22).** `DescriptionSummaryJob` calls `IBroadInterestRun`
  (`Application/BroadInterestRun`) after the summaries: described records with `bill_record.broad_interest` null, twenty a request
  through `IAiAssistant.JudgeBroadInterestAsync` (`Ai/broad-interest.prompt.md`), at most `Ai:BroadInterestPerDay` a Vilnius day (200;
  0 = off), counted by `broad_interest_tried_at`. `BroadInterestRules` holds who is due, a moderator's check and the answer's
  reading. Columns `broad_interest`, `broad_interest_reason`, `broad_interest_by` (`InterestJudges`). The list's filter is
  `BillListQuery.BroadInterestOnly` (`broadInterest=true`). Both views of `/projektai`, `/darbotvarke`, `/seimas/balsavimai` and
  `/p/{slug}/balsavimai` open with the marked bills (`OpensMarked` of `AppealList`, `AgendaPage`, `VoteListState`:
  no search, no filter; `aktualus=visi` is everything, `BroadInterestOnly`) and have `<ListSwitch>`
  (`#interest-toggle` opens it; `#interest-marked`, `#interest-mine` for a member, `#interest-all`; `#to-all` after the last row, `#committees-to-all` on the agenda's second sheet) from
  `allTotal` and `broadInterestTotal`; the votes and an MP's votes count and narrow by the numbers of
  `IAppealsModule.BroadInterestBillsAsync` (`VoteHistoryFilter.Marked`, `MpVoteFilter.Marked`), the agenda page by
  `AgendaItemResponse.BroadInterest`, a planned day's head saying "3 iš 24 projektų" (`AgendaWords.BillsOf`). A link that
  promises everything uses `AgendaPaging.Whole` or `VoteList.Whole`. The rows' tag is `Components/Appeals/BroadInterestTag.razor` (`data-broad-interest`), from
  `BroadInterest` of `BillListItemResponse`, `AgendaItemResponse`, `AgendaVoteResponse` and, in the lists of votes, `BillLink`
  (`ParliamentReads.RowWordsAsync`); the bill page's line
  `#broad-interest` under `#description-source` (`BillRecordResponse.BroadInterest`). The bill page's actions `interest` and `uninterest`
  (`PUT …/broad-interest`, `ModerationService.SetBroadInterestAsync`) are offered only where the host passes `BroadInterest`, not in
  the queue. Tests: `BroadInterestRuleTests`, `ModerationActionsTests` (unit), `BroadInterestTests` (integration).
- **Tags and similar bills (design 8.13.5, 8.35.5, owner 2027-01-01).** `DescriptionSummaryJob` calls `ITagRun` (`Application/TagRun`) after the mark "Aktualus": described records with
  `bill_record.tags_by` null, twenty a request through `IAiAssistant.TagBillsAsync` (`Ai/bill-tags.prompt.md`), at most `Ai:TagsPerDay` a Vilnius day, counted by `tags_tried_at`.
  `IBillTextSource.ReadNoteAsync` gives the explanatory note (`AuthorKeywords` finds the authors' keywords in it) and the bill's "Susijęs projektas" list (`related_bills`, a package);
  where it was not read then (`related_read_at` null), `TagRun.ReadPackagesAsync` reads it by `ReadPackageAsync`, before and apart from the tagging. An answer comes with the model that gave it (`AiAnswer`), which every job's audit entry uses.
  `TagRules` holds a tag's form, its key (folded) and the answer's reading. `BillTags` is the module's one reading of them, the search in them, with "#" (`SearchAsync`) and without (`WithWordsAsync`), both called by `BillCards.SearchAsync`, and
  `ITagModeration`, under `AdvisoryLocks.TagsAsync`; renames in `appeals.tag_rename`. The page `Components/Appeals/TagsStaff.razor` (`/moderavimas/zymos`, `#bill-tags-form`, `#tag-rename-form`, `#tag-remove-form`) is forms alone over
  `Services/TagStaff.cs`, no endpoint (an exception in `ModuleBoundaryTests`). `Components/Appeals/BillTags.razor` shows tags as links (`#bill-tags` on the bill's page; `Quiet`, as words, on the number's line `Components/Appeals/TagLine.razor`: `#tags-{number}` on the rows of `/projektai`, from `BillListItemResponse.Tags`, and `#tags-{entry}` in "Veikla", from `BillRecordState.Tags`; the other lists the same way: `TimelineItem` `#tags-{place}` from `AgendaItemResponse.Tags`, `VotedItemMain` `#tags-voted-{vote}`, `VoteRow` `#tags-vote-{vote}` and the list of proposals from `AgendaVoteResponse.Tags` or `BillLink.Tags`, filled for votes by `IAppealsModule.TagsAsync` in `ParliamentReads.RowWordsAsync`, null and left out of the JSON where there are none; `.hashtags--line` keeps them to one line and `js/lt2-tags.js` shows "…" where some do not fit).
  The likeness is the pure `SimilarBillRules`; `Application/SimilarBills` (port `ISimilarBills`) keeps the tagged bills a minute (a test removes `SimilarBills.CacheKey`) with the committees from Parliament's
  `IBillCommittees`. The bill's page: `AppealsReads.SimilarAsync` (without the bills of `IParliamentQueries.TogetherAsync`), `GET /bills/{number}/similar`, `#similar-bills`. The feed: `NewsPage.Similar`, `#similar-feed`; "Man neaktualu" is the island `Activity/NotForMe` and `Follows/HiddenSuggestions.cs`, under the same person's lock as `NewsSeenStore`.
  Tests: `TagRuleTests`, `SimilarBillRuleTests`, `NotForMeTests` (unit), `BillTagTests`, `DescriptionSummaryTests` (integration).
- **Following a tag (design 8.11.9, owner 2027-01-02).** `follow` kind `tag`, key `SearchText.Fold` of the tag; `GET /me/tags`, `PUT|DELETE /tags/{tag}/follow` (`tag.unknown`). Appeals gives the tags through `ITagDirectory`
  (`Application/TagDirectory`, over the tagged bills kept a minute: a test removes `TaggedBills.CacheKey`); `ITagModeration.RenameAsync` moves the follows in its transaction through `ITagFollows` (Notifications, `Follows/TagFollows`, under
  the tag's lock `LockKey`, which a new follow takes too). Emails: `SeimasNoticeKind` (`Follows/TagNotices.cs`) is the base of the planned, committee, voted and closed kinds and gives each bill's followers, themselves or by a tag
  (`BillFollower.Tags`), with the switch of each (`tag_seimas`); `TagBillNotices` is the kind `registered` (`tag_new`, `email.follow-tag-bill`). The payloads carry `Tags`, and the texts of who is told by a tag have the keys that end in `.Tag`.
  The feed: `NewsFeed` reads `BillEvents.OfTaggedAsync`, `NewsPage.ByTags`, `#by-tags-{number}`, with `NotForMe`. "Ką seku": the component `Appeals/TagFollows.razor` inside `FollowList` (`#followed-tags`, `#tag-search`, `#tags-suggested`).
  Tests: `TagRuleTests`, `TagFollowsTests`, `FollowTemplateTests`, `GatheredEmailTests`, `PushTests` (unit), `TagFollowTests`, `PhoneNoticeTests.A_tags_bills_…`, `MemberStopLinkTests` (integration).
- **"Prašau aprašymo" (design 8.13.2, owner 2026-11-27).** The island `Appeals/DescriptionAsk.razor` under
  `#no-description` on `BillPage` (`#description-ask`: the toggle `#description-ask-toggle` with `aria-pressed`, or for a
  visitor the sign-in link `#description-ask-sign-in`; `#description-asks` "Aprašymo paprašė: n"; the hint
  `#description-ask-what`, more at `/metodika#description-asks`); nothing when asking is closed. `GET/PUT/DELETE
  /bills/{number}/description-ask` (`DescriptionAskEndpoints`; `IAppealsApi.GetDescriptionAskAsync`,
  `AskDescriptionAsync`, `WithdrawDescriptionAskAsync`; `DescriptionAskResponse(Asks, Asked, Open)`), handler
  `Application/DescriptionAsks` (`IDescriptionAsks`), table `appeals.description_ask` (withheld from `lt2_readonly`).
  Asking is `Policies.Member` (no positions consent) and `RateLimits:Participation`; `UndescribedRules.CheckAsk` refuses
  (`description-ask.not-wanted`, 409) a bill that shows a description or whose record is hidden; an ask is written under
  the bill's lock. `ModerationService.WriteDescriptionAsync` (a text that no longer `WantsDescription`) and
  `ConfirmDescriptionAsync` delete the bill's asks (`DescriptionAsks.ClearAsync`) in their transaction. `AccountData`
  exports `descriptionAsks` and deletes them with the account. Tests: `UndescribedRuleTests` (unit), `DescriptionAskTests`
  (integration).
- **After the final vote** (design 6.9, owner 2026-11-15): a report about an argument or the description of a closed
  record reaches the queue. On a closed record a moderator can only hide and restore an argument, correct or remove the
  description and answer a report with "Palikti" (and hide the whole record, as before, or undo a moderator's close,
  below); each with a statement, audited,
  the author told. The frozen counts and summaries already made never change. Everything else (threshold, holds,
  urgent summaries, merging, publishing a waiting argument, confirming a description) stays refused; the rules live in
  `RecordRules.CheckRecordAction` / `CheckReasonAction`, and the queue offers exactly them. The bill's page asks
  whether the caller is a moderator on an open and on a closed record (`BillPage.razor`; owner, 2026-11-19), so a closed
  record's page shows only those actions (design 8.3).
- **A bill's actions on its page (design 8.12.3; owner, 2026-12-29).** Two islands on `BillModerationBase`: `BillModeration`
  (`#moderate-bill`, "Moderuoti", a shield (`ModerationMenu.Symbol`, `.icon-button`) in `.follow-line`, with the links `#moderate-comment-{id}`) and `DescriptionModeration`
  (`#moderate-description` in `#about`, with `#moderate-description-reports` and `#moderate-description-check-note`). Both use
  `ModerationActions` with `Part` (`ModerationPart`), which splits the offered actions and opens the form in a `ModalDialog`
  (`#action-dialog-{Key}`; `{Key}` starts `bill-` or `description-`); without `Part` (the queue, an argument's "Moderuoti") the
  form opens in place. The moderators' answer is read once and carried by `MyBillState.CarriedModeration`. Typed text of a closed
  form: `ModerationDrafts` (scoped, so for the tab), lines `#draft-{action}-{Key}`, which also tells `js/lt2-unsaved.js` (`lt2Unsaved.keep`) whether anything typed waits, so the browser asks before the tab is closed or
  reloaded on every page of the site, and `js/lt2-navigation.js` puts off its load in full after a deploy (`lt2Unsaved.pending`).
  Tests: `BillModerationTests` (unit), `ModerationApiTests` (integration), `AppealFlowTests` (E2E).
- **Who reads a moderator's explanation (design 8.3, owner 2026-11-22).** Each statement field's label says it:
  `AppealUi` `Mod.Statement.Author` (emailed to the author: an argument's hide, merge and restore, a comment's, "Apie
  mane", restoring an MP's response), `Mod.Statement.Public` with `Mod.Statement.Public.Hint.bill|response|organisation`
  (hiding a record, its threshold; hiding a response; blocking an organisation; `.description` for writing, removing and,
  with `Mod.Statement.Public.Optional`, confirming a description, shown in its history and emailed to its reporters;
  these three carry the `TextLayoutHint`) and `Mod.Statement.Staff` with `Mod.Statement.Staff.Hint`; an
  organisation's other actions keep `OrgMod.Statement`. `ModerationActions.StatementLabel`/`StatementHint` pick them for a
  bill's and an argument's actions; `RestoreForm.StatementHint`, `DigestModeration`'s `StatementForm` and
  `VoteClassificationDialog` carry the line under the label (`field__hint`, in `aria-describedby`). On the server one
  `StatementRequest` serves both: `StatementRequestValidator` (the shared `IValidator<StatementRequest>`) refuses a missing
  statement with `Statement.RequiredPlain` "Parašykite paaiškinimą.", and the endpoints whose statement goes to the author
  pick `StatementToAuthorRequestValidator` by type (`WithValidation<StatementRequest, StatementToAuthorRequestValidator>()`,
  `Statement.Required` "Parašykite paaiškinimą autoriui."): `HideReasonEndpoint`, `RestoreReason`, `LiftRestriction`,
  the comment's and the profile's hide and restore, `RestoreMpResponse`; `MergeReasonRequestValidator` and
  `RestrictionRequestValidator` name the author too (the helper `Statement(l, required, toAuthor)`). The code stays
  `validation` on `statement`. The modules' own `statement.required` already reads "Parašykite paaiškinimą."
  (`ProblemText`). Tests: `ModerationActionsTests`, `AppealContractTests` (unit),
  `ModerationApiTests.A_missing_statement_is_refused_naming_the_author_only_where_the_author_receives_it` (integration).
- **How a bill ended (design 7.2, owner 2026-12-22).** `Domain/BillOutcomes.cs`: the row `BillOutcome` (`bill_outcome`) and
  the pure `BillOutcomeRules` (`Of` a chronology, `MayHaveEnded`, `IsDue`, `IsOpenDue` for every other open bill weekly, `AdoptingVote`). Two readers, one writer
  (`BillOutcomeWrites.ApplyAsync`): `ParliamentImporter.ApplyProjects` and `Import/Outcomes/BillStatusReader` (`IBillStatuses`,
  `BillStatusJob` `bill-statuses`, hourly at :45, 07–22; the page is parsed by `BillStatusPage`; problems go to
  `reading_problem`, source `bill-status`; an older text's page leads to the newest by `BillSearch`, `NewestAsync`). An adoption sets `vote.adopted_by_status`, which every caller of
  `VoteRules.Classify` passes; `VoteSummaryResponse.AdoptedByStatus` picks the vote page's note (`#vote-outcome-note`,
  `Vote.AdoptedByStatus`); one stored before its vote was read is marked by `BillOutcomeWrites.MarkStoredAsync`, in every
  import after the votes. `LegalActLookup` takes the act by its number first. The same chronology gives `bill.registered_on`
  (`BillOutcomeRules.RegisteredOn`; `IBillStatuses.RegistrationsAsync`, second in the same job, fills the bills without one, 100 a run, tried
  again after `RegistrationAgain`), shown as `#registered` among the bill page's tags. Third in the job, `IBillStatuses.InitiatorsAsync` reads who initiated the bills
  (`Domain/BillInitiators.cs`: `BillInitiatorRules`; `BillStatusPage.PreparedBy`, `IsFirstText`; `BillInitiatorRuleTests`), shown by `<BillInitiators>` (`BillResponse.Initiators`, `#initiators`;
  `MpMentionTests`). Tests: `BillOutcomeRuleTests` (unit),
  `BillStatusPageTests`, `ImportTests.A_status_in_the_tais_projects_*` (import), `BillStatusReadingTests`, `RecordCloseTests`,
  `LegalActsTests` (integration).
- **Closing a bill that ended without a final vote (design 8.1 step 6).** `BillCatalogue.DecisionsAsync` reads an explicit
  approved rejection motion from the most recent vote on its bill, or e-seimas's status: rejected, withdrawn, or adopted with no vote on adoption (`BillDecision`, whose `Reason` is one of
  `ClosingReasons.WithoutVote` and whose `VoteId` is
  null when no vote is of that day). `RecordClosureFeed` leaves out a close more than 14 days after its decision
  (`RecordClosureFacts.IsNews`), so emails, phones and "Veikla" are silent about it. `CloseFinishedAsync` freezes the counts and records
  the date, vote source and system audit. `last_automatic_rejection_at` is when the decision last handled was made
  (`ClosingRules.IsPendingDecision`): set by that close, and by a moderator's reopen to the decision known then
  (`BillRecords.DecisionAsync`, also when a moderator had closed the record by hand), and kept on reopening so that
  decision cannot close the record again. A moderator can close the open record with "Uždaryti: projektas atmestas ar atsiimtas"
  under "Seime" in the record's menu
  (`ModerationActions`, `ClosingReasons` in the contracts), `POST /api/v1/moderation/records/{id}/close`
  (`CloseRecordEndpoint`, `CloseRecordRequest` + `CloseRecordRequestValidator`: `reason` `rejected`|`withdrawn`,
  `decidedOn`, `sourceUrl` by `OfficialTextAddress` and required, `statement`; `IModerationApi.CloseRecordAsync`).
  `ModerationService.CloseRecordAsync` checks `RecordRules.CheckClose` (the day not after today in Vilnius,
  `closing.date-future`; `closing.reason`, `closing-url.invalid`; `moderation.wrong-state` unless open and the bill has
  no pending automatic close) under the bill's lock and freezes the counts with `ClosingRules.Close`. Audited
  `record.closed` (moderator, reason, day, source, statement) through
  `ModerationRecorder`'s `auditAction`, a `moderation_action` row `close`. Columns `closed_reason`, `closed_decided_on`,
  `closed_source_url`; `BillRecordResponse.ClosedReason|ClosedDecidedOn|ClosedSourceUrl`,
  `ModerationBillResponse.ClosedReason`. The page (`BillPage`, `#seimas-result`) shows "Seimas projektą atmetė {data}."
  or "Iniciatoriai projektą atsiėmė {data}." (`#closed-decision`) with "Šaltinis" (`#closed-source`, `rel="external
  noopener"`) and the frozen counts "Skaičiai užfiksuoti …" (`Closed.Frozen.Ended`); no ballots. "Atšaukti uždarymą"
  (`POST …/reopen`, `ReopenRecordEndpoint`, `StatementRequest`; `RecordRules.CheckReopen`, never `vote`;
  `ClosingRules.Reopen` restores the open state; audited `record.reopened`; nobody told). Analytics and
  `MyClosedSides` keep to records with a `ClosingVoteId`; summaries take open records only (`DigestSource`). Followers
  are told by the follow kind `ClosedNotices` (Notifications; `bill_event` kind `closed`, key `FollowRules.ClosedKey`,
  the moment it closed; read through `IRecordClosureFeed`, Appeals' `RecordClosureFeed`; switch `voted`; a close undone
  before the email is dropped), outbox kind `email.follow-closed` (`FollowClosedEmail`, `FollowTemplates.Closed`, part
  `ClosedPart` "Seimas nebesvarsto:", order 25). Tests: `RecordCloseTests` (integration), `RecordCloseRuleTests` and
  `ModerationActionsTests` (unit).

**Reasons to come (design 8.11).**
- The agenda (`/darbotvarke`, where the menu item "Projektai" leads) and the front page's "Artimiausiu metu Seime" come from one public,
  cacheable answer that holds nothing about the caller, and show both sides for every bill (none for a bill nobody took part in, owner 2026-12-28); the answer also names, per bill, the organisations with a public statement (as on the bill's page, never
  counted), and its place in the day's agenda (`AgendaItemResponse.Place`). The answer's days are by activity
  (`AgendaRules.WithinDay`); `/darbotvarke?rikiuoti=seimo` reorders them on the page by place (`AgendaRules.InAgendaOrder`,
  `#sort`, `AgendaPaging.AgendaBySeimas` keeps the order in "Rodyti daugiau"; owner 2026-12-04). A bill on several days'
  agendas is on each (`PlannedAgenda.Days`, `PlannedDaysTests`; its planned date elsewhere is the first, except in a before-vote summary: `IPlannedAgenda.DaysForBillsAsync`, `DigestRules.DayOf`), and each day
  links its own document (`AgendaDayResponse.SourceUrl` from `IPlannedAgenda.DayDocumentsAsync`, `#day-…-source` in
  `TimelineDate`; `AgendaEntryTests.A_bill_on_two_days_agendas_*`). Tests:
  `AgendaRulesTests.The_seimas_order_*`, `AgendaTests.The_agenda_page_offers_the_seimas_order_*`. The front page (design 8.7, reworked 2026-11-15) is that agenda as a
  timeline of sitting days: a visitor first gets "Kaip tai veikia" (the same texts as `/metodika#how-it-works`) and
  links to register or sign in, never a form; a member gets "Jūsų projektai" (the bills they follow, and only those: owner,
  2026-11-17, "followed only"; a side alone shows in its row) and their marks in the rows, islands filled
  in the browser from `GET /me/bills` (one request, never prerendered; it also says whether the caller gave the positions
  consent), so the HTML is the same for every member. The timeline is on a `.sheet` (design 8.16); the page has no
  "Organizacijos" block and the introduction no paragraph on following (owner, 2026-11-16: the footer links to
  organisations, the account page registers one, "Sekti" says what it sends), and no row of links under the agenda (owner,
  2026-11-19: the footer repeats the menu's sections); the visitor's head (owner, 2026-11-17) is the
  headline (the lead sentence as `h1`; the title stays "Lietuva 2.0") and the trial note under it with the invented-data
  notice's edges, the turning logo centred to their right from 54rem (across the invented-data notice too, which on this
  page is the head's first row, not the layout's), beside the headline on a phone. "Kas yra riba?" is one hint beside the note under the timeline, as on `/darbotvarke`. A coming bill with an open record offers "Prašau balsuoti" with "už" and "prieš" in its row (owner,
  2026-11-15), on the front page and `/darbotvarke` alike (one `TimelineItem`, owner 2026-11-19): a visitor's are
  `LandingPath.SignInLink` links to the bill's page; a member's row is one island (`MyAgendaItem`: the mark, then the side
  column; it stands after the main column and the row's grid puts the mark under it, lt2.css "A member's row"; "Sekate" is
  `.mine-tag`, `#home-follows-{place}`, at the end of the tags' line; the side in words, `#home-mine-{place}`, only with `Sideless`, a row without buttons), whose side
  column (`MyAgendaSide`, disabled before it starts) takes, changes (the pressed button, pressed again, withdraws) the side with the bill page's
  request, asks the first-time consent in the shared `<PositionConsentDialog>` (also in `SidePicker`), then
  shows the bill's live numbers from `GET /bills/{n}/record`; the other islands follow through `MyAgendaState.Changed`.
  The island is keyed by the row's place (`@key`), so a day grown in place keeps each on its row and starts the rows
  added. A voted row's island holds the whole side column on a bill nobody took part in yet (the Seimas's result as the
  client's `SeimasResult`, which the server's `VotedItemResult` also renders, with the majority counted on the server).
  A planned row on the day the Seimas voted on the bill's stage (owner, 2026-12-01) shows that result too: `AgendaItemResponse.Seimas` (`AgendaSeimasResponse`: vote, consensus, has-result, totals; left out when
  null), filled by `AgendaReads` with one `IParliamentQueries.StageResultsOfAsync` for every row's bill (through
  `vote_bill`, so a group vote is on each of its bills; the latest of a bill's day by `DayStageResultRules.LatestOfEachDay`,
  pure, `DayStageResultRulesTests`), and the row's `Stage` becomes the voted one (`DayStageResult.Stage`); a row whose day has no result, a committee day's row and `/projektai`'s (`BillListItemResponse.Seimas`) carry the bill's latest one with its
  stage (`LatestSeimas`, `Stage`; `SeimasResults`; owner, 2026-12-29), labelled "Seimas · {stage}"; under "Baigti" a rejected or withdrawn bill's end (`BillListItemResponse.End`, `TimelineItem.End`,
  `#ended-{number}`) stands above it, and `BillListRules.OrderClosed` orders the view by that day; `TimelineItem` renders it as
  `VotedItemResult` for a visitor and a closed row, and for a member's open row passes `SeimasConsensus`,
  `SeimasHasResult`, `SeimasTotals`, `SeimasMajority`, `SeimasStage` to `MyAgendaItem`, which hands `SeimasResult` to `MyAgendaSide` as
  its `Above` (inside its side column, so the consent still spans the row). Test:
  `AgendaTests.A_planned_row_shows_the_seimas_result_voted_on_its_own_day_and_a_group_vote_on_each_bill_of_the_group`. A first side follows the bill and the mark's "Sekate" lights up; no status line
  says so (owner, 2026-11-19: "Dabar sekate šį projektą." gone, `Agenda.Followed` removed). The mark (`MyAgendaMark`) also
  says what is new on a followed bill (`NewsLine`, `#home-new-{place}`, a link to the bill; design 8.11.8, owner
  2026-11-19: "the same like start page"), from the same `/me/bills` answer. "Jūsų projektai" has no share line (owner,
  2026-11-19: `Mine.Share`, its `CopyLink` and `MyAgendaState.InvitationAsync` removed; the bill page's `ShareLine` stays). A row has no link but the title (owner, 2026-11-19:
  "minimise non-essential texts").
  The figures are one component (`Lt2.Web.Client/Agenda/RecordFigures`, with `SplitBar` in `Lt2.Web.Client/Components`),
  rendered by the server and by the island; with a side and a copy that says zero, the island reads the live numbers once on
  start. One line, "**6 800** už · **4 280** prieš · 4 argumentai" (the arguments only in the bills' list,
  `AgendaRecordResponse.Arguments`), and the bar; while nobody took a side only the arguments, or nothing without them, with "Dalyviai" before it in every row
  (owner, 2026-12-28, 2026-12-30; no participants, threshold or summary in a row, and no organisations). Where the parts stand is lt2.css alone
  ("A row with sides to take": the row is known by its `.tl-ask`, the blocks by `tl-block--seimas` and `tl-block--members`; the side column's box is
  `display: contents` there). The bill's page (`ThresholdLine`) says "Projektas jau buvo
  suvestinėje Seimo nariams – balsuoti prašo {n} …" (`Threshold.Summarised.*`, `Threshold.SummarisedClosed.*`) when
  `EnteredSummaries` and the participants are under the threshold. Tests over HTTP: `DigestTests`, `MpSendingTests` (the page's line after
  the threshold is raised). The server keeps the front page's agenda in memory for 60 s (`FrontPageAgenda`; a test removes
  `FrontPageAgenda.CacheKey` instead of waiting). A side taken, changed or withdrawn marks the copy out of date
  (`FrontPageFreshness`, marked by `TakingSides` for every API client): the first request once the copy is 2 s old reads
  the agenda again; other changes wait for the minute. The agenda page reads the same copy (`ServerAgendaApi`; a side marks
  it out of date there too, `FrontPageFreshnessTests`); the bill's page and `GET /api/v1/agenda` read afresh. A visitor's
  HTML of either page is kept 10 s on top (design 9.5, `VisitorCache`), not when built from a copy already marked out of date.
  **The lists' lengths (owner, 2026-11-18, real-sized parliament).** `AgendaReads` orders each day by
  `Lt2.Web.Client/Agenda/AgendaRules` (pure, `AgendaRulesTests`): activity (`BillRecordState.Activity`, which the Appeals
  module counts by `BillListRules.Activity`: participants + published arguments + followers; 0 for a hidden record), then
  voted that day (`AgendaItemResponse.Seimas` set), then the place in the day's agenda (`PlannedDate.Position` from
  `planned_item.position`, written by `AgendaEntries.SaveAsync` as the line's number, by `ParliamentImporter.ApplyApprovedDayAsync`
  from `agenda_item.position` with the sittings by time; a moderator's row takes its other
  row's, `PlannedAgenda.PositionOf`; none last), then stage (adoption, consideration, presentation; the parser reads a
  combined stage as its furthest, `AgendaParser.StageOf`), then number (owner, 2026-12-01;
  `AgendaTests.Bills_of_equal_activity_go_voted_that_day_first_then_by_their_place_in_the_days_agenda`); the votes by Vilnius day, newest first, each
  day the same way. `AgendaRules.Day` cuts a day: the front page (`Home.razor`) shows `FrontDays` (2) planned and voted
  days of `FrontPerDay` (5), on two sheets (owner, 2026-11-21): `section#home-coming` (h2 `#h-home-coming`, "Visa
  darbotvarkė" `a#home-agenda-all` beside it) and `section#home-recent` (h2 `#h-home-recent` "Paskutiniai balsavimai",
  "Ankstesni balsavimai →" `a#home-votes-older` beside it; `#home-no-recent` under it when none), each heading row a
  sticky `div.row.list-head` (design 8.16.5), both in `div#home-lists.lists`, which has `lists--two` (two
  columns over 54rem, CSS only) when both lists have a day (owner, 2026-12-29); and `/darbotvarke` `PagePerDay` (10), and only those (owner, 2026-11-18: the hidden rows are
  not in the HTML). A day grows by the shared `<ShowMore>` (owner, 2026-11-19, design 8.16.4; "Rodyti likusius" and
  `Agenda.ShowRest` gone): one day is `PlannedDay` / `VotedDay` (`Lt2.Web/Components/Agenda`, used by both pages), whose
  line `#{day}-more` (status `#{day}-shown`, "Rodoma N iš M") stands under a day with more rows than its first page
  (`AgendaRules.Paged`) and links to `AgendaPaging.MorePlanned` / `MoreVoted`: the same page with the day grown by
  `AgendaRules.MorePerDay` (50, `ListPaging.RowStep`; `NextAsked`), `?diena=2026-11-24:60` / `?balsuota=2026-11-17:60` (pages `AgendaPaging.Agenda`,
  blocks `#day-…`/`#voted-day-…`, and `AgendaPaging.Front`, `#home-day-…`/`#home-voted-…`; the parameter repeats for every
  day grown, `AgendaPaging.Grown` carrying on only days shown beyond their first rows). `AgendaPaging.Read` takes
  `day:N` only (a bare day, a word, a number ≤ 0 dropped); `AgendaRules.ShownOf` ignores a number not above the first
  rows and caps at the day (and `MaxAsked`). N is `AgendaDayView.Shown`; M is the head's count (`Count`); the last page has the status and no link. Enhanced navigation swaps it in
  with script. `/darbotvarke` has two sheets, `#agenda-coming` (heading row `#h-coming` "Seimo posėdžiai") and `#agenda-committees`
  (`#h-committee-days` "Komitetų posėdžiai"), each `div.row.list-head` sticking at the top (owner, 2026-12-04: the
  reader sees whose sittings a day holds). Neither page has a note, a hint or `#not-a-poll` under its lists, and the rows show one
  number a side (`RecordFigures`; owner, 2026-11-21). The
  rows are `TimelineItem` and `VotedItem` with `Member` as on the front page (owner, 2026-11-19: the same rows;
  `AgendaPage` renders them through `AuthorizeView`, carries `<NeedsScript />` for a member, and has no "Jūsų projektai"),
  heads `TimelineDate` (date in words, weekday, count via `AgendaWords`).
  The agenda answer is still built and cached whole (the order needs every row's activity); only the rendering is cut.
  Each row's island asks `/me/bills` about its own bill only (no list of the page's bills in its parameters):
  `MyAgendaState` gathers the numbers asked in the same turn into one request (split into requests of
  `MyBillsQuery.MaxNumbers`, sent side by side) and keeps each bill's answer for the page, so the rows "Rodyti daugiau" adds
  ask only about theirs; "Jūsų projektai" (`MyAgendaPanel`,
  `MyAgendaState.PanelAsync`) lists the followed bills of the whole agenda and last week from `GET /me/follows`
  (`OnTheAgenda`) and asks `/me/bills` about those the rows did not ask about, 30 a request (`Requests`); its `h2#h-my-agenda` is in a sticky
  `div.row.list-head` in both of its sheets (`#my-agenda`, `#my-agenda-failed`; design 8.16.5).
  **The greeting and the new member's start (design 8.28.3).** `MyStart` (`Lt2.Web.Client/Agenda`, an island) renders the
  member's `h1#home-title`: "Sveiki" as served and before the island runs, then "Sveiki prisijungę" with the start
  (`#home-start`: the full steps `.intro-steps.starter__full`, the short `.starter__short` under 54rem, "Kaip tai veikia →" to
  `/metodika#how-it-works`) while `MyAgendaState.ShowsStart` (positions consent never given or withdrawn, one to an older text counting as given; not the MP's own account; from
  the rows' `/me/bills` answer, or `GET /me` through `MyAccountState` when the agenda is empty), else "Sveiki sugrįžę". It
  follows `MyAgendaState.Changed`, so a first side takes it away without a reload. Step 4 is the same text as "Kaip tai
  veikia" (`HowItWorks.4.*` in `AppealUi`, which `HowItWorks.razor` reads for its fourth step); the steps name the controls
  by their own texts (`Agenda.Ask`, `Agenda.For`, `Agenda.Against`, `Reasons.EndorseName`). `MyAgendaPanel` is left out while
  the start shows and nothing followed is on the agenda. After the first "Išsaugoti" (8.28.5) the front page's address carries
  `#profilis-issaugotas` (`AccountScreens.ProfileSavedHome`): `MyStart` says "Profilis išsaugotas." once in a status region and
  takes the mark out of the address (`history.replaceState`). Tests: unit `MyStartTests`; E2E `StartPageTests`.
  **How a vote went (design 8.18, "The majority"; the owner asked for "Priimta", open in 12-open).** `<VoteMajorityTag>`
  (`Components/Parliament`) counts `AnalyticsRules.SeimasMajority` from the ballot totals (`VoteMajorityTag.Of`) and the
  client's `<MajorityTag>` draws it as
  `span.tag.tag--outcome` with `data-majority` (`for` filled, `against` `tag--outline`, `none` also `tag--dashed`;
  `UiText` `Majority.*`: "Dauguma už", "Dauguma prieš", "Nėra daugumos"), the consensus as "Pritarta bendru
  sutarimu", nothing without numbers; used by `VotedItemResult` (front page, agenda and the shared `VoteTimeline` on
  `/seimas/balsavimai` and the bill page), the bill's closing vote and `VotePage`; `<MajorityHint>` ("Kas yra balsavusiųjų dauguma?") stands once
  beside the history of votes, on the vote's page and on the bill's page; the agenda's lists carry none (owner, 2026-11-21).
  "Projektai" (`/projektai`; `/kreipimaisi` redirects there) lists active bills, sorted by activity (participants
  plus published arguments plus followers: `BillListRules.Activity`, the one definition of a bill's activity, which also
  orders a day's agenda, the front page and "Projektai be aprašymo"; owner, 2026-11-25: followers count, a bill without a
  record too, and no row shows their number; the default), planned date or the latest activity (owner, 2026-11-17: the page offers these
  three, `rikiuoti` = `aktyvumas`, `data`, `naujausia`; another value falls back to the default; the API's `sort` has
  `activity`, `participants`, `arguments`, `planned`, `latest`; "Baigti" has `sprendimas`, the default, and `aktyvumas`, the API's `decided` and
  `activity`: `BillSorts.OfClosed`, `BillListRules.OrderClosed`; owner, 2026-12-29), with a search (`IBillCards.SearchAsync`, design 8.12.5: the one search of every list of bills, over `appeals.bill_card`,
  read only; the first `SearchText.MaxWords` (8) words, one ANDed clause each with its queries as parameters, so the three GIN
  indexes serve it as bitmap scans; the votes' and the statistics' lists ask it too and filter by the numbers it returns) and the box "Planuojami per 14 dienų"
  (`input#planned-only` in the search form above "Rodyti", applied with it; owner 2026-11-21) and, for a member, "Mano" in the switch
  (`#interest-mine`, `mano=taip`, API `mine=true`: `AppealsReads.AppealsAsync` reads the follows through the scoped
  `FollowsOfRequest` (bills, MPs, organisations; refused with 401 for a visitor, 403 for a non-member) and
  `BillListReads` narrows by them as by the committee filters; the page is server-rendered for the member, the one exception
  to the same served page, and the API answer skips `PublicJson`, so no ETag and no-store; `BillListMineTests`; owner
  2026-12-04). The same "Mano" is on the votes' lists (`VoteListFilterTests`, with "Komitetas" via
  `ICommitteeReads.LedByAsync`), `/projektai/pasiulymai` (with "Komitetas"; `ProposalReads.BillsAsync`; owner, 2026-12-29), `/darbotvarke` (the page narrows the agenda answer by `IFollowsApi.GetMineAsync`), and as the box "Tik mano" on
  `/seimo-nariai` (`MpFilter.Slugs`) and `/organizacijos` (`OrganisationReads.ListAsync`; `ListMineTests`); the statistics' closed
  bills take `committee=` (`AnalyticsBillQuery.Committee`, `komitetas`). The search form is `data-enhance`, as every list's GET filter form, so applying keeps the reader's place
  (owner 2026-12-04); each row has the figures of the agenda's rows (`RecordFigures`; nothing under the list: no note, hint or `#not-a-poll`, owner
  2026-11-21; `p#found` is visually hidden while the switch says the number), and in
  the latest-activity order "Paskutinė veikla {yyyy-MM-dd HH:mm}". The last activity is one time per bill,
  `appeals.bill_record.last_activity_at`, set by `RecordActivity` (Appeals) in the same transaction as a side taken, changed or
  withdrawn, an argument published, a comment written, an organisation's statement or an MP's response made public or
  changed; never who acted. The page shows 20 and grows in place by `?rodyti=` (`Lt2.Web.Client/Appeals/BillListPaging`:
  +50, up to 200, then "Tolesni projektai" `?nuo=`); the API's
  `limit` (`BillListLimits`, 20, 1–200). The list is composed in memory (`AppealsService.ListAsync`): the bills are the
  Parliament module's, the activity the Appeals module's; every order's keys are read for all active bills the search keeps,
  and only the requested page becomes rows. With a search, or "Mano" with another filter (never "Mano" or "Aktualūs" alone; owner, 2026-12-29), the answer's `OtherTotal` is the same search's count in the
  other tab with only the filters `AppealList.OtherLink` carries (`BillListQuery.OtherOnly`: the committee and "Mano";
  no planned or committee-day box), which `AppealList` shows as "Rasta tarp baigtų svarstyti projektų" / "Rasta tarp svarstomų projektų". An MP's votes (`/p/{slug}/balsavimai`, `VoteList.OfMp`, design 7.3) are by day,
  filtered by `?q=`, `?kas=`, `?balsas=` ("Pagal balsą", a `SortBox` with counts) and `?iki=`, 50 then +50 by `?rodyti=` (rows
  `#vote-{n}`), at most 300, then "Ankstesni balsavimai" by `?iki=`; `GET /mps/{slug}/votes` takes `q`, `kind`, `choice`,
  `until`, `limit` (`MpVoteLimits`) and answers `Total` and `Counts`, counted in the database (`ParliamentQueries.MpVotesAsync`). Every "show more" is `<ShowMore>` (design 8.16.4, below); a press adds 50 rows or 20 texts (`ListPaging`,
  `ListPagingTests`). Every moderators' list keeps its hundred
  and carries its total (`ModerationQueueResponse.RecordsTotal` etc.); `<QueueCut>` says "Rodoma 100 iš N".
- Following a bill, an MP, an organisation or a member is private: who follows is shown to nobody (the followed party and
  staff included), never combined with sides or invitations (the person's own `/me/bills` gives them both), in the export,
  deleted with the account; there is no limit on how much a person follows (owner, 2026-11-15: `Follows:MaxPerAccount` and
  `follow.limit` are gone). Emails (planned, voted; each switchable on the account page) go once per event to those who
  followed before it, and a planned date only to those who followed before the site first had it (`PlannedDate.Since`, the
  bill's earliest row with that date; `FollowRules.IsPlannedRecipient`), so a first follower is not told of a date already on
  the page; nothing older than three days, nothing about the person's side, the bill's counts or other people.
- **Finished followed bills (design 8.11.2, owner 2026-12-05).** `FollowedBillResponse.Finished`
  (`FollowedBillEndResponse(Reason, Day)`, reasons `ClosingReasons`) is composed in `FollowReads.MineAsync` from
  `IAppealsModule.BillEndsAsync` (`BillRecords.EndsAsync`: final votes, then rejections still to apply, in two queries; the
  pure rule `RecordRules.EndOf`, `RecordRuleTests.A_bill_ends_by_*`). `FollowList` splits the bills into "Projektai" and
  "Seimas baigė svarstyti" (`h4#follows-finished`, `AccountScreens.FinishedFollows`, `#follows-unfollow-finished` "Nebesekti
  visų baigtų (n)", `#follows-finished-bills`); the button is `DELETE /me/follows/finished-bills` (`FollowRoutes.FinishedBills`,
  `IFollowsApi.UnfollowFinishedBillsAsync`, the endpoint's own `UnfollowFinishedBillsAsync` reads the caller's follows and the
  ends when the request comes, then `IFollows.UnfollowBillsAsync`). "Jūsų projektai": `MyBillRow` tags a finished bill
  (`#my-agenda-end-{n}`, `Mine.End.*`), `MyAgendaPanel` adds `#my-agenda-unfollow-{n}` on every row, a toggle
  ("Nebesekti"/"Sekti", `aria-pressed`) whose unfollowed row `MyAgendaState.KeepUnfollowed` keeps in place until the page is
  read again (then `MyAgendaState.UnfollowedAsync`; owner, 2026-12-05; test
  `MyAgendaTests.An_unfollowed_row_stays_in_its_place_until_the_page_is_read_again`). Emails: `FollowTemplates`
  adds `Follow.Finished` to `Voted` at the adoption stage and to `Closed`, `Gathered.Finished` at the end of `VotedPart` (with
  an adoption vote) and `ClosedPart`. Tests: `FollowTests.A_member_sees_which_followed_bills_are_finished_and_unfollows_them_all_at_once`,
  `FollowTemplateTests.Only_the_final_votes_email_links_to_unfollowing_finished_bills`.
- **Follower numbers (design 8.11.2, owner 2026-11-16, built with the profiles).** "Sekėjai: n", exact from 1, is shown only
  on the thing's own page: the bill's page beside "Sekti" (`GET /bills/{number}/followers`), the MP's profile and the
  organisation's profile (`followers` in their answers) and a member's page; never in list rows, a member's card or beside
  texts; no MP, member or organisation is sorted, ranked or added up by it; bills are the exception (owner, 2026-11-25):
  a bill's followers count into its activity (`BillListRules.Activity`), which orders `/projektai`, the agenda's days, the
  front page and the moderators' "Projektai be aprašymo" (the one list of bills that shows the number); nothing at zero (`FollowerLine`, inside `FollowButton` (`Followers`) so the person's own "Sekti" moves it at once). Counted from `notify.follow` when the answer is made, through `IFollowerCounts` (SharedKernel,
  Notifications): a number only. The last three points are the designer's proposals awaiting the owner.
- **One compact follow line (owner, 2026-11-17)** under the title of a bill, an MP, an organisation and a member: the page's
  tags in `.follow-line__what`, then in `.follow-line__do` `FollowButton`: "Sekti" (a visitor's a sign-in link back), "Sekėjai: n", and one hint
  "Kas yra sekimas?" (`Follow.Hint`); the button and the account list's "Nebesekti" are `.btn--compact` (owner, 2026-11-18) whose answer is the kind's `Follow.What.*` (a visitor's `Follow.SignIn.*`) and
  `Follow.Private` (nobody sees who follows; what the number is), "Plačiau" to `/metodika#following`. `FollowerLine` keeps its
  own "Kas yra sekėjai?" only where it stands without the button (`WithHint`: a closed organisation, the member's own page).
  The button reads only whether the person follows its one thing, `GET /me/follows/{kind}/{key}` (`IFollowsApi.GetFollowingAsync`,
  `IFollows.IsFollowingAsync`, kinds `FollowKinds` in `FollowCodes.cs`), while the server prerenders (kept by `[PersistentState]`);
  on the bill's page, after a side taken, it asks nothing of its own: the person's own answer (`GET /record/mine`,
  `MyBillRecordResponse.Following`, composed in `AppealsReads.MineAsync`), which `MyBillState` reads once for the page's
  islands after the change, says whether the first side followed the bill. After a side the page's islands make the write
  and two reads (the record, the person's own answer); `RecordReasons` rebuilds a column that shows only its first page from
  the record and reads a pinned argument on its own only when the pages read lack it; `OrganisationPositions` reads only the
  public statements (`SideRequestsTests`). Test: `FollowTests.A_member_asks_whether_they_follow_one_thing_and_hears_only_of_their_own`.
- "Seimo narių atsakymai" (design 8.20.1, the fourth switch `responses`), in the person's rhythm (design 8.24): one part per
  followed bill listing the MPs whose response became public or changed stance (`appeals.mp_response.announced_at`,
  `ResponseRules.Announces`; a changed explanation with the same stance is no event) and are still public, with name,
  faction and stance and the link to `#responses`, never the explanation. Read through `IMpResponseFeed` (Appeals); each
  person is told only about answers from after they followed (`FollowRules.ResponsesFor`), and the MP's own account and
  office members never about their own MP (`IMpLinks.SpeaksForAsync`). Recorded in `bill_event` kind `response`, one per
  answer (key: `FollowRules.ResponseKey`, the person number and the moment), with the three-day rule of votes.
- **How often emails come (design 8.24, the designer's proposals in section 12 await the owner).** A member chooses "Iš karto"
  (the default), "Kartą per dieną" or "Kartą per savaitę ir artėjant balsavimui" (`notice_setting.frequency`,
  `GET|PUT /me/notices/frequency`, the island `EmailRhythm` on the screen `/paskyra/pranesimai`, its own part
  `#email-frequency` after the switches; audited `notices.frequency-changed` without the choice). One place decides and sends:
  `Rhythm/NoticeDelivery` (Notifications) makes, each run, the run's emails, the "planned" dates that cannot wait, the daily
  email from `Follows:ResponsesAt` ("Rytinių laiškų laikas", 08:00) and Monday's, and gathers everything for one person into
  one email per run (`GatheredNoticesEmail`; one thing alone keeps its own email). A "planned" email says whether the bill was
  put on the agenda or its date moved (`FollowPlannedEmail.MovedFrom`, from the bill's earlier `planned` rows by
  `FollowRules.PlannedMovedFrom`; the gathered part's two headings, `FollowTemplates.PlannedPart`). The rules are `RhythmRules` (pure); going
  back to the choice just left within 15 minutes undoes the change (`RhythmRules.UndoWindow`). A daily or weekly email is made
  once per period (`notify.rhythm_pass`). `bill_event` rows older than 30 days go with the daily outbox clean-up
  (`IFollows.PurgeEventsAsync`, `FollowRules.EventRetention`; the designer's proposal). Comments are read up to two minutes
  before the run (`FollowRules.CommentsWindow`). An
  event belongs to the choice the person had when the job first saw it. A member email kind joins by declaring itself: an
  `IMemberNoticeKind` (record, then take per pass and mark its events) and its email with its part (`AddNotice`). The kinds: planned,
  voted, statements, MPs' answers, followed members (`MemberNotices`, switch `members`) and comments under one's arguments
  (`CommentNotices`, switch `comments`), what became of supported proposals (`ProposalNotices`, switch `proposals`), new proposals
  (`NewProposalNotices`, switch `new_proposals`), registered bills with a followed tag (`TagBillNotices`, switch `tag_new`, off at first); codes, account and moderation
  notices, feedback and MP mail never go through it.
- **Phone notifications (design 8.34; owner 2026-12-27: a site for the home screen, not an app).** `Lt2.Notifications/Push`:
  `PushRules` (pure: hosts, hours, freshness, retries), `WebPush` (RFC 8291 encryption, RFC 8292 signature; no package),
  `PushNotes` (the texts, `Push.*` in `EmailTemplates.resx`), `PushService` (devices), `PushDispatcher` (sending, run by
  `PushDispatchLoop` in the worker, not Hangfire). `NoticeDelivery` makes them in the follow job as `Pass.Phone`; an event is marked
  `bill_event.pushed_at`, and a kind joins by naming its phone switch (`FollowNoticeKind.Switch`, a `NoticeSwitch` with the email's choice and the phone's; every
  kind does, and needs words in `PushNotes`; `notice_setting.phone_*`, `NoticeSettingsRequest.Phone`, the table in `NoticeChoices.razor`, `#phone-notice-*`, there while `PhoneNotices` tells the page a device is on (`OnSomewhere`); a request names only what changes, null stays, `IFollows.ChangeNoticesAsync`); one that puts several events into
  one notice makes it per device (`NoticePass.ReadersOf`, `DueNotice.DeviceId`). `push_message.kinds` and `about_members` let `ForgetKindAsync` and `ForgetAboutMemberAsync` take a waiting one back. `PushDispatcher.TryAsync` looks at the device, the account and
  the hour before each send. `GET /me/phone-notices`,
  `PUT|DELETE /me/phone-notices/devices` (`IPhoneNoticesApi`), `PhoneNotices` on "Pranešimai", the browser's
  side in `PhoneBrowser` and `js/lt2-push.js`; `wwwroot/push-worker.js`, `manifest.webmanifest`. A browser's new address comes from the worker's
  `pushsubscriptionchange` (`PhoneDeviceRequest.Replaces`, the old device's id; not the person's any more: nothing changes; it stays in `PushDevice.EarlierIds`, by which `RemoveAsync` finds the device too);
  adding, renewing, removing and the account's deletion take the person's lock (`PushService.PersonLock`), and renewing then the delivery lock (`OutboxWriter.DeliveryLockSql`), as whatever takes waiting ones back does; its three own API paths are pinned by `PushScriptTests`. Every way of signing out in the
  browser calls `PhoneBrowser.DisableAsync` (or `lt2-account.js` for the menu's form). Tests: `PushTests` (with the RFC's own
  example), `PhoneNoticesTests` (unit), `PushScriptTests` (architecture), `PhoneNoticeTests` (integration, with stand-in push services).
- **Installing the site on a phone (design 8.34.3; owner, 2026-12-31).** `js/lt2-install.js` shows what the server renders hidden for a member:
  `[data-install-item]` (`#nav-install` in `AccountMenu`), `Components/Layout/InstallOffer.razor` (`#install-offer`, in the layout;
  `FollowButton` after a bill's "Sekti" and `SideButtons` after a side is taken call `InstallOffers.OfferInstallAsync` with the `PageScope.Number` of the press, so a late answer offers nothing on the next page), `InstallPart` (`#install-part`, the end
  of `Hello`) and `InstallSteps.razor` (`dialog#install-steps`, in the layout). It keeps the browser's `beforeinstallprompt` until a press opens it, else shows the steps; `[data-install-for="apple|android"]` picks the texts. Tests: `FollowerLineTests` (unit), `BrowserStorageTests`
  (architecture), `NavigationTests` (integration), `InstallOfferTests` (E2E, with an invented install event).
- **The stop link (design 8.24.1, owner 2026-11-17; what one press stops is the designer's proposal awaiting the owner).**
  Every email of the rhythm carries `List-Unsubscribe` (`/api/v1/notices/{token}/stop`) with `List-Unsubscribe-Post`
  (`EmailLayout.StopHeaders`) and, in the footer (owner, 2026-11-17), "Keisti laiškų dažnį" to `AccountScreens.EmailRhythm`
  (`/paskyra/pranesimai#email-frequency`, the payloads' `AccountPath`) "arba atsisakyti laiškų" to `/laiskai/nebegauti/{token}`
  (`EmailLayout.BuildNotice`); paths in `MemberMailLinks` (SharedKernel) and `NoticeStopRoutes` (contracts). The token is one
  per account, `MailKeys.MemberStopToken` (the mail key, account id, generation 0), its hash in `notify.member_mail_token`
  (withheld, deleted with the account, not exported), made by `NoticeDelivery` with the first email; the clear token travels
  in the payload's `StopToken` (`DueNotice.Write` takes a `NoticeAddress`). One press (`IFollows.StopByLinkAsync`) turns every
  email switch off, the follows stay; every write of `notify.notice_setting` (the switches, the rhythm, the stop link) is under
  the person's advisory lock, so presses at once make one row (`FollowTests.Two_saves_of_the_switches_at_once_both_succeed_and_make_one_row`,
  `MemberStopLinkTests.Presses_of_the_link_at_once_all_succeed_and_make_one_row_with_every_switch_off`); audited `notices.stopped-by-link` with the account as target and no actor or detail.
  The page `NoticeStopPage` (server-rendered, no script, GET changes nothing) and `NoticeStopEndpoint` (mapped outside the API
  group's filter, on `TermsExemptions.Routes`) answer the same for any token; limited under `RateLimitPolicies.MpMail` and
  the per-token limiter; no confirmation email.
- Taking a side follows the bill (design 8.11.2, owner 2026-11-15): a member's first side on a bill (no side before)
  follows it in the same request, composed by the host (`Lt2.Web/Services/TakingSides`: the Appeals module saves the
  side, then `IFollows.FollowBillAsync`), on the bill's page and in a front-page row alike. The side is never refused or
  undone because the follow failed. Changing a side adds nothing, withdrawing it keeps the follow, "Nebesekti" keeps the
  side; sides from before were not backfilled. The follow row holds nothing about the side.
- **What is new on a followed bill (design 8.11.8, owner 2026-11-17, 2027-01-01).** A bill's follow keeps `last_seen_at` (from the
  follow's own time; goes with the follow and the account, in the export). The bill page's island `WhatsNew` (above the texts, nothing in the served HTML) sends one write once interactive,
  `POST /me/bills/{number}/seen` (`MyBillsReads.SeenAsync`, `own-read` limit): it answers the new texts by id, keeps the visit's moment only when there are none
  (`FollowRules.Seen`, `NewSince`), and lists in `Watch` the texts, also of a bill not followed, whose bubbles `SeenWatch` watches (8.35.4, below). What is new is
  Appeals' `NewsRules` through `IBillNews` (SharedKernel): shown texts made public or changed after the moment and not in the reader's `SeenTexts` as they are now, never hidden
  ones, never the member's own (their organisations' and their MP's included). `NewMark` shows "Neskaityta" (inside the islands,
  and as its own island on each server-rendered response); "Rodyti tik neskaitytus" (a plain checkbox) leaves only new texts and
  those with new comments, their discussions open, the responses hidden by the stylesheet from `NewMark`'s `.new-out`
  marker. "Jūsų projektai" and the follow list show the counts (`BillNewsCountsResponse`, `NewsLine` with `NumberForms`:
  "3 neskaityti argumentai · 5 neskaityti komentarai"), one read per list.
- Taking, changing or withdrawing a side, following and unfollowing (bills, MPs, organisations), "Man svarbu", "Prašau aprašymo", changing
  the display name and the similar arguments asked before writing one (`FindSimilarReasonsEndpoint`) share one per-account request
  limit, `RateLimits:Participation` (60 a minute): a guard against a runaway script, not a rule. Writing, editing and withdrawing
  an argument share `RateLimits:WriteReason` (20 an hour).
- Links in emails: a message carries the site path, and the template makes it a full address with
  `SiteLinks.Absolute` from `Site:Address` (design 5.6). That is deployment configuration, never a runtime setting.
- "Dalintis" under the title of a page about one thing (owner, 2026-12-29 and 2026-12-30; which pages: design 8.11.5):
  `Components/Layout/ShareButton.razor` (`#share`, server-rendered, for everyone; in `.follow-line__do`, or `.share-line` on a page without
  that line) with `js/lt2-share.js`: `navigator.share` on a touch screen, else the clipboard, else the address shown. It shares
  `data-share`, the thing's plain path, never the address bar's; in a signed-in session `data-share-code` names `/me/invitation`, which the
  script asks at the press to put `#kodas=…` after the path (the plain path when it has no usable code or is late). Presses are numbered (`lt2Share.begin`, shared with "Pakviesti kitus"): only the last
  one copies or opens the sheet, and `lt2Share.drop` ends a promised copy whose link never came. `VisitorIslandTests`, `LinkPreviewTests` (what is shared is what the
  preview shows), `ShareButtonTests` (E2E).
- "Dalintis" of a list (owner, 2027-01-02): `ShareButton` in `PageHeading`'s content (an MP's votes: in `.page-head`). Each page makes one `ListPreview`
  (`Lt2.Web/Previews`: the address, name, choices and call; `Shared` in `AppealList`, `ProposalList`, `AgendaPage`; `ListPartWords.Shared` for both lists of votes) and gives it to
  `<LinkPreview List>` and the button, so what is shared is what the preview shows. A new filter goes into it too. `ListPreviewImages` draws `ListCard` at `/img/lists/{words}/{signature}.png`. `LinkPreviewTests`.
- The share line, "Pakviesti kitus" (owner, 2026-11-17: "Facebook only shows the 'Prisijungti' page"): the bill's own address with the
  member's code after the `#` (`LandingPath.ShareLink(code, path)`: `/seimas/XVP-0412#kodas=…`; the plain address when the
  code is off or used up, with `Share.NoLink`); the same link whichever side. The front page's "Jūsų projektai" and an
  organisation's per-bill links (`OrganisationBillLinkResponse.Link`, its own code) are made the same way.
  `js/lt2-invitation.js` (every page, before blazor.web.js) moves a `#kodas=` into session storage `lt2.invitation-code`, a `#tikslas=` into `lt2.return-path` (not on "Saugumas ir duomenys", see "Confirming one's identity"), and both out of the
  address bar (`history.replaceState`, other `#` parameters kept); the sign-in form sends the code with the
  address, `SignInFlow` sends it again with the last step and forgets it after that or a sign-in to a finished account. The old query forms
  (`?kodas=`, `?tikslas=`) are not read (owner: "we don't need old links to work").
- Sign-in links on a bill's page (side picker, follow, report; owner 2026-11-15) carry the page to come back to
  (`LandingPath.SignInLink`: `/prisijungti#tikslas=...`), so signing in and registering both end on the bill. The paths a
  sign-in may come back to are one pattern in `LandingPath`; a page with a new sign-in link is added there.
- **Link previews (design 8.22.5, owner 2026-11-17).** `Components/Layout/LinkPreview` (`<HeadContent>`: `description`, Open
  Graph, `twitter:card`) placed by each public server-rendered page with `Title`, `Description` (default `Home.Lead`),
  `Type` (`article` on a bill), `Image` (default `LinkPreviewText.Image`; the start page passes `HomeImage`, owner 2026-11-26) and `Path` (default the requested path without its query); `og:url` and `og:image` only with
  `Site:Address` (`SiteLinks.Absolute`). Text rules and the image's name are `LinkPreviewText` (pure; `Excerpt` keeps whole
  sentences up to 200 characters). The image is `wwwroot/img/link-preview.png` (1200×630, the logo with the name below it, inside the centred 630×630 square that phones crop to; made once
  in a headless browser from the logo SVG and Sofia Sans Extra Condensed); the start page's `wwwroot/img/link-preview-home.png` is the
  small logo and the name above the slogan and its subline (`Home.Slogan`, `Home.Subline`), made the same way. The texts are `Preview.*` in `PageText.resx`. A
  bill uses its description unless it is `ai`, never counts; a member's page only while public and never "Apie mane"; a
  blocked organisation none. `SecurityHeaders.IsPrivatePage` marks account, staff, sign-in, MP and one-time-link pages
  `noindex, nofollow`; `/img` is `Cross-Origin-Resource-Policy: cross-origin`. Tests: `LinkPreviewTests` (integration).
  A vote's page (owner 2026-11-26) passes `DrawnImage` and `ImageAlt` from `Previews/VotePreview` (pure: `Of`, `TitleOf`,
  `Description` with the bill's description from `FromRecord`, `Alt`, the digest `Version`) and its text; the image is
  `Previews/VotePreviewImage.Draw` (SkiaSharp with `SkiaSharp.NativeAssets.Linux.NoDependencies`, fonts
  `Previews/Fonts/*.ttf` embedded, made from the web fonts by `tools/make_preview_fonts.py`), served by
  `Previews/VotePreviewImages` at `GET|HEAD /img/votes/{id}/{version}.png` (short-circuited like the static files; drawn on
  the first request, kept in a 12 MB memory cache; an old version redirects). Seats are placed by
  `Lt2.Web.Client/Components/Hemicycle.Arrange` from the hand-copied `SeatingPlan` (design 7.3), shared with `SeatMap`;
  tests `HemicycleTests`. `SeatingPlan.Differences` (pure) feeds `Components/SeatingPlanNote` on the moderators' page
  (reads `GET /mps`, texts `Seating.*` in `AppealUi.resx`, tests `SeatingPlanNoteTests`); `.claude/skills/seimas-seating`
  refreshes the file. Texts `Preview.Vote*`. Tests: `VotePreviewTests`.
  A bill's page (owner 2026-11-27) passes its title card the same way: `Previews/BillPreview` (pure: `Of`, `TitleOf`, the
  stage line from `BillPage.LastStage`, `Alt`, `Version`; never the counts), drawn by `Previews/BillPreviewImage.Draw`, served
  by `Previews/BillPreviewImages` at `GET|HEAD /img/bills/{number}/{version}.png` (10 MB cache). The ground, band, mark,
  fonts and line cutting both images share are `Previews/PreviewDrawing`. Texts `Preview.Bill.*`. Tests: `BillPreviewTests`.
- The AI draft is only in a moderator's "write or correct the description" form, on any bill, from pasted official
  text (or, where a reader exists, the bill's documents as read): the Claude API (owner, 2026-11-13), the model the setting `Ai:DraftModel`, on only with `Ai:Provider` = `claude`
  and a key in `deploy/secrets/ai_api_key`; otherwise nothing mentions a draft. The prompt is the public file
  `src/Modules/Lt2.Appeals/Ai/description-draft.prompt.md`. Audited without text, 20 an hour per moderator; a description
  that started from a draft says "Sukurta DI · taisė žmonės" for its whole life. The worker is configured the same way
  for the summary job (compose passes `Ai__Provider` and the key to both). Pre-screening of users' texts stays
  rule-based. Tests never call the real API.
**Analytics (design 8.26, owner 2026-11-16).** "Statistika", `/statistika` (`MenuSections.Statistics`; owner 2026-11-17: in the main menu, no tab row) (`Components/Analytics/AnalyticsPage`), public and
server-rendered from `GET /api/v1/analytics` (composed in `Lt2.Web/Services/AnalyticsServices.cs`): the six figures (the members' from `IMemberCounts` in Identity, the organisations' from `IOrganisations.ActiveCountAsync`), the
Seimas's share "for" beside the members' frozen counts on closed bills, faction unity (`FactionUnityRule` in Parliament).
The closed bills are one dot plot (`#compare-plot`: rows `li.dotplot__row#bill-{nr}`, a label column with the
number and the title cut by CSS, a per-row SVG track on one shared axis) and "Rodyti lentelę" (`#compare-table`, rows `row-{nr}`,
title column) over the same bills (owner, 2026-11-19, back from the rows of 2026-11-18), with their own GET form in
`details#compare-filters-box` ("Filtrai (n)", `AnalyticsListState.Active`; open while a field is set) (`nuo`, `iki`, `q`,
`rezultatas`, `dauguma`, `rikiuoti`, `rodyti`: 10, then +50 up to 300; `AnalyticsList` in `Lt2.Web.Client/Analytics` reads the address, the API
reads `AnalyticsBillQuery`); `AnalyticsReads.Select` filters, orders and cuts the kept copy in memory; the figures and
factions follow only `metai`/`paskyros`. Tests: `AnalyticsTests` (integration, the filters over HTTP and on the page),
`ComparedBillListRuleTests`, `AnalyticsListTests`, `AnalyticsShareFormatTests` (unit).
"Kas Seime balsuoja taip, kaip prašote jūs" is the island `MyAgreement` from `GET /api/v1/me/analytics/agreement`: the caller's own sides
against the MPs' ballots, the only place MPs are ordered by a number; the server-side API client refuses it, so no page
holds it. Kept copies (owner, 2026-11-16) live only in memory (`AnalyticsCopies`): the public answer per filter and data
version, served as it is while one background refresh runs once it is an hour old; a member's comparison per account until
12 idle hours, sign-out, account deletion or consent withdrawal (`Forget`). Every rule is
`AnalyticsRules` (SharedKernel); one sample of 20 (`AnalyticsRules.SmallSample`, not a setting) below which no share is
shown, only counts and "maža imtis"; the Seimas's majority is that of those who voted, a consensus counting as "for".
Demonstration data (design 8.26.5, owner 2026-11-18; only where `Demo:Allowed`, never in tests): thirty invented closed
bills XVP-0701..0731 besides XVP-0707, their votes in the stand-in overlay (`tools/demo_closed_bills.py`, run by `tools/standin_overlay.py`; ballots of the overlay's 141 MPs, totals counted from them, XVP-0706 rejected with more than half "prieš"), their positions
from `--demo-appeal`'s own invented accounts (`DemoClosedBills`, `InventedMembers.SinceAsync`: the fixed identifiers, on
`pavyzdys.test`, with the consent in force; accounts made under an older consent text get the one in force when
`--demo-appeal` runs again, `InventedMembers.GivePositionConsentAsync`, unless they withdrew it); `--demo-sides-for ADDRESS|-`
(`DemoSides`) gives one named account with the consent in force (a real account consents itself, never by a script)
random sides on them and adds them to the frozen counts (`InventedRecord.GiveClosedSidesAsync`), the address never logged.
Integration: `DemoAppealTests`, `DemoSidesTests`.
All of it is `src/Lt2.DemoData` (the migrator's `--demo-*` commands call it): `DemoModules` registers the modules as the
worker does, reads go through their interfaces (`ParliamentFacts`: `IBillCatalogue.FinalVoteAsync` is the one final-vote rule,
`IMpDirectory` the sitting days and summary recipients), writes through their own model and rules (`InternalsVisibleTo`
from Identity, Appeals and Notifications); a record closes by `ClosingRules.Close` with `AppealReads.CountsAsync` at the
closing moment (the clock held there). No module holds a `Demo*` or `Invented*` type (`ModuleBoundaryTests`).
Invented members' activity on the trial's real data (design 8.26.5, owner 2026-11-26): `--demo-activity` (`DemoActivity`,
content in `DemoActivityBills`; refuses unless `Demo:Allowed` and `Email:Caught` and `ParliamentMaintenance.IsDataRealAsync`).
3 200 members `demo.bandymas.NNNNN@pavyzdys.test` with identifiers `0193b000-7a1a-…` (`InventedActivity.IdPrefix` is every
invented account's prefix: a record with any position, argument or comment outside it is a real account's and is left);
`InventedActivity.AddToBillAsync` writes sides, arguments with spread marks and comments on a free open record (made with
an empty description when none) or, `newRecordOnly`, a finished bill's record, then `InventedRecord.CloseAsync`;
`AggregateDaysAsync` backfills `daily_stat` through the module's own `IAppealsMaintenance.AggregateDayAsync`, day by day; `SnapshotAsync` gives the numbers at a past moment, which
`InventedDigests.WriteDryRunsAsync` stores as weekly dry runs with a dry-run delivery per sitting MP
(the recipients `IMpDirectory.SittingMpsAsync` gives with an official address), never an outbox row. The notice: Identity's `IInventedMembersNotice`
(any profile `demo.%@pavyzdys.test`, cached a minute) → `ImportsResponse.MembersInvented` → `InventedDataNotice`
(`InventedData.Parliament` wins over `Members`), text `Notice.InventedMembers`. Integration: `DemoActivityTests`.
**Organisations (design 8.14, 8.14.14).**
- A voice on a bill, not control. A signed-in member registers an organisation (`/organizacijos/nauja`; at most
  `Organisations:PerAccount`, 3, not counting closed ones), shown at once with nobody approving it, and is its first
  representative. Profile `/o/{slug}` (the address never changes), list `/organizacijos`; no menu item.
- Labels: "Nepatvirtinta", "Patvirtinta per el. pašto adresą @domenas" (a code sent to an address on the website's host
  or a name under it; never a public mail service or shared platform; only the domain is kept), "Patvirtino
  moderatorius". After a moderator withdraws a confirmation only a moderator confirms that organisation.
- Representatives come only by a one-time link (seven days, at most ten; its code shown beside it and typed on
  `/organizacijos/kvietimas`, owner 2026-11-17), working only while its maker is a representative (`AcceptInviteAsync` and
  `InviteViewAsync` answer `invite.not-found` otherwise; `RemoveRepresentativeAsync` and `LeaveAsync` delete the person's
  unused links; a visitor signs in or registers on the page itself, `SignInFlow` with the code after the "#" of `ReturnTo`); they see each other's display names and
  nobody else does, staff included, except a moderator restricting a statement's writer. Nothing ties a
  representative's own side to the organisation. The last one cannot leave, only close it; deleting that account closes it.
- One statement per organisation per bill (`for`, `against`, `remarks`; as long as `Texts:MaxLength` allows, owner 2026-11-16; an https link; with a
  side an optional goal "Organizacijos siekiamas šios pusės dalyvių skaičius: {N} · dabar: {n}"), in "Organizacijų pozicijos" after the MPs' responses and before
  the arguments, shown only with a statement or for a representative (owner, 2026-11-17: `OrganisationPositions.Shown`). Never
  counted: counts, thresholds, lists, statistics and which bills summaries hold are the same with and without them (the
  agenda and the front page name them beside a bill, never with a number); a summary names them under a bill (below).
  Edits keep public versions; frozen when the bill closes; none on a hidden record. The bill's page gives each statement
  the id `BillTextLinks.StatementElement` (`statement-{id}`), which the summaries' links use.
- Moderation after the fact: new and changed organisations and waiting, flagged, reported or unseen statements are in
  the queue; block and lift (lifting returns exactly what was shown), hide and restore a statement, publish a waiting one,
  confirm by hand, withdraw a confirmation, "Palikti"; each emailed to every representative. Report ground "Apsimeta kita
  organizacija". No automatic check of the website (owner, 2026-11-14). On the bill's page the actions are behind
  "Moderuoti" in the statement's "⋯" (`OrganisationPositions`, `#moderate-statement-{id}`; owner, 2026-12-29), and no list
  of statements stands there. Tests: `OrganisationPositionsModerationTests` (bUnit).
- **Keep out of summaries (design 8.14.9, owner 2026-11-20).** `IOrganisationModeration.KeepOutOfSummariesAsync` /
  `ReturnToSummariesAsync` (`POST /moderation/organisations/{id}/keep-out-of-summaries`, `…/return-to-summaries`,
  `StatementRequest`, statement required; `OrganisationRules.CheckKeepOut`/`CheckKeepIn`: not closed, `moderation.wrong-state`
  otherwise; a blocked one can be kept out): columns `kept_out_of_summaries_at`, `kept_out_by_user_id`, `kept_out_statement`
  on `appeals.organisation`; recorded and audited (`moderation.organisation.keep-out` / `keep-in`), answers no report; emailed
  with the notices `kept-out-of-summaries` / `back-in-summaries` (`OrganisationNotices`). On the site nothing changes. UI:
  "Neįtraukti į suvestines" / "Vėl įtraukti į suvestines" under "Kiti veiksmai" of `OrgModerationActions` (queue), beside each
  organisation of a prepared summary on `/moderavimas/suvestines`, and a section of `HiddenOrganisationsView` with the undo
  (`HiddenOrganisationsResponse.KeptOut`); the representatives' `OrganisationManage` shows a quiet note with the statement
  (`OrganisationManagementResponse.KeptOutOfSummariesAt`, `KeptOutStatement`). Tests: `OrganisationModerationTests`,
  `DigestOrganisationTests` (unit).
- A statement still waiting when its bill closes (owner, 2026-11-15) can no longer be published (error
  `statement.waiting-bill-closed`); the queue still shows it and offers only "Palikti" (`/moderation/statements/{id}/keep`:
  it stays unpublished, leaves the queue unless reported, representatives are told) and hiding.
- Bringing members (design 8.14.6): one invitation code per organisation (Identity, kind `organisation`, no account on it; the
  representatives' part of the profile shows its link, a link per bill with a statement and one number, filled in only in
  the browser); a registration with it leaves only the level on the account (the pending account holds no such code: the
  browser sends it again at completion); blocking switches it off, lifting on, closing for good, apart from an
  administrator's switch; `Registration:OrganisationCodeUses`. Following an organisation (`follow` kind `organisation`, a
  third email switch): one email when a statement first becomes public (`first_public_at`), never its text; the number of
  followers stands on the organisation's own page (`OrganisationPage.razor`, design 8.11.2), nowhere else.

**Summaries to MPs.**
- Go to every sitting MP with an official address, joined or not. Nobody chooses recipients.
- Weekly on Monday morning in sitting weeks, and the working day before a sitting with a relevant bill. At most two a
  week per MP.
- **Reviewed a day ahead, not approved (design 8.19.2, owner 2026-11-17).** A weekly or before-vote summary is prepared
  `Digest:ReviewHours` (24) before its time on the Vilnius clock (Monday 07:00 on Sunday 07:00; `DigestRules.PreparedAt`,
  `PreparationDue`): its bills (eligible, not held) and per bill and side its two most endorsed published arguments, seen by a
  moderator or not, are fixed then (`ChoiceRules.Choose`, stored in `notify.digest_choice`); every moderator and administrator
  is emailed (`email.digest-review`, `DigestReviewTemplate`, addresses from `IStaffAddresses`, Identity). The first pass at or
  after the preparation time decides it once (owner, 2026-12-14): with no qualifying bill it is recorded `dropped` with no
  items (`DigestRules.OnPreparation`, `DropUnpreparedAsync`, audit reason `nothing-qualified`; left off the moderators'
  screen), so a bill qualifying later waits for the next summary
  (`DigestTests.A_bill_that_qualifies_after_the_preparation_time_waits_for_the_next_summary`). Hiding an argument
  (the normal action) brings the next of its side in from the same pool (`ChoiceRules.Replace`, marked "Įtrauktas vietoj
  paslėpto"); the list is not sorted again when it goes. At its time (`GoAsync`) every number and the planned day and stage
  are read then, a held or no longer open bill drops out, and so does a before-vote summary's bill no longer on its sitting
  (`DigestRules.StillOnSitting`; none left: `dropped`), and the snapshot and public copy are made; a run still prepared after
  its Vilnius sending day is `dropped` without going (`DigestRules.SendingDayPassed`; the audit's `reason` says which). "Patvirtinti"
  (`POST /moderation/digests/{id}/approve`, staff passkey, no fresh confirmation) only marks it reviewed (`approved_at`); it
  still goes at its time. "Nesiųsti" declines it (`cancelled`). If nobody acts it goes as prepared. A staff account (by its
  role) sees the box `#digest-review-notice` on every page while one is prepared and neither approved nor declined:
  `MainLayout` holds the same hidden markup for everyone, `js/lt2-account.js` fills it from `GET /me`'s `digestReview` (staff
  accounts only; `ServerMeApi` leaves it out), as the MP offer notice.
- A side with more than two published arguments is headed "… (iš N)" (owner, 2026-11-20): N is the published arguments in the
  pool the two are chosen from (`Published` in `DigestService`), read when it goes and stored in `digest_item.for_reason_count` /
  `against_reason_count` (null in an older snapshot: no number). `DigestReasonCount.Shown` (SharedKernel) is the rule, used by
  `MpMailTemplates` (`Digest.ReasonsOf.*`), `DigestMapping` (`ForReasonsOf`/`AgainstReasonsOf` on `DigestItemResponse` and
  `DigestReviewItemResponse`, so the public copy and the moderators' screen show it); `DigestItemInfo.ForReasonCount` carries the raw one.
  No total of marks. Tests: `MpMailTemplateTests` (rule, headings for 0, 1, 2, 3, 14), `DigestReviewTests`, `MpSendingTests`.
- **The organisations' line (design 8.14.4, owner 2026-11-20).** After a bill's arguments: "Organizacijos, prašančios balsuoti
  už: A, B." / "… prieš: …" / "Pastabų atsiuntė: …" (`Digest.Organisations.*` in `EmailTemplates` and `AppealUi`), names only,
  each linking to `BillTextLinks.ToStatement` (`/seimas/{n}#statement-{id}`). The rule is `DigestOrganisationRules` (SharedKernel,
  pure): published now, `first_public_at` no later than the run's preparation (`digest_run.created_at`), organisation active,
  confirmed, seen by a moderator (the organisation's `seen_at`, emptied by a new name or website; owner, 2026-12-14), not
  kept out; for, against, remarks, each by `published_at` then id (the bill page's order). The facts come from
  Appeals through `IDigestSource.OrganisationStatementsAsync` (no table read across modules); applied live on the moderators'
  screen and once more when it goes (`FreezeAsync`), so a keep-out or block during review applies. Frozen as JSON in
  `digest_item.organisations` (null in an older snapshot: no line; `[]` when none qualified), carried by
  `DigestItemInfo.Organisations` / `DigestItemResponse.Organisations` / `DigestReviewItemResponse.Organisations`. Rendered by
  `MpMailTemplates.Organisations` (HTML: under a thin rule, muted words, names as dark links; text part: the sentence, then
  each name with its full address on its own line) and by `DigestOrganisationLine` (Web.Client) on `DigestPage` and
  `DigestModeration`. Tests: `DigestOrganisationTests` (rule and email), `DigestOrganisationLineTests` (bUnit),
  `OrganisationCountTests` (integration: prepared, screen, keep-out during review, snapshot, public answer and page).
- Always both sides, always with the one note of design 6.6 (`SideNotes`), with the most endorsed published reasons,
  without their authors' names (email, public copy and snapshot alike). A reason longer than about 300
  characters is shortened in the email by `TextExcerpt`, with "Visas argumentas: {link}" to it on the
  public copy (`MpMailPaths.ReasonOnPublicCopy` = `DigestRoutes.ReasonAnchor`); the snapshot keeps the whole text (owner,
  2026-11-16). The email prints no other member-written text (the MP's own response as stance and date only; organisations
  by name only).
- The weekly one holds appeals on that week's agenda, or never summarised, or whose participants changed by at least
  the `Digest:NotableChange` share (default 10 %) since the last summary that held them.
- Every summary has a public copy with the same numbers. Whether an MP stopped the summaries is never shown publicly.
  A bill's page links to it as `/suvestines/{day}?projektas={number}` (`DigestRoutes.PageAt`; owner, 2026-11-17): the summaries
  holding the bill first, its item first, no fragment; a day with one summary has one title, its kind and date.
- Timing is corrected by a moderator when people flag a wrong date: correct, hold, or approve one urgent summary. The
  urgent one needs a fresh staff-passkey confirmation (design 6.2, `FreshConfirmation` in `UrgentDigestEndpoint`); `ModerationActions` asks for the passkey on the same press when refused with
  `passkey.confirmation-required` and sends it again with the statement typed.
- **Sending (design 8.19, built 2026-11-16; owner 2026-11-17).** `Digest:Sending` `off` (default: prepared and reviewed the
  same way, then dry runs, nothing for MPs in the outbox) or `automatic` (sent at its time; an urgent one at once); read with `ISettings.GetCommittedAsync`, past the worker's cache. Two locks keep it off whatever
  the setting says (`SendingRules.State`, `MailLocks`): no introduction letter sent yet, and invented data (`Demo:Allowed`, or any synthetic parliament data: `IMpMailAddresses.HoldsInventedDataAsync`) without
  `Email:Caught` (deployment configuration; false in code and compose, true only in the local `.env`, where Mailpit catches
  everything). The trial switch `Digest:WithoutIntroduction` (owner, 2026-11-30; `LT2_TRIAL_NO_INTRODUCTION`, refused at
  start without `Email:Caught` by `MailLocks.Check`) lifts the letter's lock: until a letter is sent, every MP gets the summary
  itself (`SendingRules.LetterFirst`); `MpSendingTests.With_the_trial_switch_…`. Run statuses `prepared`, `dry-run`, `sent`, `cancelled`, `dropped`; a prepared run always counts, and while
  sending is on sent runs (off: dry runs too), for the ceiling, "changed notably", "covered by Monday" and "never yet in a
  summary" (`SendingRules.Counts`). A sent run marks its records summarised (`IDigestSource.MarkSummarisedAsync`, in the same transaction).
- The moderators' screen `/moderavimas/suvestines` (`DigestModeration`): prepared first, each summary's common text once
  (bills with their numbers now, the chosen arguments with "Paslėpti", each bill's "Sulaikyti siuntimą"), how many MPs, what
  happened; one line that party numbers, the MP's own response and the personal links differ per MP; no per-MP preview.
  "Patvirtinti" and "Nesiųsti" (a statement of 20 characters or more, public on the copy) under the summaries' lock, so two
  presses act once. Recipients are worked out when it goes (`SendingRules.DeliveryStatus`: suppressed, the MP's choice, the
  letter first, the ceiling); one delivery row per run, MP and recipient, never an address. The public copy says what
  happened in one line, never which MPs; a prepared or dropped run has none.
- The email (`MpMailTemplates`, through `EmailLayout.BuildMp`, the `mp` stream: `Email:Mp:FromAddress`, optional `Email:Mp:Smtp`; ceiling `Email:CeilingMpPerDay`)
  holds both sides with their note (6.6), the MP's own published response or the link to answer, the closing lines, and
  `List-Unsubscribe` with `List-Unsubscribe-Post`. The address comes only from `IMpMailAddresses` and travels only in the outbox
  row.
- **Copies for the MP's office (design 8.19.3, owner 2026-11-17).** Each office member linked now (addresses only from
  `IMpLinks.OfficeMembersAsync`, Identity) gets a copy of every summary that goes for the MP (`DigestService.OfficeCopiesAsync`,
  recipient `office`, one delivery row per member with `office_user_id`, never an address), whatever the MP chose: by the
  member's own choice (`notify.office_copy`, the four `Frequencies`, no row = default; `GET|PUT /me/mp/office/copies`, any
  session, `MyMp` on "Profilis"), own weekly ceiling (`SendingRules.OfficeStatus`) and the suppression list. The copy's
  one-click stop is the MP's route `POST /api/v1/mp-mail/{token}/stop` with the member's own token (derived per account, MP and
  generation, its hash on the member's row), and its "Nebegauti kopijų" page the copies' page; both stop only that member.
  Ending the office link ends them and deletes the choice (`IOfficeCopiesEnd`, Notifications, called by Identity's
  `PoliticianHandlers`; an account's deletion through Notifications' `IAccountData`). Nothing public counts or names them.
- The MP's link (8.19.4): `/suvestines/nustatymai/{token}`, server-rendered forms (no script); the token is derived from the
  person number and a generation under `Security:MailHashKey` and stored hashed; "Atsiųsti naują nuorodą" moves to the next
  generation. The one-click stop `POST /api/v1/mp-mail/{token}/stop` is the only write of MP mail mapped outside the API group's
  same-origin and antiforgery filter (`OneClickStopEndpoint`; the one other is a member's stop link, `NoticeStopEndpoint`,
  design 8.24.1); `MpMailTests` proves the other token routes still need it. Token
  routes and pages are limited per address and per token (`RateLimits:MpMail`, `RateLimits:MpMailToken`) and answer the same for
  an unknown and a wrong token. Every change is confirmed to the official address. An extra recipient is confirmed from the
  official address (a page with a button, 24 hours, one use) and each copy has its own "Nebegauti kopijų" page. A linked account
  changes the same choice on "Profilis", `/paskyra#mp-link` (`MyMp` in `Hello.razor`,
  `GET|PUT /me/mp/mail`, passkey session).
- The introduction letter (`/administravimas/pristatymas`; public `/suvestines/pristatymas`): written and signed by a person,
  a test copy to the administrator's own address, sent with a fresh passkey confirmation to MPs who have had none; a changed
  text is a new version. An MP who had none gets it in place of a summary (`introduced`).
- The suppression list (`/administravimas/nesiunciama`): keyed hashes only, reasons `bounced` (a 5xx refusal, automatic),
  `complaint`, `staff`; the screen lists the sitting MPs on it and counts the rest.
- No address, token or MP's choice in any log line or audit detail: request paths with a link's token are logged as `***`
  (`Lt2.Hosting.SecretPaths`, the Caddyfile's `regexp` filter).

**Feedback.** A balloon on every page (and `/atsiliepimai`) lets members write to the team; an item is linked to the
account only when the member allows a reply, otherwise nothing leads back; staff reply through the outbox; not public.

**Comments, "Komentarai" (design 8.23, built 2026-11-16).** One service in Appeals (`CommentsService`, `CommentRules`; tables
`appeals.comment`, withheld from `lt2_readonly`, and `appeals.comment_agreement`, readable) for comments under an argument, a
statement and a response, one level, oldest first, public at once, never counted or sent to MPs. The voice is the server's:
a representative under its organisation's own statement writes as the organisation, the MP's account or office under that
MP's own response as the MP (passkey session, mandate not ended), everyone else as a person; the MP's account comments
nowhere else. Pre-screening refuses an email address, a phone number or a personal code (`comment.screened`); the phone rule
(`RuleBasedPreScreening.ContainsPhoneNumber` in `PreScreening.cs`, every screened text) matches only Lithuanian numbers: `+370`/`00370`, the trunk `0`
or the old `8`, then eight digits starting 3–9 (owner, 2026-11-17), and (owner, 2026-11-17) a mobile without a prefix, eight
digits starting with 6 alone or grouped `612 34567`, `6123 4567`, `6 1234 567` (a landline without a prefix stays unflagged),
never a date, year span, sum, law number or a link's digits; an `https://`
address is a link (`CommentLinks`, `rel="nofollow ugc noopener noreferrer"`). `Comments:OnReasons|OnStatements|OnResponses`
(off: no new comments, the written ones readable), `Comments:PerPersonPerTarget` (0), `RateLimits:WriteComment` (20 an hour).
"Sutinku" is public with names, needs no positions consent, is not blocked by a writing restriction, and the first one asks
inline, when the server refuses it (`CommentRules.CheckNameShown`, `AgreementRequest.NameShown`, `AgreementCodes.NameUnconfirmed`); it is a toggle like "Man svarbu", the word the same in both states and its icon (`Icon` `agree`) filled while agreed;
the names read "Sutinka: A, B ir dar 5", "ir dar 5" a `details.more` opening the full list (owner, 2026-11-17), on one small
line with the time (`#comment-…-meta`); only display names are listed, members without one are counted (`AgreedLine`, unit tests in
`CommentRuleTests`; "Sutinkančių: n" with none named, hidden by the stylesheet beside the button), and the button reads "Sutinku · n"
(owner, 2026-11-30). A comment's text is the interface font at body size (`.comment__text`, no `voice`); "Komentuoti" is
`btn--compact` in `.comments__write` on the thread's rule. "Parašyti argumentą" (`#add-reason`, `btn--plain` as "Komentuoti", full size) stands in `.reasons__head`
beside "Argumentai" and its form opens there, above the columns (owner, 2026-11-30). The discussion follows its target (`CommentCascade`): withdrawn or merged goes (the merge confirmation says how
many), hidden hides, a closed bill or a target no longer writable is read-only (`comment.read-only`; a hidden comment cannot
be deleted or edited, `comment.hidden`). Whether a target is shown and writable is one pure rule, `CommentRules.Target`
(unit tests in `CommentRuleTests`), applied by `CommentTargets`, the one read of targets (one query per kind) for the threads,
a comment's place, the moderators' queue, the bill's news, members' public texts and the argument author's notice. Member controls render only once the island runs, so the served HTML is the same for every
member and visitor. An open "Komentarai" stays in its side's column (owner, 2026-11-17). The thread is `Lt2.Web.Client/Comments/CommentThread` (inside the arguments' and statements' islands, its own island
under responses), the caller's answer `CommentState` (browser only), reports target `comment`, moderators' list
`CommentModerationView`/`CommentQueueItem`, actions also on the bill's page. The author's notice is one kind of the rhythm,
`CommentNotices` (Notifications; each line links to the first new comment it reports with `BillTextLinks.ToComment`;
outbox kind `email.comment-notice` alone, its own part of the gathered email; switch
`comments`, the last on "Pranešimai"). A person's name links to their public profile when they have one (8.25.4).
A link to a comment or an argument (design 8.23.6, the designer's proposal of 2026-11-17) is made only by `BillTextLinks`
(`ToComment`, `ToReason`; in Lt2.Vocabulary): `?komentaras={id}#comment-{id}` or
`?argumentas={id}#reason-{id}`; `ToResponse` is `?atsakymas={id}#response-{id}`, read by `BillResponses` itself. `BillPage` resolves the comment once (`GET /comments/{id}/place`, public, one 404
`comment.not-found` for hidden and unknown) and hands `Linked` to `RecordReasons`, `OrganisationPositions` and
`BillResponses` as a parameter (so an island starts in the same state): the target is shown even beyond its side's first
page (first in its side's column) or the responses' paging, its "Komentarai" open through the linked one on the thread's own pages, 10 then +20 (`BillTextLinks.ShownThrough`,
`CommentPaging.Asked(…, linked)`), the comment marked `comment--linked` (an argument `said--linked`); anything not shown
changes nothing. The thread's API pages by `limit` and `cursor` (`CommentRules.Limit`, the first page at least ten, a later one 20 when not asked; the answer's
`NextCursor`); "Rodyti daugiau komentarų" is `<ShowMore>` (`#comments-more-{target}`, `#comments-shown-{target}`): by the
address (`?komentarai=`, `CommentPaging`) without script and before the island runs, and once it runs `CommentThread.MoreAsync`
reads the discussion again with 20 more (`CommentLimits.Step`) in place and focuses the first added without scrolling (owner, 2026-11-19: the running island had let enhanced navigation
fetch the page and kept its own list, so nothing changed).

**Moderation.** Anything that reaches MPs has passed a person. Every action is audited and an argument's author gets the reason.
A report button is on every bill's description and reason, never on one's own text (owner, 2026-11-17: argument, comment in
any voice, a represented organisation's statement, one's MP's response, one's profile; `AppealRules.CheckReport`,
`report.own` where reports are written) and not for a moderator in a staff-passkey session, whose "⋯" holds only the
moderators' actions (decided once the island runs). The author of a hidden argument or comment, and the representatives of
a hidden statement, see it in its place, greyed (`said--hidden`, `comment--hidden`), with "Paslėpė moderatorius: …", from
their own never-cached answer only (`HiddenStatements`, `Hidden`, `HiddenStatement`; `AppealsService.HideStatementsAsync`;
owner, 2026-11-17). Every member whose report was open is told the decision by email (owner, 2026-11-17, DSA art. 16(5)):
`ReportNotices` (Appeals; called by `ModerationRecorder` when an action answers reports, and by the withdrawals) and Identity's
profile actions enqueue `email.report-decided` (`ReportDecidedEmail`, `ReportOutcomes`, `ReportDecidedTemplate`) with the
explanation when there is one (the "Palikti" note, "Paaiškinimas pranešusiems"), never the moderator or other reporters;
account deletions send nothing. A moderator can restrict an account from writing (reasons,
date flags, statements, responses and, as proposed, changing the display name), until a date or until lifted, with a statement emailed to the person; it never touches sides,
marks, counts or sign-in, is never shown to anyone else, and goes with the account (no address hash is kept).

## Pledges (design 8.30, built 2026-12-01)

- Module: Identity. `PledgeRules` (Domain, pure: `Counted`, `Outstanding`, `MonthsOf`, `NewReference`, `ReadReference`, `CheckPledge`, `CheckCampaign`, `CheckMilestones`, `CheckEstimate`,
  `State`, `Scale`, `Mark`, `Bar`; `PledgeRuleTests`); the bar's stretches: `PledgeBarLayout` (Contracts, `PledgeBarLayoutTests`), `Application/Pledges/PledgeHandlers` (`IPledges`), tables
  `identity.pledge_campaign`, `pledge_milestone`, `pledge_cost` (the estimate's costs), `pledge`, `pledge_request`, `pledge_received` ("Gauta be pažado" entries, `PledgeReceivedSources`; every addition to `pledge_campaign.received` goes through `PledgeHandlers.AddReceived`) (all withheld from the read-only role). A
  visitor's code follows `SignInCodeRules` and the `SignIn:CodesPerHour`/`:CodesPerDay` limits, counted on `pledge_request`;
  old requests go in `MaintenanceHandler.PurgeExpiredAsync`. Locks: `IdentityLocks.PledgeCampaignsAsync`, `PledgeCampaignAsync`,
  and the address lock for one pledge per address; a pledge, a withdrawal, a confirmation and an account's deletion take the
  campaign's lock too (`LockOpenCampaignAsync`, after the address's: one order, address then campaign), as payments, entries
  and the closing do, so `pledge_campaign.received` and the closing's counts change one at a time. Reads take no lock: the campaign with
  its milestones and costs is read in one repeatable-read transaction (`MomentAsync`).
- Host: `PledgeReads` and `ServerPledgeApi` (`Services/PledgeServices.cs`), `Endpoints/Pledges/PledgeEndpoints`.
  Contracts and validators: `Lt2.Api.Contracts/Pledges/PledgeDtos.cs` (`PledgeRoutes`, `PledgeLimits`); kinds, states and
  outcomes: `Lt2.Vocabulary/PledgeCodes.cs`.
- Pages: `Components/Pledges/PledgePage.razor` (`/parama`, server-rendered forms on the `ServerWriteTests` list;
  every pledge and withdrawal form carries its campaign's id (`CampaignId`), so a page kept open never writes to a later campaign;
  `wwwroot/js/lt2-pledge.js` solves the bot check on submit; the shared fields are named after their form's model, or
  they would not bind on post), `PledgeStrip` at the top of every page (in `MainLayout`; hidden once a member pledged; the campaign is read through `PledgeCampaignMemo`, 10 s, cleared by every pledge write), `Lt2.Web.Client/Components/PledgeBar.razor` (SVG in
  tenths of a percent, integers only: the browser has no culture data), `Lt2.Web.Client/Pages/PledgeAdmin.razor`
  (texts `PledgeAdmin.*` in `AppealUi`, linked from the settings page).
- The estimate (owner, 2026-12-24): `Components/Pledges/PledgeEstimate.razor` in the card on `/parama` (a disclosure, `#pledge-estimate`,
  its tables `#pledge-costs-{milestone's sum|other}`, or `-once` and `-monthly` when no cost names a milestone), entered in `PledgeAdmin` (`#pledge-admin-estimate`); the sum of a cost is
  `PledgeKinds.Counted` (Vocabulary), so the form's running total and the server agree. Tests:
  `PledgeRuleTests.An_estimate_*`, `PledgeTests.The_estimate_is_listed_*`.
- Emails: `PledgeTemplates` (Notifications): `email.pledge-code` (codes stream), `email.pledge-confirmed`,
  `email.pledge-outcome` (notices stream); demonstrations in `DemoEmailSet`.
- Payment codes (owner, 2026-12-01; never shown to users since 2026-12-06, only carried after the # of the emails' links and in hidden fields): `pledge.reference`. A reached close keeps each pledge's address or account until paid in full, at most to `keep_until` (`PledgeRules.KeepUntil`; owner 2026-12-02, 90 days); `PledgeHandlers.ForgetExpiredAsync` in the daily purge; `SendPayLinkAsync` (`POST …/pay-link`, `email.pledge-reminder`, at most once in 14 days; owner 2026-12-05: once the goal is reached while open, `pledge_campaign.pay_link_sent_at`, then close only reached, confirmations `GoalReached`); monthly asks: `PledgeMonthlyHandler` (`IPledgeMonthly`, worker job `pledge-monthly`, `PledgeRules.MonthlyDue`); a member's paid gift (`pledge_payment.user_id`, `GaveAsync`, response `Gave`) hides `PledgeStrip`; an account's deletion goes through `LeaveWithAccountAsync`. Withdrawal (owner, 2026-12-14): `PledgeRules.MayWithdraw` (open, awaiting, closed reached), `LockWithdrawableCampaignAsync` after the address's lock (as `LockOpenCampaignAsync`) for `WithdrawAsMemberAsync` and a visitor's withdrawal request and confirmation; `MineAsync` and `GET /pledges/campaign`'s `mine` in those states too; `PledgePage` shows `#pledge-withdraw-sheet` outside the open state; an earlier reached campaign's pledges (owner, 2026-12-22): `EarlierAsync` (`GET /pledges/earlier`, asked only by the page, not by `PledgeStrip`), the campaign named in the withdrawal (`PledgeWithdrawRequest.CampaignId`, `PledgeRequest.WithdrawFrom`), the page's `#pledge-earlier`, one form for a member whose button names the campaign, one for a visitor, the code's form there when `CodeForm.CampaignId` is set; `PledgeReminderEmail.Path` gives every ask its line `Pledge.Reminder.Withdraw`. A member's pledge is found by `user_id` first, then the address (`FindAsync`); `FollowAddressAsync` (called from `EmailChangeHandlers.MoveAsync`) moves the account's pledges to its new address; a visitor's confirmation never clears `user_id`.
  The code's form: `PledgeReferences` (Vocabulary).
- Owner, 2026-12-02: a member's pledge emails `email.pledge-confirmed` too (`Member: true`, "change it signed in"); the
  page's forms close after a pledge, change or withdrawal (`_done`), the pay button sits in `.pledge-pay`, with a member's "Keisti pažadą" (`#pledge-pay-change`) beside it; withdrawing is the disclosure `#pledge-member-withdraw-more`; "Kiek
  mėnesių" is hidden by `.pledge-fields:has(input[value="once"]:checked)`.
- "Rėmėjas" (design 8.25.10): `profile.supporter_since` set by `PledgeHandlers.MarkSupportersAsync` on a Paysera payment against a member's
  pledge or a member's gift; offered back from a counted payment as a box on the page, ticked as it stands (`offerSupporter`, `supporterShown`, form `pledge-supporter`, `#pledge-supporter-box`, sent on change by `lt2-pledge.js`; `PledgeHandlers.SetSupporterAsync`, `POST /api/v1/pledges/supporter`); `profile.supporter_shown` from "Profilis" (`ProfileFormRules`, `supporter.none`);
  the public page's tag `#member-supporter` (`PublicProfileFacts.Supporter`). Tests: `ProfileFormRuleTests`,
  `PaymentTests.A_member_whose_pledge_received_money_may_show_the_supporter_mark_on_the_public_profile`.
- No payments by code and no bank statement import (owner, 2026-12-06: Paysera only). "Gauta be pažado": `POST
  …/{id}/received` (`AddReceivedAsync`, audited `pledge.received`), listed in the admin answer's `ReceivedEntries`.
- Tests: `PledgeRuleTests` (unit), `PledgeTests` (integration: the code, a member's pledge, "Gauta be pažado" entries,
  closing with emails, milestones, the page's forms without JavaScript).
- Paysera (design 8.30.5; owner, 2026-12-05: Checkout, not Classic; bank links only): `PaymentRules` (Domain, pure: `PayNow`,
  `IsGift`, `Cents`/`Euros`, `SignatureMatches`/`Sign`, `NewReference`; `PaymentRuleTests`); `IPaymentProvider` with
  `PayseraProvider` (OAuth client credentials, orders, payment links; `api.paysera.com` allowlisted only when
  `Paysera:ClientId` and `ClientSecret` are set, else `NoPaymentProvider`), `PledgePayments.cs`
  (`StartPaymentAsync`, `PaymentCallbackAsync`, `DeleteOldCallbacksAsync` and `DeleteUnpaidPaymentsAsync` (`PaymentRules.UnpaidKept`, 7 days) in the daily purge). Tables `pledge_payment`
  (our reference, Paysera's order, sum paid so far) and `payment_callback` (callback ids, 30 days). `POST /api/v1/pledges/pay`
  (a server form on `/parama`: pay my pledge, an email's link `#pledge-pay-code` (hidden until `lt2-pledge.js` fills it;
  `<noscript>` `#pledge-pay-plain`), a gift `#pledge-gift`) answers Paysera's link; a signed-in member's name and address
  go as `payer_information`; Paysera returns to `/parama?apmoketa=LT2P-…` (`PaymentReceivedAsync`, which reads a payment not yet counted back from Paysera and counts it, at most once in `PaymentRules.ReadBackEvery` per payment, `PaymentReadBacks`) or `?nepavyko`. `PayseraWebhookEndpoint` (`POST /api/v1/pledges/paysera`,
  no antiforgery or Origin check, owner 2026-12-05) checks `X-Paysera-Signature`, finds our orders by `order.paysera_order_id`/`merchant_order_id` (only a callback that counted something is kept), reads the order back and adds only
  the newly paid sum, audited `pledge.paid-online`. Emails carry `/parama#LT2-…` (`PayPath`); `lt2-pledge.js` fills the
  code field from it. Tests: `PaymentTests` (integration, a fake Paysera over HTTP; also paid pledges, the supporter mark, a reached close kept until paid, the ask to pay, the monthly emails and a member's gift).

## Committees (design 8.32, built 2026-12-04)

- Owner, 2026-12-04: main committees only; the conclusion recorded; committee bills in the Monday summary to the
  committee's members (no email of their own); members find them by row tags, the `/projektai` filters, the agenda's
  sheet with its committee filter and the committees' pages; followers told under the "planned" switch.
- Module: Parliament. `Domain/Committees.cs`: `CommitteeSitting`, `CommitteeEntry`, `CommitteeItem` (with `Position`),
  `CommitteeConclusion`; pure rules `CommitteeSittingRules` (the listed sittings' titles), `CommitteeAgendaRules` (an agenda
  item's line, which sittings decide a day; `CommitteeAgendaRulesTests`) and `CommitteeEntryRules` (`DayAccepted`,
  `ConclusionDayAccepted`, `ConclusionSource`, `ResultAccepted`; `CommitteeEntryRulesTests`). `Application/CommitteeWork.cs`
  implements `ICommitteeWork` (staff writes, under the advisory lock `lt2.committee-entry:{body}:{day}`; unknown bills are
  created; the committee becomes the bill's `lead_committee_id`; audited `committee-agenda.entered`,
  `committee-conclusion.entered`) and `ICommitteeReads` (days, a bill's committee, conclusions, `InCommitteeAsync`).
  `Infrastructure/CommitteeAgenda.cs` implements the SharedKernel port `ICommitteeAgenda`.
- The bills a committee has had (8.32.2, owner 2027-01-01): `KeepPastSittingsAsync` notes the term's earlier sittings in `past_committee_sitting`, `ImportPastCommitteeAgendasAsync` reads their agendas
  (last of the import's committee part; `CommitteeSittingRules.PastPerRun`, `PastFailures`, `PastRetry` with `failed_at`) into `bill_committee` and fills an empty `lead_committee_id`; an older parser's are applied again from storage.
  Read through `IBillCommittees` (`Infrastructure/BillCommitteeReads`).
- Agendas read by the server (8.32.2, owner 2026-12-21): `ParliamentImporter` reads `p2b.ad_seimo_kk_posedziai`
  (`ApplyCommitteeSittings`), then each sitting ahead's `p2b.ad_seimo_kk_pos_darb` (`ApplyCommitteeAgenda`: item count, lines,
  planned end on `committee_sitting`), then `ApplyCommitteeDaysAsync` → `CommitteeWork.SaveReadAsync` (no staff, saves only a
  change). Tests: `CommitteeAgendaRulesTests`, `CommitteeSittingRulesTests` (unit); `ImportTests.Committee_sittings_*`,
  `ImportTests.A_committee_sittings_agenda_*`, `ImportTests.A_called_off_committee_sitting_*`, `ImportGuardTests.A_committee_*`
  (import).
- Host: `CommitteeEntryWrites`/`ServerCommitteeEntryApi` (`Services/CommitteeEntryServices.cs`), `Endpoints/Parliament/
  CommitteeEntryEndpoints.cs` (`/api/v1/moderation/committees`, preview, day, conclusion); `CommitteeMapping`;
  `ParliamentReads` (a bill's committee, a committee's sittings and conclusions), `AgendaReads` (rows' `Committee`, the
  `CommitteeDays`), `CommitteeRows` (each committee day's bills as the agenda's `AgendaItemResponse` rows, for both),
  `BillListReads` (`committee`, `inCommittee` through Appeals' `BillListQuery.Only`, 14 days).
- Pages: `Lt2.Web.Client/Pages/CommitteeEntryStaff.razor` (`/moderavimas/komitetai`; the ids the skill drives),
  `Components/Parliament/CommitteeDays.razor` (dates as the timeline's `tl-day`, rows are `TimelineItem` with
  `Scope="committee-{slug}"`, so ids are `committee-{slug}-{yyyy-MM-dd}-{number}`), the bill page's `#committee` block, `BodyPage` (`#committee-sittings`,
  `#committee-conclusions`), the agenda's `#agenda-committees` with `#committee-filter` (`?komitetas=`), the row tag
  `committee-plan-{place}`, `/projektai`'s `komitetas` and `komitete=taip`, `/metodika#committees`.
- Reading the conclusions (8.32.3, owner 2026-12-21): `ParliamentImporter.ApplyProjects` notes
  `SeimasParsers.ConclusionLinks` (relatedDoc sorts `ConclusionSorts`, TAK, 32-hex oid, a known bill) in
  `conclusion_document`; `Import/Conclusions/ConclusionReader` (`ICommitteeConclusions`, `CommitteeConclusionsJob`
  `committee-conclusions`, hourly at :40, 07–22) reads `ConclusionRules.PerRun` pending ones through the `e-seimas` client,
  parses them (`ConclusionParser`), matches the committee (`ConclusionRules.Committee`) and calls
  `ICommitteeWork.SaveConclusionAsync(…, staff: null)`; problems (`ReadingProblems`) go to `reading_problem` via
  `Import/ReadingProblemNotes` (source `committee-conclusion`). First `SeekAsync` looks up older ones by number (`BillSearch.Conclusions`,
  `bill.conclusions_sought_at`, `conclusions_tried_at` (saved before the search begins), `ConclusionRules.MayAsk`); `LookUpAsync` does one bill for a moderator (`POST /moderation/bills/{number}/conclusions`), and `BillLock` keeps two runs off one bill; `ConclusionTables` reads the tables, which `ConclusionParser` leaves out when they are of proposals; `ConclusionOpinionParser` reads the lines on MPs' proposals (`conclusion_opinion`; raise its `Version` to
  have the kept texts read again). Tests: `ConclusionRulesTests` (unit), `RecordedConclusionTests`, `ConclusionOpinionTests`,
  `ImportTests.A_main_committees_conclusion_*` (import), `CommitteeConclusionReadingTests` (integration).
- Monday summary (8.32.5): `IMpDirectory.CommitteePlansAsync`, `LeadCommitteesAsync`, `CommitteeMembershipsAsync`;
  `DigestRules.WeeklyItems(…, inCommittee)` and `ForEveryone`; `digest_item.committee*` columns; `SendingRules.ItemsForMp`
  and `OrderForMp`; `MpDigestBill.InYourCommittee` ("Jūsų komitete" / "Kiti projektai" in `MpMailTemplates`).
- Before a committee's sitting (8.32.5, 8.33.5): kind `DigestRules.BeforeCommittee`, a block of `DigestService.RunDueAsync` (one run a
  committee day, `sitting_date` that day, all items `committee_only`), the pure `BeforeCommitteeItems`, `BroughtByProposal`;
  who had the bill on Monday, member by member: `DigestService.MondayView`, `SendingRules.MissedSummary` (one rule for who gets a bill and whether it stays); what leaves a
  prepared summary, for the sending and the moderators' screen: `DigestRules.Leaves` (`DigestLeaving` codes); settings `Digest:BeforeCommittee`, `Digest:ProposalBringsBill`; left out of `MarkSummarisedAsync` and
  `LastParticipantsAsync`. Tests: `DigestRuleTests`, `MpSendingTests`, `ProposalSupportTests`.
- Followers (8.32.6): `Follows/CommitteeNotices.cs` (kind `committee`, `FollowRules.CommitteeKey`, `CommitteeStillHolds`),
  `email.follow-committee` (`FollowCommitteeEmail`, `FollowTemplates.Committee`/`CommitteePart`, part order 15).
- Tests: `CommitteeEntryRulesTests`, `CommitteeSittingRulesTests`, `DigestRuleTests`, `SendingRuleTests`,
  `MpMailTemplateTests`, `FollowTemplateTests`, `ReasonsToComeRuleTests` (unit); `CommitteeEntryTests`,
  `CommitteePageTests`, `DigestTests.A_weekly_summary_holds_a_bill_on_its_main_committees_agenda_that_week_for_that_committee_only`,
  `FollowTests.A_follower_gets_one_email_when_the_bill_goes_on_its_main_committees_agenda` (integration).

## "Veikla" (design 8.35)

- Pages in `Lt2.Web/Components/Activity`, server-rendered with no endpoint or client (AGENTS.md, the exception for new pages): `News`
  `/veikla`, `OwnActivities` `/veikla/mano`, `MyFollows` `/veikla/sekimas` (the island `FollowList`, `#followed-items`).
  `ActivityHead` is the title and the views, `ActivityFeed` the bills' entries (`li.feed__item`, `#news-bill-{number}`, `#own-bill-{number}`, the fold `…-older`, the sides' column),
  `NewsEntryView` and `OwnEntryView` one thing in an entry (`#news-{kind}-{id}`, `#own-{kind}-{id}`) built on `ActivityEvent` (`li.feed__event`, `ActivityDate`), `ActivityPageBase` the paging (`?rodyti=`) and the way to sign in. Texts in `ActivityText.resx`.
- One entry a bill: the pure `BillFeed` (SharedKernel) groups and pages in both modules, so `?rodyti=` counts bills and an entry holds `PerBill` things.
- `Services/ActivityServices.cs` (`ActivityReads`) joins, for the request's own member only: Notifications' `INewsFeed` (`Follows/NewsFeed`: what
  happened, read from the follow emails' sources, not from `notify.bill_event`; the pure `FeedRules`), Appeals' `IMemberActivity`
  (`Application/MemberActivity`: what the member did, and the texts of the news as shown now) and the readable titles. News whose text is no
  longer shown is left out here.
- Acting in place (design 8.35.3): the island `Comments/TextActions` is the row of actions under a text (`#{place}-mark`, `#discussion-{place}-{target}`); the page gives it
  the numbers and the reader's own mark (`OwnMark`, from `IMemberActivity.TextsAsync`), so it asks nothing until pressed. It holds a `CommentThread` with `Place`,
  the prefix that keeps its ids apart from another thread's of the same page, makes it read on the first opening, and leaves out the comment of the row
  (`Marked`). `MyAgendaSide` is the sides' column, given the reader's side (`Mine`) on this page alone, one for the bill's entry.
  All of them follow `MyAgendaState.Changed` and `CommentState.Changed`, so all of a page agrees. A comment's text in its own row is the island
  `CommentBubble`. What any row learns of a discussion goes through `CommentState` to all (`Reread`): `Ask` numbers each reading and `Tell` drops an
  answer that comes after a later one's (`CommentThread.ReadAsync` then asks again), `Know` tells what the server confirmed without a reading (an edit,
  a deletion, a hiding). `CommentsReread.Missing` says which comments are gone, never those pushed onto the next page, and `Over` puts a shorter reading before the row's own later comments;
  "Rodyti daugiau komentarų" reads from the start, never by offset. `MyAgendaState.FollowedAsync` keeps what a confirmed press made of following until a later read answers. `js/lt2-fold.js` (every page) counts
  a fold again and moves its first row out when a comment goes and the last open one in when it is back, with the words in the summary's `data-older-*` and `data-new-*`. In `lt2.css`: `.feed__gone`
  takes the thing away, `.feed__held` (something half written) keeps it, and a fold or a bill's entry goes without `[data-stays]` (`ActivityEvent.MayGo`), `.feed__there` or `.feed__held`. Never `Navigation.Refresh()` here: when the list has moved, it recreates the islands and loses what is half written. The islands are keyed by the row's id: "Rodyti daugiau" keeps a half-written comment.
- Codes: `ActivityCodes.cs` (`NewsKinds`, `NewsTargets`, `OwnActivityKinds`). A new kind of news needs its source in `NewsFeed`, its `Head.{kind}` text and
  its facts in `NewsEntryView`.
- An MP's news (8.35.1): `NewsFeed` asks `IMpLinks.SpeaksForAsync` for whom the reader speaks, then `IBillInitiators`, `IBillProposals.OfMpAsync` and `IMpTextFeed`; `NewsPage.OfMp` and
  `Initiated` reach the page as `NewsView.OfMp` and `BillEntry.Initiated`. `FeedRules.Once` orders the ways a text is told.
- The open bills under one's own news (8.35.1): `Follows/ActiveBills` reads them for everyone once a minute (a test removes `ActiveBills.CacheKey`), `FeedRules.Active` orders and `FeedRules.NotOwn` leaves
  out the reader's own; `NewsPage.Active`, `#active-feed`, `#active-bill-{number}`, `#active-{kind}-{id}`, the island `FollowHere` (`#follow-{number}`). `Follows/BillEvents` is what happened on a bill, for both parts.
- What was seen (8.35.4): `Follows/NewsSeen.cs` has the table, the pure `NewsCodes` and `NewsSeenRules`, and `NewsSeenStore`. A piece of news and the `BillEvent` that tells it must have the same
  code (`NewsItem.Codes`, `NewsCodes.Of`), so a new kind sets its codes in `NewsFeed` by the same key as its events; `NoticePass.Tells(userId, event, …)` or `HasSeen` leaves the seen out. The page marks an unseen
  row with `data-news="{codes}"`; the island `Activity/NewsSeen` watches those rows, and `WhatsNew` a bill's texts, through `SeenWatch` and `js/lt2-seen.js`, which posts the codes (`IMyNewsApi`). `SeenTexts` (SharedKernel) is the same record as Appeals
  (`IBillNews`) asks it; an MP's answer has its event's code and its text's. A text edited in public has a second code, its revision (`SeenTexts.RevisionOf`; `NewsItem.Revision`, `IBillNews.RevisionsAsync`), which the bill's page carries as
  `data-revision` and `lt2-seen.js` compares with `WatchedTextResponse.Revision`; the emails ask by the text's own code, the feed of an edited text by its revision (`NewsItem.SeenBy`). `NewsSeenStore.KeepAsync` and the erasure take one lock a person. The form with `data-after-seen` goes after what was seen is told. "Rodyti tik neskaitytas" is `NewsRead.OnlyNew`, a GET form with one `button.tick[role=checkbox]`; `nuo=` (`NewsVisit`) in "Rodyti daugiau" alone keeps a visit's marks, and `lt2-seen.js` takes it out of the address. Nothing on the page changes by it.
- Tests: `BillFeedTests`, `FeedRuleTests`, `TextActionsTests`, `FollowHereTests` (unit), `ActivityTests`, `NewsSeenTests`, `RhythmKindsTests` (integration). `lt2-seen.js` and `lt2-fold.js` have none: look at them in a browser.
