using Lt2.SharedKernel;

namespace Lt2.Parliament;

/// <summary>What one import run did.</summary>
/// <param name="Status">One of <see cref="ImportStatuses"/>: succeeded, failed (the service failed; what was fetched is kept
/// and the next run resumes) or skipped (another import was running).</param>
/// <param name="Changes">Data rows added, changed or removed.</param>
/// <param name="Synthetic">At least one response came from the stand-in, so the data is invented.</param>
public sealed record ImportOutcome(Guid? RunId, string Status, int Requests, int Changes, bool Synthetic, string? Error);

/// <summary>
/// Parts of the import an administrator forces by hand (design 7.2, owner 2026-11-18). A forced part's requests are fetched
/// again however fresh they are; the rest of the walk keeps its own rules. A fetched body that is the one already applied
/// by this parser is still not applied again. The scheduled run forces <see cref="None"/>.
/// </summary>
[Flags]
public enum ImportParts
{
    None = 0,

    /// <summary>The terms, the MP list (members, memberships, contacts) and the sessions.</summary>
    Members = 1,

    /// <summary>Every session's list of sittings, and every sitting's agenda and proceedings, however old.</summary>
    Sittings = 2,

    /// <summary>Every recorded vote's per-MP result, however old. Ballots are matched to the MPs already imported.</summary>
    Votes = 4,

    /// <summary>All of them, in the walk's order (members, sittings, votes): a full re-read, as on an empty database.</summary>
    All = Members | Sittings | Votes,
}

/// <summary>Whether the scheduled import is due, and when the last run (of any kind) started.</summary>
public sealed record ImportDue(bool IsDue, DateTimeOffset? LastStart);

/// <summary>
/// The Seimas open-data import (design 7.2), run by the worker against whatever <c>Seimas:BaseAddress</c> is. Every
/// response is stored raw before it is parsed; upserts are keyed by Seimas identifiers, so running it again changes
/// nothing, and a run that failed half-way is resumed by the next.
/// </summary>
public interface IParliamentImport
{
    /// <summary>Runs the import now, forcing the given parts (<see cref="ImportParts.None"/> for the scheduled run).</summary>
    Task<ImportOutcome> RunAsync(ImportParts force, CancellationToken cancellationToken);

    /// <summary>Design 7.2: every 15 minutes on sitting days, hourly otherwise, at once if it never succeeded.</summary>
    Task<ImportDue> DueAsync(CancellationToken cancellationToken);
}

/// <summary>For the pages: whether the parliament data shown is invented (imported from the stand-in).</summary>
public interface IParliamentDataNotice
{
    /// <summary>True when any stored Seimas response came from the stand-in. Stays true until the parliament schema is
    /// emptied, because parsed rows may come from those responses.</summary>
    Task<bool> IsParliamentDataInventedAsync(CancellationToken cancellationToken);
}

/// <summary>What one agenda read did: one of <see cref="AgendaWatchStatuses"/> (off, succeeded, refused or failed).</summary>
public sealed record AgendaOutcome(string Status, int Rows, int Changes, string? Problem);

/// <summary>
/// One main committee's conclusion the server read (design 8.32.3): its e-seimas document, the bill, the day it is dated when
/// read, what it did (<see cref="ConclusionDocumentStatuses"/>) and why, for a failed one (<see cref="ReadingProblems"/>).
/// </summary>
public sealed record ConclusionOutcome(string DocumentId, string BillNumber, DateOnly? Day, string Status, string? Problem, string? Detail);

/// <summary>
/// Design 8.32.3, "Reading the conclusions": the server reads the main committees' conclusions the import found and saves
/// each as the bill's conclusion. Off (an empty list) while <c>ESeimas:BaseAddress</c> is empty.
/// </summary>
public interface ICommitteeConclusions
{
    Task<IReadOnlyList<ConclusionOutcome>> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One bill's e-seimas page the server read for its status (design 7.2, "How a bill ended"): the bill, the status word, the
/// outcome it named ("adopted", "rejected") if any, and why, for one it could not read (<see cref="ReadingProblems"/>).
/// </summary>
public sealed record BillStatusOutcome(string BillNumber, string? Status, string? Outcome, string? Problem, string? Detail);

/// <summary>
/// Design 7.2, "How a bill ended": the server reads the e-seimas status of the bills whose last vote may have ended them. Off
/// (an empty list) while <c>ESeimas:BaseAddress</c> is empty.
/// </summary>
public interface IBillStatuses
{
    Task<IReadOnlyList<BillStatusOutcome>> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// What became of a debate in a run of the server's debate summaries (design 8.29.4): the vote it is reached by, its status
/// (<see cref="DebateSummaryStatuses"/>) and, when not saved, why (<see cref="DebateAttemptOutcomes"/> or
/// <see cref="ReadingProblems"/>) with a detail.
/// </summary>
public sealed record DebateSummaryOutcome(long VoteId, string Status, string? Problem, string? Detail);

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram": the server summarises the debates "Kalbos be santraukų" lists from their
/// sittings' stenograms. Off (an empty list) while <c>ESeimas:BaseAddress</c> is empty, no AI provider is configured or
/// <c>Ai:SummariesPerDay</c> is 0.
/// </summary>
public interface IDebateSummaryRun
{
    Task<IReadOnlyList<DebateSummaryOutcome>> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// What became of a proposal in a run of the server's proposal descriptions (design 8.33.3): how the try ended
/// (<c>saved</c>, <c>not-enough</c>, <c>no-text</c>, <c>too-long</c>, <c>failed</c>) and why, for a document it could not read.
/// </summary>
public sealed record ProposalDescriptionOutcome(Guid ProposalId, string BillNumber, string Outcome, string? Detail);

/// <summary>
/// Design 8.33.3: the server describes open proposals from their e-seimas documents. Off (an empty list) while
/// <c>ESeimas:BaseAddress</c> is empty, no AI provider is configured or <c>Ai:ProposalsPerDay</c> is 0.
/// </summary>
public interface IProposalDescriptionRun
{
    Task<IReadOnlyList<ProposalDescriptionOutcome>> RunAsync(CancellationToken cancellationToken);
}

/// <summary>Design 8.33.3: a moderator writes, corrects or removes a proposal's description; audited, never the text.</summary>
public interface IProposalDescriptions
{
    Task<Result<Unit>> WriteAsync(Guid proposalId, string? title, string? text, StaffActor moderator, CancellationToken cancellationToken);

    Task<Result<Unit>> RemoveAsync(Guid proposalId, StaffActor moderator, CancellationToken cancellationToken);
}

/// <summary>
/// Design 8.33.3: the server's AI describes one proposal now, because a moderator asked; audited. Refused with
/// <c>proposal-ai.off</c> while <see cref="IProposalDescriptionRun"/> is off, and <c>proposal-ai.limit</c> once the day's number is used up.
/// </summary>
public interface IProposalAiDescriptions
{
    Task<Result<Unit>> DescribeAsync(Guid proposalId, StaffActor moderator, CancellationToken cancellationToken);
}

/// <summary>The main committee's conclusions on a bill the site knows, and how many of them are read.</summary>
public sealed record BillConclusionsFound(int Found, int Read);

/// <summary>
/// Design 8.33.3: the main committee's conclusions on one bill are looked up on e-seimas and read now, because a moderator asked;
/// audited. Refused with <c>conclusions.off</c> while <see cref="ICommitteeConclusions"/> is off, <c>conclusions.busy</c> while
/// another run reads them, and <c>conclusions.not-fetched</c> when e-seimas did not give them all.
/// </summary>
public interface IBillConclusions
{
    Task<Result<BillConclusionsFound>> LookUpAsync(string billNumber, StaffActor moderator, CancellationToken cancellationToken);
}

/// <summary>One draft agenda document the server read: its address, the day it names (if it could tell), what it did
/// (<see cref="AgendaDocumentStatuses"/>) and why, for a held or failed one (<see cref="ReadingProblems"/>, with its detail).</summary>
public sealed record AgendaDocumentOutcome(string Address, DateOnly? Day, string Status, string? Problem, string? Detail = null);

/// <summary>
/// Design 8.4, "Reading the draft agenda": the server reads each upcoming sitting day's draft agenda document on e-seimas
/// and saves the day as staff's entry would, after the same checks the browser skill makes. Off while
/// <c>ESeimas:BaseAddress</c> is empty.
/// </summary>
public interface IAgendaDocuments
{
    Task<IReadOnlyList<AgendaDocumentOutcome>> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The agenda watcher (design 8.4, 6.8): reads the upcoming plenary agenda from lrs.lt (or the local stand-in), keeps
/// the page raw (once per distinct page, for 90 days after its last fetch, design 5.1), and updates the planned dates. A page it
/// cannot read changes nothing and is logged as an error.
/// </summary>
public interface IAgendaWatch
{
    Task<AgendaOutcome> RunAsync(CancellationToken cancellationToken);
}