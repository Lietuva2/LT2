using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;

namespace Lt2.Api.Contracts.Agenda;

// Design 8.11.1, 8.12.5, 8.7: the agenda page's and the front page's one public, cacheable answer. It holds nothing about the caller: planned items
// and recent stage results with each bill's public numbers, both sides for every bill.

/// <summary>
/// A bill's public numbers (design 8.12.5): both sides with the counts for accounts older than 30 days and the threshold.
/// <c>Id</c> is the bill's record, null while nobody has taken part; <c>Status</c> is <c>open</c>, <c>closed</c> or
/// <c>rejected</c> (taking part closed by the moderators, no numbers shown).
/// </summary>
public sealed record AgendaRecordResponse(Guid? Id, string Status, SideCountsResponse Counts, ThresholdResponse Threshold)
{
    /// <summary>
    /// The number of published arguments, which only the bills' list gives (owner, 2026-11-23: it stands in the row's right column,
    /// after the participants); null in the agenda's and the front page's answer, where it is left out altogether.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Arguments { get; init; }
}

/// <summary>
/// An organisation with a public statement on the bill (design 8.7): its profile's address, name, label and stance
/// (<c>for</c>, <c>against</c>, <c>remarks</c>); never its text and never a count.
/// </summary>
public sealed record AgendaOrganisationResponse(string Slug, string Name, Organisations.OrganisationLabelResponse Label, string Stance);

/// <summary>
/// One planned item. <c>Organisations</c> are those with a public statement on it, ordered as on the bill's page (for,
/// against, remarks; within each, in the order published); none while its record is hidden.
/// </summary>
public sealed record AgendaItemResponse(
    string Number, string Title, string? Stage, bool SetByModerator, string? SourceUrl, AgendaRecordResponse? Record,
    IReadOnlyList<AgendaOrganisationResponse> Organisations, string? PlainTitle = null)
{
    /// <summary>
    /// The Seimas's stage result on the bill on the planned day itself (design 8.7, 8.11.1; owner, 2026-12-01: a sitting day
    /// is followed on one list), the latest when it had more than one; a vote on a group of items counts for each bill of the
    /// group. Null before such a vote and in the bills' list, where it is left out altogether.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgendaSeimasResponse? Seimas { get; init; }

    /// <summary>
    /// The Seimas's latest stage result on the bill, with its stage, when the row's own day has none (design 8.7; owner,
    /// 2026-12-29); null when the Seimas voted no stage of it.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgendaSeimasResponse? LatestSeimas { get; init; }

    /// <summary>The bill's earliest committee day from today, "Komitete planuojama …" (design 8.32.4); null when none is entered.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Parliament.CommitteePlanResponse? Committee { get; init; }

    /// <summary>
    /// The bill's place in the day's agenda (design 8.11.1, "The order within a day"): its line in the entered agenda document,
    /// or the approved agenda, counted from 1, as the latest import or entry put it; null when it has none.
    /// The agenda page's "pagal Seimo darbotvarkę" orders by it (owner, 2026-12-04).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Place { get; init; }

    /// <summary>
    /// Whether the bill is marked "Aktualus" (design 8.13.4), which its row shows and the agenda page's
    /// filter keeps. Left out when it is not.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BroadInterest { get; init; }
}

/// <summary>
/// The Seimas's stage result on a planned bill (design 8.7): the vote, whether it
/// was a consensus, whether its per-MP results are read yet (the totals come with them), and the totals.
/// </summary>
public sealed record AgendaSeimasResponse(long VoteId, bool IsConsensus, bool HasResult, VoteTotalsResponse Totals)
{
    /// <summary>The stage voted on, for a result of another day than the row's; none for the row's own day, whose tag says it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Stage { get; init; }
}

/// <summary>
/// The items planned for one sitting day ("Planuojama …"), in the agenda's order (design 8.11.1, owner 2026-11-18, 2026-12-01):
/// by activity (participants plus published arguments plus followers, design 8.12.5; the number is in no row), then those the
/// Seimas voted on that day, then the place in the day's agenda, then stage (adoption, consideration, presentation), then
/// number.
/// </summary>
/// <param name="Approved">For a day whose agenda the Seimas approved, what the approval added and left out against the draft
/// (design 8.11.1); null for a day not yet approved or that had no draft.</param>
public sealed record AgendaDayResponse(DateOnly Date, IReadOnlyList<AgendaItemResponse> Items, AgendaDayChangesResponse? Approved = null)
{
    /// <summary>
    /// The day's own agenda document on lrs.lt (design 8.11.1, "Darbotvarkė lrs.lt" beside the day; owner, 2026-12-04): the one
    /// its last entry named; null when none.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceUrl { get; init; }
}

/// <summary>A bill named in a day's changes: its number, its official title (when the site knows it) and its readable title.</summary>
public sealed record AgendaBillResponse(string Number, string? Title, string? PlainTitle);

/// <summary>
/// What the Seimas's approval of a day's agenda changed against the draft the site held (design 8.4, 8.11.1): the bills
/// added and those left out, each in number order.
/// </summary>
public sealed record AgendaDayChangesResponse(IReadOnlyList<AgendaBillResponse> Added, IReadOnlyList<AgendaBillResponse> Dropped);

/// <summary>A stage result of the last seven days, with the bill's public numbers.</summary>
public sealed record AgendaVoteResponse(
    long VoteId, string Number, string Title, string? Stage, DateTimeOffset HeldAt, bool IsConsensus, VoteTotalsResponse Totals, string? OfficialNote,
    AgendaRecordResponse? Record, string? PlainTitle = null)
{
    /// <summary>Whether the bill is marked "Aktualus", which its row shows (design 8.13.4); left out when it is not.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool BroadInterest { get; init; }
}

/// <param name="RecentVotes">By Vilnius day, newest day first; within a day in the agenda's order (as the planned items).</param>
/// <param name="AgendaReadAt">When the agenda was last read or entered; null when never.</param>
/// <param name="AgendaSourceUrl">Where it was read from last (each day names its own document, <see cref="AgendaDayResponse.SourceUrl"/>).</param>
public sealed record AgendaResponse(
    IReadOnlyList<AgendaDayResponse> Days, IReadOnlyList<AgendaVoteResponse> RecentVotes, DateTimeOffset? AgendaReadAt, string? AgendaSourceUrl)
{
    /// <summary>"Komitetų posėdžiai" (design 8.32.4): the committee days from today to 14 days ahead with entered bills, by day and start.</summary>
    public IReadOnlyList<Parliament.CommitteeDayResponse> CommitteeDays { get; init; } = [];
}

public static class AgendaRoutes
{
    public const string Agenda = ApiRoutes.Prefix + "/agenda";
}

/// <summary>Design 8.11.1: <c>GET /api/v1/agenda</c>.</summary>
public interface IAgendaApi
{
    Task<ApiResult<AgendaResponse>> GetAgendaAsync(CancellationToken cancellationToken = default);
}
