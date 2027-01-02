using Lt2.SharedKernel;

namespace Lt2.Appeals.Domain;

/// <summary>
/// Design 8.12 as pure functions: every active bill is open, its record is created when first needed, and moderation acts
/// afterwards. Each check returns the error code a request gets when it breaks the rule, or <c>null</c>.
/// </summary>
internal static class RecordRules
{
    /// <summary>The longest official text's address (<c>record.description_url</c>).</summary>
    public const int DescriptionUrlMaxLength = 500;

    /// <summary>
    /// Whether the site shows the record (its counts, arguments and readable title): open or closed, not hidden by a moderator
    /// (design 8.12.3). Every row of <c>bill_record</c> is the bill's one record, in one of the three statuses (a check
    /// constraint and a unique index stand behind it); <see cref="Application.RecordQueries.Shown"/> is the same rule in a query.
    /// </summary>
    public static bool IsShown(string status) => status != BillRecordStatuses.Rejected;

    /// <summary>
    /// Whether a member may take part on a bill now (design 8.12.1, 6.8): on its open record, or on an active bill that has
    /// no record yet (the record is then created). A closed record, a hidden one (taking part closed by the moderators) and
    /// a finished bill refuse with <c>record.not-open</c>, the last from the moment its final vote is recorded, whether or
    /// not the hourly job has closed the record yet.
    /// </summary>
    /// <param name="recordStatus">The record's status, or null when the bill has none.</param>
    /// <param name="billFinished">The Seimas has finished the bill (its final vote is in the open data).</param>
    public static string? CheckParticipation(string? recordStatus, bool billFinished) =>
        !billFinished && recordStatus is null or BillRecordStatuses.Open ? null : "record.not-open";

    /// <summary>
    /// Whether the Seimas has finished the bill (design 6.8: the same moment for everyone): its record is closed, or its
    /// final vote is recorded.
    /// </summary>
    public static bool IsFinished(string? recordStatus, bool finalVoteRecorded) => recordStatus == BillRecordStatuses.Closed || finalVoteRecorded;

    /// <summary>
    /// How the Seimas finished a bill, for its followers (design 8.11.2, "Seimas baigė svarstyti"), by the rule of
    /// <see cref="IsFinished"/> and the closing job's: a closed record says why and when (an end without a final vote on its
    /// decided day; a final vote on the vote's day, or the close's when the vote is unknown); a bill whose record is not closed
    /// is finished by its final vote, then by a decision the job has still to apply. Null while the bill is not finished. The
    /// days are Vilnius days.
    /// </summary>
    public static BillEnd? EndOf(
        string? recordStatus, string? closedReason, DateOnly? closedDecidedOn, DateTimeOffset? closedAt, DateTimeOffset? finalVoteAt, BillDecision? pending)
    {
        if (recordStatus == BillRecordStatuses.Closed)
        {
            var reason = closedReason ?? ClosingReasons.Vote;
            if (closedDecidedOn is { } decided)
            {
                return new BillEnd(reason, decided);
            }

            return (finalVoteAt ?? closedAt) is { } at ? new BillEnd(reason, VilniusTime.DateOf(at)) : null;
        }

        if (finalVoteAt is { } vote)
        {
            return new BillEnd(ClosingReasons.Vote, VilniusTime.DateOf(vote));
        }

        return pending is not null ? new BillEnd(pending.Reason, VilniusTime.DateOf(pending.HeldAt)) : null;
    }

    /// <summary>A hidden record comes back as it was (design 8.12.3): closed if it had closed, otherwise open.</summary>
    public static string RestoredStatus(DateTimeOffset? closedAt) => closedAt is not null ? BillRecordStatuses.Closed : BillRecordStatuses.Open;

    /// <summary>Only a hidden record can be restored; there is one record per bill, so nothing else on the bill blocks it.</summary>
    public static string? CheckRestore(string status) => status == BillRecordStatuses.Rejected ? null : "moderation.wrong-state";

    /// <summary>
    /// What a moderator may still do on a closed record (design 6.9, "Reports after the final vote"): answer a report with
    /// "Palikti", and correct or remove the description. The record's arguments have their own rule,
    /// <see cref="CheckReasonAction"/>. Everything else on a closed record stays refused; on an open record every action
    /// is allowed here (each has its own checks besides).
    /// </summary>
    public static string? CheckRecordAction(string recordStatus, string action) =>
        recordStatus == BillRecordStatuses.Open || (recordStatus == BillRecordStatuses.Closed && action is "keep" or "describe" or "undescribe")
            ? null
            : "moderation.wrong-state";

    /// <summary>
    /// What a moderator may do with an argument by its record's status (design 6.9): anything on an open record; on a closed
    /// one only hide and restore it, and answer a report on a published one with "Palikti" (publishing a published
    /// argument marks it seen). Publishing a waiting one, merging, and anything on a hidden record are refused.
    /// </summary>
    public static string? CheckReasonAction(string recordStatus, string action, string reasonStatus) =>
        recordStatus == BillRecordStatuses.Open
        || (recordStatus == BillRecordStatuses.Closed && (action is "hide" or "restore" || (action == "publish" && reasonStatus == ReasonStatuses.Published)))
            ? null
            : "moderation.wrong-state";

    /// <summary>
    /// A moderator writes or corrects the description of a bill's open record, or of its closed one (design 8.12.3, 8.13,
    /// 6.9), with a required statement; the text, the official text's address or the readable title (8.13.1) must differ from what is shown.
    /// </summary>
    public static string? CheckDescriptionWrite(string recordStatus, string currentText, string newText, string? statement, string? currentUrl = null, string? newUrl = null, string? currentTitle = null, string? newTitle = null)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return "statement.required";
        }

        if (CheckRecordAction(recordStatus, "describe") is { } refused)
        {
            return refused;
        }

        return currentText == newText && currentUrl == newUrl && AppealRules.NormalisePlainTitle(currentTitle) == AppealRules.NormalisePlainTitle(newTitle) ? "description.unchanged" : null;
    }

    /// <summary>The address stored: trimmed, or null for an empty field, which clears it.</summary>
    public static string? NormaliseDescriptionUrl(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The official text's address a moderator records with a description (design 8.13, decided by the owner on
    /// 2026-11-14): empty, or an <c>https</c> address whose host is <c>lrs.lt</c> or under it, with no user name or password,
    /// at most 500 characters. The same rule as <c>OfficialTextAddress</c> in the API contracts, which the form and the
    /// endpoint apply; a unit test holds the two together.
    /// </summary>
    public static string? CheckDescriptionUrl(string? value)
    {
        var address = NormaliseDescriptionUrl(value);
        if (address is null)
        {
            return null;
        }

        if (!HttpsAddress.TryParse(address, DescriptionUrlMaxLength, out var uri))
        {
            return "description-url.invalid";
        }

        var host = uri.IdnHost;
        return host.Equals("lrs.lt", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lrs.lt", StringComparison.OrdinalIgnoreCase) ? null : "description-url.invalid";
    }

    /// <summary>
    /// The explanatory note's address among a bill's documents as read (design 8.13), kept on the record so that a description made
    /// from it can say so; null without one, or when the description's address rule refuses it.
    /// </summary>
    public static string? ExplanatoryNoteUrl(IEnumerable<BillDocument> documents) =>
        documents.FirstOrDefault(d => d.Kind is BillDocumentKinds.ExplanatoryNote or BillDocumentKinds.EarlierExplanatoryNote)?.Address is { } address && CheckDescriptionUrl(address) is null
            ? NormaliseDescriptionUrl(address)
            : null;

    /// <summary>
    /// The note kept on a record when a description is saved with <paramref name="descriptionUrl"/>: the note at that address, whichever the
    /// server read there (the one kept, or a draft's), since versions of a bill can have notes of their own; otherwise the one kept, or
    /// the last draft's (<paramref name="drafts"/>, newest first).
    /// </summary>
    public static string? NoteOf(string? descriptionUrl, string? kept, IReadOnlyList<string> drafts) =>
        IsFromExplanatoryNote(descriptionUrl, kept) ? kept
            : drafts.FirstOrDefault(d => IsFromExplanatoryNote(descriptionUrl, d)) ?? kept ?? (drafts.Count > 0 ? drafts[0] : null);

    /// <summary>
    /// Whether a description was made from the bill's explanatory note (design 8.13): its address is the one the server read the note
    /// at. An address alone does not tell: e-seimas gives notes, conclusions and agendas the same form ("…/TAK/…").
    /// </summary>
    public static bool IsFromExplanatoryNote(string? descriptionUrl, string? explanatoryNoteUrl) =>
        BillTextAddresses.Same(descriptionUrl, explanatoryNoteUrl);

    /// <summary>The longest source address of a moderator's close (<c>record.closed_source_url</c>): the description's rule.</summary>
    public const int ClosingUrlMaxLength = DescriptionUrlMaxLength;

    /// <summary>
    /// The source a moderator gives when closing a record (design 8.1 step 6, owner 2026-11-19): required, and the rule of the
    /// description's official text (<see cref="CheckDescriptionUrl"/>): an <c>https</c> address on <c>lrs.lt</c> or a host under
    /// it, no user name or password, at most 500 characters.
    /// </summary>
    public static string? CheckClosingUrl(string? value) =>
        NormaliseDescriptionUrl(value) is not null && CheckDescriptionUrl(value) is null ? null : "closing-url.invalid";

    /// <summary>
    /// A moderator closes a record because the Seimas rejected the bill or its initiators withdrew it (design 8.1 step 6, owner
    /// 2026-11-19): a required statement, the reason (<c>rejected</c> or <c>withdrawn</c>), the day of that decision (not after
    /// <paramref name="today"/>, Vilnius) and the source; then only an open record of a bill whose final vote is not recorded
    /// (that one the closing job closes by the vote).
    /// </summary>
    public static string? CheckClose(
        string recordStatus, bool billFinished, string? reason, DateOnly decidedOn, DateOnly today, string? sourceUrl, string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return "statement.required";
        }

        if (reason is null || !ClosingReasons.ByModerator.Contains(reason))
        {
            return "closing.reason";
        }

        if (decidedOn == default)
        {
            return "closing.date-required";
        }

        if (decidedOn > today)
        {
            return "closing.date-future";
        }

        if (CheckClosingUrl(sourceUrl) is { } badUrl)
        {
            return badUrl;
        }

        return recordStatus == BillRecordStatuses.Open && !billFinished ? null : "moderation.wrong-state";
    }

    /// <summary>
    /// A moderator undoes a wrong close (design 8.1 step 6): of a record closed without a final vote, by the job or a moderator, never
    /// one closed by the Seimas's vote, with a required statement.
    /// </summary>
    public static string? CheckReopen(string recordStatus, string? closedReason, string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return "statement.required";
        }

        return MayReopen(recordStatus, closedReason) ? null : "moderation.wrong-state";
    }

    /// <summary>Whether "Atšaukti uždarymą" applies: a closed record whose reason is not the final vote.</summary>
    public static bool MayReopen(string recordStatus, string? closedReason) =>
        recordStatus == BillRecordStatuses.Closed && closedReason is not null && ClosingReasons.WithoutVote.Contains(closedReason);

    /// <summary>
    /// The source a description written in the moderator's form gets: <c>ai</c> when an AI agent wrote and sent it (design
    /// 8.13: nobody has read it, whatever it was before); otherwise <c>ai-draft</c> when it started from a draft, and it stays
    /// <c>ai-draft</c> when a moderator corrects such a description later (design 8.11.4: the label is for the description's
    /// whole life).
    /// </summary>
    public static string SourceOfModeratorText(bool fromDraft, bool writtenByAi, string? currentSource) =>
        writtenByAi ? DescriptionSources.Ai
        : fromDraft || currentSource is DescriptionSources.AiDraft or DescriptionSources.Ai ? DescriptionSources.AiDraft
        : DescriptionSources.Moderator;

    /// <summary>
    /// A moderator confirms an AI summary nobody has read (design 8.13): only an <c>ai</c> description, on an open or a
    /// closed record (owner, 2026-12-22: the job describes finished bills members asked about too). It then becomes <c>ai-draft</c> ("Sukurta DI · taisė žmonės"); the text stays as it is. The note is optional.
    /// </summary>
    public static string? CheckConfirm(string recordStatus, string? descriptionSource) =>
        IsShown(recordStatus) && descriptionSource == DescriptionSources.Ai ? null : "moderation.wrong-state";

    /// <summary>
    /// A moderator removes a description (design 8.13), whatever made it, on an open or a closed record (6.9), with a
    /// required statement; the bill then says it has none, and the summary job never writes it again.
    /// </summary>
    public static string? CheckRemove(string recordStatus, string currentText, string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement))
        {
            return "statement.required";
        }

        return CheckRecordAction(recordStatus, "undescribe") is null && currentText.Length > 0 ? null : "moderation.wrong-state";
    }

    /// <summary>
    /// A bill enters the moderators' queue as "under its threshold and on the agenda" only when someone takes part on it
    /// (design 8.12.2): at least one participant, a planned date, and the threshold not reached.
    /// </summary>
    public static bool UnderThresholdOnAgenda(int participants, bool planned, bool reached) => participants > 0 && planned && !reached;

    /// <summary>
    /// Whether a bill under its threshold on the agenda is in the queue for it (design 8.3, owner 2026-11-26): it is, unless a
    /// moderator kept it ("Palikti") for the same planned date and stage; then it comes back only when the date or the stage
    /// changes, or when it comes near its threshold (<see cref="NearThreshold"/>) after being kept below that.
    /// </summary>
    public static bool UnderThresholdOnAgendaDue(
        int participants, DateOnly? plannedDate, string? plannedStage, bool reached, int threshold,
        DateOnly? keptFor, string? keptStage, int? keptParticipants)
    {
        if (!UnderThresholdOnAgenda(participants, plannedDate is not null, reached))
        {
            return false;
        }

        if (keptFor is null || keptFor != plannedDate || !string.Equals(keptStage, plannedStage, StringComparison.Ordinal))
        {
            return true;
        }

        return NearThreshold(participants, threshold) && !NearThreshold(keptParticipants ?? 0, threshold);
    }

    /// <summary>Near its threshold (design 8.3, owner 2026-11-26): at least half of it.</summary>
    public static bool NearThreshold(int participants, int threshold) => participants * 2L >= threshold;
}

/// <summary>
/// The orders of lists of bills (design 8.12.5, decided 2026-11-14; followers since 2026-11-25, 8.11.2). Activity is the
/// bill's participants on both sides together plus its published arguments plus its followers, a plain sum: the one
/// definition that orders <c>/projektai</c>, a day's bills on the agenda and the front page (8.11.1) and "Projektai be
/// aprašymo" (8.3). No row shows the follower number. Activity, participants and arguments put the most first; the planned
/// date the soonest first; the last activity (owner, 2026-11-17) the latest first, bills without any last. Ties go by
/// activity, then by planned date (soonest first, bills without one last), then by number, so bills with nothing come last,
/// by planned date.
/// </summary>
internal static class BillListRules
{
    public static int Activity(int participants, int arguments, int followers) => participants + arguments + followers;

    public static IReadOnlyList<T> Order<T>(
        IEnumerable<T> items, string sort, Func<T, int> participants, Func<T, int> arguments, Func<T, int> followers, Func<T, DateOnly?> planned,
        Func<T, string> number, Func<T, DateTimeOffset?>? lastActivity = null)
    {
        int ActivityOf(T i) => Activity(participants(i), arguments(i), followers(i));
        var first = sort switch
        {
            BillSorts.Participants => items.OrderByDescending(participants),
            BillSorts.Arguments => items.OrderByDescending(arguments),
            BillSorts.Planned => items.OrderBy(i => planned(i) ?? DateOnly.MaxValue),
            BillSorts.Latest => items.OrderByDescending(i => lastActivity?.Invoke(i) ?? DateTimeOffset.MinValue),
            _ => items.OrderByDescending(ActivityOf),
        };
        return first
            .ThenByDescending(ActivityOf)
            .ThenBy(i => planned(i) ?? DateOnly.MaxValue)
            .ThenBy(number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// "Baigti" (owner, 2026-12-29): the latest decision first, by the day the Seimas decided (<see cref="RecordRules.EndOf"/>)
    /// and not the day the site learned of it, which may be much later; within a day the latest closed first, then by number.
    /// With <paramref name="activity"/> (<see cref="Activity"/>; owner, 2026-12-29) the most active first, and bills of equal
    /// activity in that order.
    /// </summary>
    public static IReadOnlyList<T> OrderClosed<T>(
        IEnumerable<T> items, Func<T, DateOnly?> decidedOn, Func<T, DateTimeOffset?> closedAt, Func<T, string> number, Func<T, int>? activity = null) =>
        items.OrderByDescending(i => activity?.Invoke(i) ?? 0)
            .ThenByDescending(i => decidedOn(i) ?? DateOnly.MinValue)
            .ThenByDescending(i => closedAt(i) ?? DateTimeOffset.MinValue)
            .ThenBy(number, StringComparer.Ordinal)
            .ToList();
}

/// <summary>Design 8.11.4 as pure functions: when a moderator may ask for an AI draft of a description.</summary>
internal static class AiDraftRules
{
    /// <summary>The most text a moderator may paste as the source (the relevant part of the explanatory note).</summary>
    public const int SourceMaxLength = 20_000;

    /// <summary>
    /// The most official text the reader's documents of one bill may hold together to be sent. Far more than a moderator
    /// pastes: a package of bills shares one long note, without which a short bill's own text may not say what changes. Of 53
    /// bills without a description (read 2026-12-30) the longest pair was 190 000 characters, and one note alone 506 000.
    /// </summary>
    public const int ReadMaxLength = 200_000;

    /// <summary>Drafts one moderator may ask for in an hour.</summary>
    public const int PerModeratorPerHour = 20;

    /// <summary>How long a draft counts as the start of a description the moderator then saves.</summary>
    public static readonly TimeSpan DraftValidFor = TimeSpan.FromHours(24);

    /// <summary>
    /// Without a source there is no draft: the assistant never writes from the title alone. A moderator pastes the text,
    /// or leaves the field empty where a reader of the bills' official documents exists (design 8.11.4). Then the hourly limit.
    /// </summary>
    public static string? CheckRequest(string? sourceText, bool canRead, int askedInLastHour)
    {
        if (string.IsNullOrWhiteSpace(sourceText) && !canRead)
        {
            return "draft.source-required";
        }

        if (sourceText?.Length > SourceMaxLength)
        {
            return "draft.source-too-long";
        }

        return askedInLastHour >= PerModeratorPerHour ? "draft.too-many" : null;
    }

    /// <summary>
    /// The documents read for a bill that are sent to the assistant (design 8.13): in the reader's order (the explanatory
    /// note first), each whole and not empty, while together they stay within <see cref="ReadMaxLength"/>; a document
    /// that would pass it is left out, never cut. None left means the text is unavailable.
    /// </summary>
    public static IReadOnlyList<BillDocument> Sendable(IReadOnlyList<BillDocument>? documents)
    {
        var sent = new List<BillDocument>();
        var length = 0;
        foreach (var document in documents ?? [])
        {
            var text = document.Text.Trim();
            if (text.Length == 0 || length + text.Length > ReadMaxLength)
            {
                continue;
            }

            sent.Add(document with { Text = text });
            length += text.Length;
        }

        return sent;
    }

    /// <summary>
    /// The documents of the second try, after the first was "not enough" or lacked the comparison version (design 8.13): the
    /// comparison version with the bill's other <paramref name="documents"/> before it, all that were read, also one the first try had
    /// no room for. When they would pass <see cref="ReadMaxLength"/> together, the bill's text is kept before the explanatory note,
    /// which alone was not enough. Null without a comparison version that can be sent: there is nothing more to show the assistant.
    /// </summary>
    public static IReadOnlyList<BillDocument>? WithComparison(IReadOnlyList<BillDocument> documents, BillDocument? comparison) =>
        comparison is not null && Sendable([comparison, .. documents.OrderBy(d => d.Kind == BillDocumentKinds.BillText ? 0 : 1)]) is { Count: > 0 } sent
            && sent[0].Kind == BillDocumentKinds.Comparison
                ? [.. sent.Skip(1).OrderBy(d => d.Kind == BillDocumentKinds.BillText ? 1 : 0), sent[0]]
                : null;

    /// <summary>
    /// The address of the document an answer rests on (from 1). The comparison version shows the bill's own changes, so an
    /// answer that names it has the address of the bill's version all were read for (<see cref="BillReading.Address"/>), whether
    /// or not its text was sent: the version a description is later compared by. So has one that names an earlier version's
    /// explanatory note, which only adds why the bill was proposed.
    /// </summary>
    public static string? SourceAddress(IReadOnlyList<BillDocument> documents, int source, string? billAddress)
    {
        var named = documents[source - 1];
        return named.Kind is BillDocumentKinds.Comparison or BillDocumentKinds.EarlierExplanatoryNote ? billAddress ?? named.Address : named.Address;
    }

    /// <summary>
    /// A saved description counts as started from a draft only when the moderator asked for one on this bill within
    /// <see cref="DraftValidFor"/>: the label "Sukurta DI · taisė žmonės" cannot be claimed without a draft.
    /// </summary>
    public static string? CheckFromDraft(bool fromDraft, DateTimeOffset? lastDraftOnBill, DateTimeOffset now) =>
        !fromDraft || (lastDraftOnBill is { } at && now - at <= DraftValidFor) ? null : "draft.none";
}
