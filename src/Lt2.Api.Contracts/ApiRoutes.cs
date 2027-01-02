namespace Lt2.Api.Contracts;

/// <summary>Every API route, shared by the endpoints and the HTTP clients.</summary>
public static class ApiRoutes
{
    public const string Prefix = "/api/v1";

    public static class Auth
    {
        public const string Group = Prefix + "/auth";

        /// <summary>What registering needs now (design 6.2): whether by invitation only.</summary>
        public const string Registration = Group + "/registration";

        /// <summary>The one request of signing in and registering (design 6.2): a code to the address, whether it is a member's or new.</summary>
        public const string Code = Group + "/code";
        public const string SignIn = Group + "/sign-in";
        public const string SignOut = Group + "/sign-out";
        public const string Antiforgery = Group + "/antiforgery";
        public const string PasskeyCreationOptions = Group + "/passkeys/creation-options";
        public const string Passkeys = Group + "/passkeys";
        public const string PasskeyRequestOptions = Group + "/passkeys/request-options";
        public const string PasskeySignIn = Group + "/passkeys/sign-in";
    }

    public static class BotCheck
    {
        public const string Group = Prefix + "/bot-check";

        /// <summary>A proof-of-work challenge (design 6.4): the site's own script fetches it and solves it; 204 while the check is off.</summary>
        public const string Challenge = Group + "/challenge";
    }

    public static class Me
    {
        public const string Root = Prefix + "/me";
        public const string Registration = Root + "/registration";
        public const string RoleActivation = Root + "/role-activation";
        public const string PasskeyConfirmation = Root + "/passkey-confirmation";

        /// <summary>A code session on a staff account becomes a staff session with the staff passkey (design 6.2).</summary>
        public const string StaffSession = Root + "/staff-session";

        /// <summary>The session becomes a passkey session with one of the account's own passkeys, in place (owner, 2026-11-17).</summary>
        public const string PasskeySession = Root + "/passkey-session";

        /// <summary>Design 6.2, changing the email address: a code to the address in use, the proof a code session gives.</summary>
        public const string EmailProofCode = Root + "/email/proof-code";

        /// <summary>The new address (and the proof): a code goes to it.</summary>
        public const string EmailChange = Root + "/email/change";

        /// <summary>The code from the new address: the account moves to it.</summary>
        public const string EmailConfirm = Root + "/email/confirm";

        /// <summary>The old address's link puts it back; no session needed, open behind the terms.</summary>
        public const string EmailRestore = Root + "/email/restore";

        public const string Sessions = Root + "/sessions";
        public const string Session = Root + "/sessions/{id:guid}";

        /// <summary>The browsers known to the account (design 8.20.2) and forgetting one.</summary>
        public const string KnownBrowsers = Root + "/known-browsers";
        public const string KnownBrowser = Root + "/known-browsers/{id:guid}";
        public const string PositionConsent = Root + "/consents/positions";

        /// <summary>Accepting the terms of use in force (design 8.22.2).</summary>
        public const string Terms = Root + "/consents/terms";
        /// <summary>
        /// <c>DELETE</c>: the party support withdrawn (design 5.2; open behind the terms, 8.22.2). The party is given and changed
        /// by the "Profilis" form, <c>PUT /me/profile</c> (design 8.28.5).
        /// </summary>
        public const string PartySupport = Root + "/party-support";

        /// <summary>
        /// <c>DELETE</c>: the party no longer shown on the public profile (design 8.25.9; open behind the terms, 8.22.2). It is
        /// shown by the "Profilis" form, <c>PUT /me/profile</c> (design 8.28.5).
        /// </summary>
        public const string PartyPublic = Root + "/party-support/public";
        public const string Export = Root + "/export";
        public const string Invitation = Root + "/invitation";
        public const string ReplaceInvitation = Root + "/invitation/replace";

        /// <summary>The caller's own side and follow for the bills asked about (design 8.7).</summary>
        public const string Bills = Root + "/bills";

        /// <summary>The caller opened a bill's page (design 8.11.8): the moment kept on their follow, and what is new since the one before.</summary>
        public const string BillSeen = Root + "/bills/{number}/seen";

        public static string BillSeenOf(string number) => $"{Root}/bills/{Uri.EscapeDataString(number)}/seen";

        /// <summary>News that stood on the caller's screen in "Naujienos" (design 8.35.4).</summary>
        public const string NewsSeen = Root + "/news/seen";

        /// <summary>A similar bill the caller marked "Man neaktualu" in "Veikla" (design 8.35.5).</summary>
        public const string SimilarHidden = Root + "/similar-bills/{number}/hidden";

        public static string SimilarHiddenOf(string number) => $"{Root}/similar-bills/{Uri.EscapeDataString(number)}/hidden";

        public static string SessionById(Guid id) => $"{Sessions}/{id}";

        public static string KnownBrowserById(Guid id) => $"{KnownBrowsers}/{id}";
    }

    public static class Admin
    {
        public const string Settings = Prefix + "/admin/settings";
        public const string Setting = Prefix + "/admin/settings/{key}";
        public const string Roles = Prefix + "/admin/roles";
        public const string ResetAccount = Prefix + "/admin/accounts/reset";

        /// <summary>Design 8.3, <c>POST</c>, administrators: the full lock of an account, with a statement and a fresh passkey confirmation.</summary>
        public const string LockAccount = Prefix + "/admin/accounts/lock";

        /// <summary>Design 8.3, <c>POST</c>, administrators: unlocks an account, with a statement and a fresh passkey confirmation.</summary>
        public const string UnlockAccount = Prefix + "/admin/accounts/unlock";

        /// <summary>Design 6.2, <c>POST</c>, administrators: confirms a person's identity by hand, with a fresh passkey confirmation.</summary>
        public const string ConfirmIdentity = Prefix + "/admin/accounts/identity/confirm";

        /// <summary>Design 6.2, <c>POST</c>, administrators: takes back a confirmation made by hand, with a fresh passkey confirmation.</summary>
        public const string RemoveIdentity = Prefix + "/admin/accounts/identity/remove";

        /// <summary>Design 6.2, <c>POST</c>, administrators: a one-time code for replacing a representative's lost passkey, with a fresh passkey confirmation.</summary>
        public const string PasskeyCode = Prefix + "/admin/accounts/identity/passkey-code";

        /// <summary>
        /// Design 8.3, <c>POST</c>, administrators: locks the account of whoever wrote an item (<c>targetKind</c>, <c>targetId</c>), with a statement and a fresh
        /// passkey confirmation; the address is never sent.
        /// </summary>
        public const string LockAuthor = Prefix + "/admin/accounts/lock-author";

        /// <summary>Design 8.3, <c>GET</c>, administrators: the locked accounts (id, name, day, statement), never an address.</summary>
        public const string LockedAccounts = Prefix + "/admin/accounts/locked";

        /// <summary>Design 8.3, <c>POST</c>, administrators: unlocks the account by its id, with a statement and a fresh passkey confirmation.</summary>
        public const string UnlockById = Prefix + "/admin/accounts/{id:guid}/unlock";

        public static string UnlockOf(Guid id) => $"{Prefix}/admin/accounts/{id}/unlock";

        public static string SettingByKey(string key) => $"{Settings}/{Uri.EscapeDataString(key)}";

        public const string Invitations = Prefix + "/admin/invitations";

        /// <summary><c>POST</c>, administrators: the numbers with one code found; the code travels in the body, never in the address.</summary>
        public const string FindInvitation = Prefix + "/admin/invitations/find";
        public const string SwitchOffInvitation = Prefix + "/admin/invitations/{id:guid}/switch-off";
        public const string SwitchOnInvitation = Prefix + "/admin/invitations/{id:guid}/switch-on";

        public static string SwitchInvitation(Guid id, bool on) => $"{Invitations}/{id}/{(on ? "switch-on" : "switch-off")}";

        /// <summary>Design 8.27: the site's own usage statistics (<c>?days=</c> for the pages and referring sites).</summary>
        public const string Usage = Prefix + "/admin/usage";
    }
}

/// <summary>Design 7.4: the public parliament routes.</summary>
public static class ParliamentRoutes
{
    public const string CurrentTerm = ApiRoutes.Prefix + "/terms/current";
    public const string Mps = ApiRoutes.Prefix + "/mps";
    public const string Mp = Mps + "/{slug}";
    public const string MpVotes = Mps + "/{slug}/votes";

    /// <summary>Design 7.3: the bills an MP made proposals to, latest first (<c>?limit=</c>, <see cref="ProposalLimits"/>).</summary>
    public const string MpProposals = Mps + "/{slug}/proposals";
    public const string Factions = ApiRoutes.Prefix + "/factions";
    public const string Faction = Factions + "/{slug}";
    public const string Committees = ApiRoutes.Prefix + "/committees";
    public const string Committee = Committees + "/{slug}";
    public const string Bills = ApiRoutes.Prefix + "/bills";
    public const string Bill = Bills + "/{number}";

    /// <summary>Design 7.2, 8.33.1: a bill's proposals (<c>?limit=</c>, <see cref="ProposalLimits"/>).</summary>
    public const string BillProposals = Bill + "/proposals";

    /// <summary>Design 8.29.5: what was said about a bill in the Seimas, the debates with summaries, the latest first.</summary>
    public const string BillDebates = Bill + "/debates";

    /// <summary>Design 8.36: the MPs a text about the bill may mention, its initiators first.</summary>
    public const string BillMps = Bill + "/mps";

    /// <summary>Design 8.33.2: the caller supports a proposal (<c>PUT</c>) or takes the support back (<c>DELETE</c>).</summary>
    public const string ProposalSupport = BillProposals + "/{id:guid}/support";

    /// <summary>Design 8.33.4: the bills with described proposals still considered (<c>GET</c>).</summary>
    public const string Proposals = ApiRoutes.Prefix + "/proposals";

    /// <summary>Design 8.33.2: the proposals the caller supports (<c>GET</c>).</summary>
    public const string MyProposals = ApiRoutes.Me.Root + "/proposals";

    /// <summary>Design 8.33.3, moderator: a proposal's description written (<c>PUT</c>) or removed (<c>DELETE</c>).</summary>
    public const string ProposalDescription = ApiRoutes.Prefix + "/moderation/proposals/{id:guid}/description";

    /// <summary>POST, moderator: the server's AI describes the proposal now (design 8.33.3).</summary>
    public const string ProposalAiDescription = ProposalDescription + "/ai";

    /// <summary>POST, moderator: the main committee's conclusions on the bill are looked up on e-seimas and read now (design 8.33.3).</summary>
    public const string BillConclusions = ApiRoutes.Prefix + "/moderation/bills/{number}/conclusions";

    public static string BillConclusionsOf(string number) => $"{ApiRoutes.Prefix}/moderation/bills/{Uri.EscapeDataString(number)}/conclusions";

    public static string ProposalSupportOf(string number, Guid id) => $"{BillByNumber(number)}/proposals/{id:D}/support";

    public static string ProposalDescriptionOf(Guid id) => $"{ApiRoutes.Prefix}/moderation/proposals/{id:D}/description";

    public static string ProposalAiDescriptionOf(Guid id) => ProposalDescriptionOf(id) + "/ai";
    public const string Votes = ApiRoutes.Prefix + "/votes";
    public const string Vote = Votes + "/{id:long}";
    public const string Imports = ApiRoutes.Prefix + "/meta/imports";

    /// <summary>Design 7.2, "What each run brought": the runs of a Vilnius day (<c>?day=yyyy-MM-dd</c>, today without one).</summary>
    public const string ImportLog = Imports + "/log";

    public static string ImportLogOf(DateOnly? day) =>
        day is { } d ? $"{ImportLog}?day={d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}" : ImportLog;

    public static string MpBySlug(string slug) => $"{Mps}/{Uri.EscapeDataString(slug)}";

    public static string MpVotesBySlug(string slug) => $"{MpBySlug(slug)}/votes";

    public static string MpProposalsBySlug(string slug, int? limit = null) =>
        $"{MpBySlug(slug)}/proposals" + (limit is { } n ? $"?limit={n.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "");

    public static string FactionBySlug(string slug) => $"{Factions}/{Uri.EscapeDataString(slug)}";

    public static string CommitteeBySlug(string slug) => $"{Committees}/{Uri.EscapeDataString(slug)}";

    public static string BillByNumber(string number) => $"{Bills}/{Uri.EscapeDataString(number)}";

    public static string BillDebatesByNumber(string number) => $"{BillByNumber(number)}/debates";

    public static string BillMpsByNumber(string number) => $"{BillByNumber(number)}/mps";

    /// <param name="proposal">One the answer is to hold wherever it stands, with all the texts that name it (design 8.33.7).</param>
    public static string BillProposalsByNumber(string number, int? limit = null, Guid? proposal = null) =>
        $"{BillByNumber(number)}/proposals" + (limit is { } n ? $"?limit={n.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "")
        + (proposal is { } id ? $"{(limit is null ? '?' : '&')}proposal={id:D}" : "");

    public static string VoteById(long id) => $"{ApiRoutes.Prefix}/votes/{id.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Design 7.2, moderator: a vote's classification (<c>GET</c>), corrected (<c>PUT</c>: kind, stage, statement) or returned to
    /// the rules' (<c>DELETE</c>: statement).
    /// </summary>
    public const string VoteClassification = ApiRoutes.Prefix + "/moderation/votes/{id:long}/classification";

    public static string VoteClassificationOf(long id) =>
        $"{ApiRoutes.Prefix}/moderation/votes/{id.ToString(System.Globalization.CultureInfo.InvariantCulture)}/classification";

    /// <summary>
    /// Design 8.29.4, moderator: the debate of a vote's agenda item with its summaries (<c>GET</c>), saved (<c>PUT</c>) or
    /// removed (<c>DELETE</c>).
    /// </summary>
    public const string VoteDebate = ApiRoutes.Prefix + "/moderation/votes/{id:long}/debate";

    public static string VoteDebateOf(long id) =>
        $"{ApiRoutes.Prefix}/moderation/votes/{id.ToString(System.Globalization.CultureInfo.InvariantCulture)}/debate";

    /// <summary>Design 8.29.4, moderator: "Kalbos be santraukų", the recent debates without summaries (<c>GET</c>).</summary>
    public const string Debates = ApiRoutes.Prefix + "/moderation/debates";

    /// <summary>Design 8.4, moderator: the entered days of the agenda from today (<c>GET</c>).</summary>
    public const string AgendaEntries = ApiRoutes.Prefix + "/moderation/agenda";

    /// <summary>Design 8.4, moderator: what saving a day's lines would do; stores nothing (<c>POST</c>).</summary>
    public const string AgendaEntryPreview = AgendaEntries + "/preview";

    /// <summary>Design 8.4, moderator: a sitting day's whole entered agenda (<c>PUT</c>), the day as <c>yyyy-MM-dd</c>.</summary>
    public const string AgendaEntryDay = AgendaEntries + "/{day}";

    public static string AgendaEntryDayOf(DateOnly day) =>
        AgendaEntries + "/" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The page where staff enter the agenda ("Seimo darbotvarkė", design 8.3).</summary>
    public const string AgendaEntryPage = "/moderavimas/darbotvarke";

    /// <summary>Design 8.32.2, moderator: the committees, the entered committee days from 7 days back and the latest conclusions (<c>GET</c>).</summary>
    public const string CommitteeWork = ApiRoutes.Prefix + "/moderation/committees";

    /// <summary>Design 8.32.2, moderator: what saving a committee day's lines would do; stores nothing (<c>POST</c>).</summary>
    public const string CommitteeEntryPreview = CommitteeWork + "/preview";

    /// <summary>Design 8.32.2, moderator: a committee day's whole list of bills (<c>PUT</c>), the committee's address and the day.</summary>
    public const string CommitteeEntryDay = CommitteeWork + "/{committee}/{day}";

    public static string CommitteeEntryDayOf(string committee, DateOnly day) =>
        CommitteeWork + "/" + Uri.EscapeDataString(committee) + "/" + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Design 8.32.3, moderator: a main committee's conclusion (<c>PUT</c>), replacing one of the same bill, committee and day.</summary>
    public const string CommitteeConclusion = CommitteeWork + "/conclusion";

    /// <summary>The page where staff enter the committees' agendas and conclusions ("Komitetai", design 8.32.2).</summary>
    public const string CommitteeEntryPage = "/moderavimas/komitetai";
}

/// <summary>Design 8.8, 8.12: bills as people take part on them, positions, arguments, endorsements, reports and moderation.</summary>
public static class AppealRoutes
{
    public const string Appeals = ApiRoutes.Prefix + "/appeals";
    public const string Rules = Appeals + "/rules";
    public const string Record = ApiRoutes.Prefix + "/bills/{number}/record";
    public const string Mine = Record + "/mine";
    public const string History = Record + "/history";

    /// <summary>Design 8.36: the members a signed-in member's text about the bill may mention.</summary>
    public const string People = ApiRoutes.Prefix + "/bills/{number}/people";

    public static string PeopleOf(string number, string? words = null) =>
        $"{ApiRoutes.Prefix}/bills/{Uri.EscapeDataString(number)}/people" + (string.IsNullOrEmpty(words) ? "" : "?words=" + Uri.EscapeDataString(words));

    /// <summary>Public: only the record's description, for the link previews (design 8.13.1).</summary>
    public const string Description = Record + "/description";

    /// <summary>Design 8.13.5: the open bills like this one.</summary>
    public const string Similar = ApiRoutes.Prefix + "/bills/{number}/similar";

    public static string HistoryOf(string number) => RecordOf(number) + "/history";

    public static string DescriptionOf(string number) => RecordOf(number) + "/description";

    public static string SimilarOf(string number) => ApiRoutes.Prefix + "/bills/" + Uri.EscapeDataString(number) + "/similar";

    /// <summary>Design 8.12.3: a moderator's state of a bill, its record for an action, and its description; the AI draft (8.11.4).</summary>
    public const string ModerationBill = ApiRoutes.Prefix + "/moderation/bills/{number}";
    public const string BillRecord = ModerationBill + "/record";
    public const string BillDescription = ModerationBill + "/description";

    /// <summary>Design 8.13: a moderator confirms an AI summary nobody has read, or removes a description.</summary>
    public const string ConfirmDescription = BillDescription + "/confirm";
    public const string RemoveDescription = BillDescription + "/remove";

    /// <summary>Design 8.13.3: a moderator marks a description checked against newer text, with nothing wrong.</summary>
    public const string CheckDescription = BillDescription + "/check";

    /// <summary>Design 8.13.4: a moderator marks a bill "Aktualus" or takes the mark off.</summary>
    public const string BroadInterest = ModerationBill + "/broad-interest";
    public const string Ai = ApiRoutes.Prefix + "/moderation/ai";
    public const string DescriptionDraft = ModerationBill + "/description-draft";

    public static string ModerationBillOf(string number) => $"{ApiRoutes.Prefix}/moderation/bills/{Uri.EscapeDataString(number)}";

    public static string BillRecordOf(string number) => ModerationBillOf(number) + "/record";

    public static string BillDescriptionOf(string number) => ModerationBillOf(number) + "/description";

    public static string ConfirmDescriptionOf(string number) => BillDescriptionOf(number) + "/confirm";

    public static string RemoveDescriptionOf(string number) => BillDescriptionOf(number) + "/remove";

    public static string CheckDescriptionOf(string number) => BillDescriptionOf(number) + "/check";

    public static string BroadInterestOf(string number) => ModerationBillOf(number) + "/broad-interest";

    public static string DescriptionDraftOf(string number) => ModerationBillOf(number) + "/description-draft";

    /// <summary>
    /// "Prašau aprašymo" (design 8.13.2): <c>GET</c> how many asked and whether the caller did; <c>PUT</c> asks, <c>DELETE</c>
    /// takes the ask back (a signed-in member).
    /// </summary>
    public const string DescriptionAsk = ApiRoutes.Prefix + "/bills/{number}/description-ask";

    public static string DescriptionAskOf(string number) => $"{ApiRoutes.Prefix}/bills/{Uri.EscapeDataString(number)}/description-ask";

    public const string Position = Record + "/position";
    public const string Reasons = Record + "/reasons";
    public const string SimilarReasons = Record + "/reasons/similar";
    public const string Endorsement = ApiRoutes.Prefix + "/reasons/{id:guid}/endorsement";

    /// <summary><c>PUT</c>: the author edits it until someone reacts (design 8.2); <c>DELETE</c>: the author withdraws it.</summary>
    public const string Reason = ApiRoutes.Prefix + "/reasons/{id:guid}";
    public const string Reports = ApiRoutes.Prefix + "/reports";
    public const string Flags = Record + "/flags";
    public const string RecordPlanned = ApiRoutes.Prefix + "/moderation/records/{id:guid}/planned";
    public const string HoldRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/hold";
    public const string ReleaseRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/release";

    public static string FlagsOf(string number) => RecordOf(number) + "/flags";

    public const string ModerationQueue = ApiRoutes.Prefix + "/moderation/queue";

    /// <summary>One list of the queue (<see cref="QueueLists"/>): a tab reads only its own (design 8.3).</summary>
    public static string ModerationQueueOf(string list) => ModerationQueue + "?list=" + Uri.EscapeDataString(list);

    /// <summary><c>GET</c>: how many wait in each list of the moderators' tabs (design 8.3); numbers only, moderators only.</summary>
    public const string ModerationCounts = ApiRoutes.Prefix + "/moderation/counts";

    /// <summary><c>GET</c>: "Projektai be aprašymo", where a description is most wanted (design 8.3); moderators only.</summary>
    public const string Undescribed = ApiRoutes.Prefix + "/moderation/undescribed";

    /// <summary><c>GET</c>: "Tikrintini aprašymai", descriptions due a check against newer text, and AI texts nobody has read (design 8.13.3); moderators only.</summary>
    public const string DescriptionChecks = ApiRoutes.Prefix + "/moderation/description-checks";
    public const string MyRestriction = ApiRoutes.Prefix + "/me/writing-restriction";
    public const string ReasonAuthor = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/author";

    public const string RestrictReasonAuthor = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/restrict-author";

    public const string Restrictions = ApiRoutes.Prefix + "/moderation/restrictions";
    public const string LiftRestriction = ApiRoutes.Prefix + "/moderation/restrictions/{id:guid}/lift";
    public const string KeepRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/keep";
    public const string HideRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/hide";

    /// <summary><c>POST</c>: a moderator closes an open record because the bill was rejected or withdrawn (design 8.1 step 6).</summary>
    public const string CloseRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/close";

    /// <summary><c>POST</c>: a moderator undoes such a close; never one made by the Seimas's vote (design 8.1 step 6).</summary>
    public const string ReopenRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/reopen";
    public const string Hidden = ApiRoutes.Prefix + "/moderation/hidden";
    public const string RestoreRecord = ApiRoutes.Prefix + "/moderation/records/{id:guid}/restore";
    public const string RestoreReason = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/restore";
    public const string RecordThreshold = ApiRoutes.Prefix + "/moderation/records/{id:guid}/threshold";

    public const string PublishReason = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/publish";
    public const string HideReason = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/hide";
    public const string MergeReason = ApiRoutes.Prefix + "/moderation/reasons/{id:guid}/merge";

    public static string RecordOf(string number) => $"{ApiRoutes.Prefix}/bills/{Uri.EscapeDataString(number)}/record";

    public static string MineOf(string number) => RecordOf(number) + "/mine";


    public static string PositionOf(string number) => RecordOf(number) + "/position";

    public static string ReasonsOf(string number) => RecordOf(number) + "/reasons";

    /// <summary>
    /// <c>GET</c> one page of a side's arguments (design 8.12.1, owner 2026-11-19): <paramref name="limit"/> of them
    /// (<see cref="Appeals.ReasonLimits"/>) from <paramref name="cursor"/> on.
    /// </summary>
    public static string ReasonPageOf(string number, string side, string? cursor = null, int? limit = null) =>
        ReasonsOf(number) + "?side=" + Uri.EscapeDataString(side)
        + (string.IsNullOrEmpty(cursor) ? "" : "&cursor=" + Uri.EscapeDataString(cursor))
        + (limit is { } n ? "&limit=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

    public static string SimilarReasonsOf(string number) => RecordOf(number) + "/reasons/similar";

    public static string EndorsementOf(Guid reasonId) => $"{ApiRoutes.Prefix}/reasons/{reasonId}/endorsement";

    public static string ReasonOf(Guid reasonId) => $"{ApiRoutes.Prefix}/reasons/{reasonId}";

    /// <summary>
    /// <c>GET /appeals</c> (design 8.12.5): <c>q</c> searches number and title, <c>planned=true</c> keeps those planned soon,
    /// <c>tab=closed</c> lists the closed ones, <c>sort</c> is <c>activity</c> (the default), <c>participants</c>,
    /// <c>arguments</c>, <c>planned</c> or <c>latest</c> (the last activity first; owner, 2026-11-17); <c>limit</c> how many
    /// (<see cref="Appeals.BillListLimits"/>), <c>cursor</c> where to start; <c>mine=true</c> keeps only the bills the signed-in
    /// caller follows ("Mano"); <c>broadInterest=true</c> only those marked "Aktualus" (design 8.13.4).
    /// </summary>
    public static string AppealsList(
        string? search, bool planned, bool closed, string? cursor, string? sort = null, int? limit = null, string? committee = null, bool inCommittee = false,
        bool mine = false, bool broadInterest = false)
    {
        var query = new List<string>();
        if (mine)
        {
            query.Add("mine=true");
        }

        if (broadInterest)
        {
            query.Add("broadInterest=true");
        }

        if (!string.IsNullOrWhiteSpace(committee))
        {
            query.Add("committee=" + Uri.EscapeDataString(committee.Trim()));
        }

        if (inCommittee)
        {
            query.Add("inCommittee=true");
        }

        if (!string.IsNullOrEmpty(sort))
        {
            query.Add("sort=" + Uri.EscapeDataString(sort));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add("q=" + Uri.EscapeDataString(search.Trim()));
        }

        if (planned)
        {
            query.Add("planned=true");
        }

        if (closed)
        {
            query.Add("tab=closed");
        }

        if (!string.IsNullOrEmpty(cursor))
        {
            query.Add("cursor=" + Uri.EscapeDataString(cursor));
        }

        if (limit is { } n)
        {
            query.Add("limit=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return query.Count == 0 ? Appeals : Appeals + "?" + string.Join("&", query);
    }

    /// <summary>A moderation route with the target id filled in.</summary>
    public static string With(string route, Guid id) => route.Replace("{id:guid}", id.ToString(), StringComparison.Ordinal);
}

/// <summary>Header names the API and its clients agree on.</summary>
public static class ApiHeaders
{
    /// <summary>Antiforgery request token header, required on every state-changing call.</summary>
    public const string Antiforgery = "X-XSRF-TOKEN";
}
