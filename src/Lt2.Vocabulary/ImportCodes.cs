// The statuses of the Seimas import and of the agenda watcher (design 7.2, 8.4): stored in parliament.import_run, read by the
// jobs, and sent by GET /api/v1/meta/imports (design 7.4) as the last run's status.
namespace Lt2.Vocabulary;

/// <summary>The status of one Seimas import run, as stored and as <c>GET /api/v1/meta/imports</c> carries it.</summary>
public static class ImportStatuses
{
    /// <summary>Started and not finished; a run still running while another holds the lock was cut off and is failed.</summary>
    public const string Running = "running";

    public const string Succeeded = "succeeded";

    /// <summary>The service failed; what was fetched is kept and the next run resumes.</summary>
    public const string Failed = "failed";

    /// <summary>Another import was running, so this one did not start (never stored).</summary>
    public const string Skipped = "skipped";
}

/// <summary>What one read of the agenda watcher did (design 8.4).</summary>
public static class AgendaWatchStatuses
{
    /// <summary>Not configured (<c>Agenda:BaseAddress</c> is empty).</summary>
    public const string Off = "off";

    public const string Succeeded = "succeeded";

    /// <summary>The page was read but its layout is not the one the parser knows; nothing changed.</summary>
    public const string Refused = "refused";

    /// <summary>The page could not be fetched, or held no rows.</summary>
    public const string Failed = "failed";
}

/// <summary>
/// What one import run changed in the site's data (design 7.2, "What each run brought"): stored in
/// <c>parliament.import_change</c>, sent by <c>GET /api/v1/meta/imports/log</c> and shown on <c>/seimo-duomenys</c>.
/// </summary>
public static class ImportChangeKinds
{
    /// <summary>A sitting the open data lists for the first time (usually one planned ahead).</summary>
    public const string SittingListed = "sitting-listed";

    /// <summary>A sitting's start was given (it began).</summary>
    public const string SittingStarted = "sitting-started";

    /// <summary>A sitting's end was given.</summary>
    public const string SittingEnded = "sitting-ended";

    /// <summary>Items a sitting's agenda lists that it did not list before.</summary>
    public const string AgendaAdded = "agenda-added";

    /// <summary>Items a sitting's agenda stopped listing.</summary>
    public const string AgendaRemoved = "agenda-removed";

    /// <summary>A vote the proceedings give for the first time.</summary>
    public const string VoteAdded = "vote-added";

    /// <summary>A vote's per-MP results were read for the first time.</summary>
    public const string VoteResult = "vote-result";

    /// <summary>A bill the site did not know (from an agenda, the proceedings or the TAIS projects).</summary>
    public const string BillAdded = "bill-added";

    /// <summary>Speeches the proceedings list for the first time.</summary>
    public const string Speeches = "speeches";

    /// <summary>Changes to the terms, the MPs, their memberships and contacts, or the sessions.</summary>
    public const string Members = "members";

    /// <summary>A day's approved agenda changed the day's planned bills (design 8.4).</summary>
    public const string ApprovedAgenda = "approved-agenda";

    /// <summary>Any other change: a bill's title or link, an agenda item's stage, a vote's totals or wording; noted by the
    /// kind of record it changed (<see cref="ImportRecordKinds"/>).</summary>
    public const string Other = "other";
}

/// <summary>
/// The kind of record an <see cref="ImportChangeKinds.Other"/> change was made to, named in the public log (design 7.2, "What
/// each run brought"), so a change repeated on every run shows what it touches.
/// </summary>
public static class ImportRecordKinds
{
    public const string Sitting = "sitting";

    public const string AgendaItem = "agenda-item";

    public const string Vote = "vote";

    public const string Bill = "bill";

    public const string Speech = "speech";

    /// <summary>A planned day's row of the agenda (design 8.4).</summary>
    public const string PlannedItem = "planned-item";

    /// <summary>A committee's sitting from the open data's events (design 8.32.1).</summary>
    public const string CommitteeSitting = "committee-sitting";

    /// <summary>A proposal made to a bill, from data.gov.lt (design 7.2).</summary>
    public const string Proposal = "proposal";

    /// <summary>An act the Seimas adopted, from the Register of Legal Acts (design 7.2).</summary>
    public const string LegalAct = "legal-act";

    /// <summary>How a bill ended, as e-seimas's status says (design 7.2).</summary>
    public const string BillOutcome = "bill-outcome";

    /// <summary>Any record not named above.</summary>
    public const string Record = "record";
}

/// <summary>
/// What staff and the moderators' AI agent entered from e-seimas, shown in the same public log between the import's runs
/// (design 7.2, "What each run brought"): sent by <c>GET /api/v1/meta/imports/log</c>.
/// </summary>
public static class ImportLogEntryKinds
{
    /// <summary>A sitting day's agenda entered from its e-seimas document (design 8.4).</summary>
    public const string AgendaEntered = "agenda-entered";

    /// <summary>A main committee's day's agenda entered from its lrs.lt page (design 8.32.2).</summary>
    public const string CommitteeAgendaEntered = "committee-agenda-entered";

    /// <summary>A bill's first description (design 8.13).</summary>
    public const string DescriptionWritten = "description-written";

    /// <summary>A bill's description replaced by another text.</summary>
    public const string DescriptionChanged = "description-changed";

    /// <summary>A bill's description removed.</summary>
    public const string DescriptionRemoved = "description-removed";

    /// <summary>The summaries of a debate saved from the sitting's stenogram (design 8.29).</summary>
    public const string DebateSummaries = "debate-summaries";
}

/// <summary>What the server did with one sitting day's draft agenda document (design 8.4, "Reading the draft agenda").</summary>
public static class AgendaDocumentStatuses
{
    /// <summary>The day was saved from the document.</summary>
    public const string Saved = "saved";

    /// <summary>The document is the same as at its last read: nothing to do.</summary>
    public const string Unchanged = "unchanged";

    /// <summary>Read, but a check failed (a refused line, a bill not read, too many taken off); the day stays as it was.</summary>
    public const string Held = "held";

    /// <summary>The Seimas has approved the day; the open data's approved agenda decides it.</summary>
    public const string Approved = "approved";

    /// <summary>The day is past, or further ahead than a day can be entered.</summary>
    public const string OutOfRange = "out-of-range";

    /// <summary>The document could not be fetched, or is not a sitting agenda the parser knows.</summary>
    public const string Failed = "failed";
}

/// <summary>
/// Why a failed run of the Seimas import failed (design 7.2, "What each run brought"), as <c>/seimo-duomenys</c> shows it under
/// the run. An interrupted run (the process stopped) has none.
/// </summary>
public static class ImportProblems
{
    /// <summary>The open data gave no usable answer after its retries; the detail names the request and what came back.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>An answer came but could not be read (its layout changed); the detail is the parser's note.</summary>
    public const string Unreadable = "unreadable";

    /// <summary>Everything else was read, but some answers could not be; the detail names their requests.</summary>
    public const string SomeUnreadable = "some-unreadable";

    /// <summary>A fault of the server itself (the database, a bug): shown without its text, which is not for a public page.</summary>
    public const string Internal = "internal";
}

/// <summary>What the server reads from e-seimas whose problems <c>/seimo-duomenys</c> lists (design 7.2).</summary>
public static class ReadingSources
{
    /// <summary>A sitting day's draft agenda document (design 8.4, "Reading the draft agenda").</summary>
    public const string AgendaDocument = "agenda-document";

    /// <summary>A main committee's conclusion (design 8.32.3, "Reading the conclusions").</summary>
    public const string CommitteeConclusion = "committee-conclusion";

    /// <summary>A bill's official texts for its AI description: its text and its explanatory note (design 8.13).</summary>
    public const string BillText = "bill-text";

    /// <summary>A sitting's stenogram, for its debates' summaries (design 8.29.4).</summary>
    public const string Stenogram = "stenogram";

    /// <summary>A proposal's document, for its short description (design 8.33.3).</summary>
    public const string ProposalText = "proposal-text";

    /// <summary>A bill's e-seimas page, for its status (design 7.2, "How a bill ended").</summary>
    public const string BillStatus = "bill-status";
}

/// <summary>
/// Why a read of an e-seimas document failed or was held (design 8.4, "Reading the draft agenda"), as <c>/seimo-duomenys</c>
/// lists it with its detail.
/// </summary>
public static class ReadingProblems
{
    /// <summary>The document search failed; the detail says how (an HTTP status, no answer, no form, no results table).</summary>
    public const string SearchFailed = "search-failed";

    /// <summary>The document could not be fetched, or not whole; the detail says how.</summary>
    public const string FetchFailed = "fetch-failed";

    /// <summary>A bill's page has no status or no chronology where they were; the detail is the status, when there is one.</summary>
    public const string NoStatus = "no-status";

    /// <summary>No heading with the sitting day: not a sitting agenda, or the layout changed.</summary>
    public const string NoHeading = "no-heading";

    /// <summary>No table rows: the text has not loaded, or the layout changed.</summary>
    public const string NoRows = "no-rows";

    /// <summary>The document names another day than the one it was found or entered for; the detail is the day it names.</summary>
    public const string OtherDay = "other-day";

    /// <summary>Rows, but no bill in them.</summary>
    public const string NoBills = "no-bills";

    /// <summary>The entry refuses some lines; the detail is how many.</summary>
    public const string RefusedLines = "refused-lines";

    /// <summary>The entry reads another number of bills than the document lists; the detail is "read/listed".</summary>
    public const string CountDiffers = "count-differs";

    /// <summary>More than a third of the day's earlier bills would leave it; the detail is "taken off/earlier".</summary>
    public const string TooManyRemoved = "too-many-removed";

    /// <summary>The entry refused the day as a whole; the detail is its problem code.</summary>
    public const string Refused = "refused";

    /// <summary>A conclusion's committee is not a current committee; the detail is the name read.</summary>
    public const string NoCommittee = "no-committee";

    /// <summary>A conclusion names another bill than the one it is listed for; the detail is the number it names.</summary>
    public const string OtherBill = "other-bill";

    /// <summary>A conclusion without its date.</summary>
    public const string NoDate = "no-date";

    /// <summary>A conclusion whose decision is not one of the three (pritarti, grąžinti tobulinti, atmesti).</summary>
    public const string NoDecision = "no-decision";

    /// <summary>A conclusion without its vote ("bendru sutarimu" or the numbers), or with numbers out of range.</summary>
    public const string NoResult = "no-result";

    /// <summary>
    /// A bill's related documents could not be listed from its e-seimas page; the detail says how (an HTTP status, no answer,
    /// <c>no-form</c>: the page has no form, <c>no-list</c>: the answer is not the list).
    /// </summary>
    public const string NoRelated = "no-related";

    /// <summary>A bill's e-seimas page gives no registration number, or another bill's; the detail is the number it gives.</summary>
    public const string NoBillNumber = "no-bill-number";

    /// <summary>The stenogram holds no part for an agenda item's bill and stage; the detail is the bill's number.</summary>
    public const string NoPart = "no-part";
}

/// <summary>How the server's last try at an agenda item's debate summaries ended (design 8.29.4, <c>debate_attempt</c>).</summary>
public static class DebateAttemptOutcomes
{
    /// <summary>Saved by the system.</summary>
    public const string Saved = "saved";

    /// <summary>The stenogram holds no part for the item (or the item has no bill): tried again the next day.</summary>
    public const string NoPart = "no-part";

    /// <summary>The provider said the part does not hold the item: tried again after seven days.</summary>
    public const string NotFound = "not-found";

    /// <summary>The provider failed or gave no usable answer, or the save was refused: tried again the next day.</summary>
    public const string Failed = "failed";

    /// <summary>
    /// The stenogram shows that nobody the open data lists spoke on the item: they had put their names down, and were absent or
    /// gave up the floor. The item has no debate then (design 8.29.1), and is not tried again.
    /// </summary>
    public const string NobodySpoke = "nobody-spoke";

    /// <summary>A moderator removed the item's summaries: the server writes none again, whatever a try under way comes to.</summary>
    public const string Removed = "removed";
}

/// <summary>What became of an agenda item in a run of the debate summaries (design 8.29.4).</summary>
public static class DebateSummaryStatuses
{
    public const string Saved = "saved";

    /// <summary>Its sitting's stenogram is not published yet, or could not be fetched: tried again next run.</summary>
    public const string Waiting = "waiting";

    /// <summary>Not saved; waits as its <see cref="DebateAttemptOutcomes"/> says.</summary>
    public const string Failed = "failed";

    /// <summary>Nothing to summarise: nobody listed spoke (<see cref="DebateAttemptOutcomes.NobodySpoke"/>).</summary>
    public const string NobodySpoke = "nobody-spoke";
}

/// <summary>Where a main committee's conclusion found in the open data stands (design 8.32.3, "Reading the conclusions").</summary>
public static class ConclusionDocumentStatuses
{
    /// <summary>Not read yet, or its fetch failed and it is tried again.</summary>
    public const string Pending = "pending";

    /// <summary>Read and saved as the bill's conclusion.</summary>
    public const string Saved = "saved";

    /// <summary>Read, but older than a conclusion can be entered, or only on proposals to the bill: nothing to save.</summary>
    public const string Skipped = "skipped";

    /// <summary>Could not be read or matched; noted for <c>/seimo-duomenys</c>, not tried again.</summary>
    public const string Failed = "failed";
}
