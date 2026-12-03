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
/// Vilnius day for the approved agenda; <c>Count</c> rows of it (agenda items added to a sitting, for example).
/// </summary>
public sealed record ImportLogItemResponse(int Count, ImportLogSittingResponse? Sitting, VoteLink? Vote, BillLink? Bill, DateOnly? Day);

/// <param name="Kind">One of <see cref="ImportChangeKinds"/>.</param>
/// <param name="Count">How many, all told.</param>
/// <param name="Items">The first ten things it is about; none for a kind that is only a count.</param>
/// <param name="More">How many more things it is about than <paramref name="Items"/> names.</param>
public sealed record ImportLogChangeResponse(string Kind, int Count, IReadOnlyList<ImportLogItemResponse> Items, int More);

/// <param name="Status">One of <see cref="ImportStatuses"/>: running, succeeded or failed.</param>
/// <param name="Interrupted">A failed run that was cut off (the process stopped) rather than failed by the service.</param>
/// <param name="Forced">Started by an administrator by hand, forcing parts of the walk.</param>
/// <param name="ChangedAnswers">Answers that differed from the one last applied for their request.</param>
/// <param name="Changes">Data rows added, changed or removed.</param>
public sealed record ImportLogRunResponse(
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string Status, bool Interrupted, bool Forced, int Requests, int ChangedAnswers, int Changes,
    IReadOnlyList<ImportLogChangeResponse> Brought);

/// <summary>The import runs of one Vilnius day, newest first; the nearest earlier and later days with runs.</summary>
public sealed record ImportLogResponse(DateOnly Day, DateOnly? Previous, DateOnly? Next, IReadOnlyList<ImportLogRunResponse> Runs);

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
