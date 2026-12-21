using Lt2.Api.Contracts.Parliament;

namespace Lt2.Api.Contracts.Meta;

/// <summary>One data source and its imports.</summary>
/// <param name="Source"><c>seimas-open-data</c>.</param>
/// <param name="LastSuccessAt">When the last successful import finished; the pages show it with the data.</param>
/// <param name="LastRunStatus">The last run's status, one of <see cref="ImportStatuses"/>.</param>
public sealed record ImportSourceResponse(string Source, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastRunAt, string? LastRunStatus);

/// <param name="ParliamentDataInvented">The parliament data was imported from the stand-in: every page says it is invented.</param>
/// <param name="MembersInvented">
/// The accounts hold the demonstration's invented members (design 8.26.5, the trial): every page says that members' sides,
/// arguments and the summaries are invented.
/// </param>
public sealed record ImportsResponse(IReadOnlyList<ImportSourceResponse> Sources, bool ParliamentDataInvented, bool MembersInvented = false);

/// <summary>A sitting named in the import log, with when it started or is planned to start.</summary>
public sealed record ImportLogSittingResponse(long Id, string? Number, DateTimeOffset? At);

/// <summary>
/// One thing a run brought (design 7.2, "What each run brought"): a sitting, a vote or a bill when its kind is about one, a
/// Vilnius day for the approved agenda, the agenda item speeches were given on, or the kind of record another change touched
/// (<c>ImportRecordKinds</c>); <c>Count</c> rows of it (agenda items added to a sitting, for example).
/// </summary>
public sealed record ImportLogItemResponse(
    int Count, ImportLogSittingResponse? Sitting, VoteLink? Vote, BillLink? Bill, DateOnly? Day, ImportLogTopicResponse? Topic, string? Record);

/// <summary>An agenda item named in the import log: its title, its bill's number and its stage as the Seimas gives them.</summary>
public sealed record ImportLogTopicResponse(string Title, string? BillNumber, string? Stage);

/// <param name="Kind">One of <see cref="ImportChangeKinds"/>.</param>
/// <param name="Count">How many, all told.</param>
/// <param name="Items">The first ten things it is about; none for a kind that is only a count.</param>
/// <param name="More">How many more things it is about than <paramref name="Items"/> names.</param>
public sealed record ImportLogChangeResponse(string Kind, int Count, IReadOnlyList<ImportLogItemResponse> Items, int More);

/// <param name="Status">One of <see cref="ImportStatuses"/>: running, succeeded or failed.</param>
/// <param name="Interrupted">A failed run that was cut off (the process stopped) rather than failed by the service.</param>
/// <param name="Forced">Started by an administrator by hand, forcing parts of the walk.</param>
/// <param name="ChangedAnswers">Answers that differed from the one last applied for their request; null for a run from before runs noted
/// what they brought, whose <paramref name="Changes"/> are then all the log knows.</param>
/// <param name="Changes">Data rows added, changed or removed.</param>
/// <param name="Problem">Why a failed run failed, one of <see cref="ImportProblems"/>; null for any other run.</param>
/// <param name="ProblemDetail">The problem's detail (the request and what came back); never the text of a fault of the server.</param>
public sealed record ImportLogRunResponse(
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string Status, bool Interrupted, bool Forced, int Requests, int? ChangedAnswers, int Changes,
    IReadOnlyList<ImportLogChangeResponse> Brought, string? Problem = null, string? ProblemDetail = null);

/// <summary>
/// A read of an e-seimas document that failed or was held (design 7.2): what was read, its address, the sitting day when
/// known, why with the detail, and when (first and last that day, how many times).
/// </summary>
/// <param name="Source">One of <see cref="ReadingSources"/>.</param>
/// <param name="Code">One of <see cref="ReadingProblems"/>.</param>
public sealed record ImportLogProblemResponse(
    DateTimeOffset FirstAt, DateTimeOffset LastAt, int Times, string Source, string Address, DateOnly? Day, string Code, string? Detail);

/// <summary>What a save of a day's agenda entered from e-seimas left: the day's bills, and how many were added, changed, taken off or created.</summary>
public sealed record ImportLogAgendaResponse(int Rows, int Added, int Changed, int Removed, int CreatedBills);

/// <summary>
/// One thing entered from e-seimas (design 7.2), never who: a day's agenda (<c>Day</c>, <c>Agenda</c>; a committee's day's also
/// <c>Committee</c>), a bill's description
/// (<c>Bill</c>, <c>Source</c>) or a debate's summaries (<c>Vote</c>, <c>Source</c>).
/// </summary>
/// <param name="Kind">One of <see cref="ImportLogEntryKinds"/>.</param>
/// <param name="Source">One of <see cref="DescriptionSources"/>: who made the text, a person or an AI agent; null for an agenda or a removal.</param>
public sealed record ImportLogEntryResponse(
    DateTimeOffset At, string Kind, DateOnly? Day, ImportLogAgendaResponse? Agenda, VoteLink? Vote, BillLink? Bill, string? Source,
    CommitteeRefResponse? Committee = null);

/// <summary>
/// The import runs of one Vilnius day, newest first; what was entered from e-seimas that day, newest first; the nearest earlier
/// and later days with runs; the e-seimas reads that failed or were held that day, newest first.
/// </summary>
public sealed record ImportLogResponse(
    DateOnly Day, DateOnly? Previous, DateOnly? Next, IReadOnlyList<ImportLogRunResponse> Runs, IReadOnlyList<ImportLogEntryResponse> Entries,
    IReadOnlyList<ImportLogProblemResponse>? Problems = null);

/// <summary>Design 7.4 <c>GET /api/v1/meta/imports</c>: the last successful import per source.</summary>
public interface IMetaApi
{
    Task<ApiResult<ImportsResponse>> GetImportsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Design 7.2, "What each run brought": <c>GET /api/v1/meta/imports/log?day=yyyy-MM-dd</c>, the Seimas import's runs of a
    /// Vilnius day (today without one) and what each brought.
    /// </summary>
    Task<ApiResult<ImportLogResponse>> GetImportLogAsync(DateOnly? day = null, CancellationToken cancellationToken = default);
}
