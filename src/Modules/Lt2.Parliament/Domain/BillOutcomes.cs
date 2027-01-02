using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;

namespace Lt2.Parliament.Domain;

/// <summary>
/// <c>parliament.bill_outcome</c> (design 5.1, 7.2, "How a bill ended"): what e-seimas's own status says became of a bill, from the
/// open data's TAIS projects or the bill's e-seimas page, and when that page was last read. One row per bill; one with no
/// <see cref="Outcome"/> only says that the page was read and named none.
/// </summary>
internal sealed class BillOutcome
{
    public Guid BillId { get; set; }

    /// <summary>One of <see cref="BillOutcomeKinds"/>; null while e-seimas names none.</summary>
    public string? Outcome { get; set; }

    /// <summary>The day of the decision, as e-seimas dates it; set with <see cref="Outcome"/>.</summary>
    public DateOnly? DecidedOn { get; set; }

    /// <summary>The adopted act's number ("XV-1374"); null for any other end, and when e-seimas gives none.</summary>
    public string? ActNumber { get; set; }

    /// <summary>When the outcome was first known here.</summary>
    public DateTimeOffset? FoundAt { get; set; }

    /// <summary>When the bill's e-seimas page was last read.</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>Failed fetches of the page in a row; after <see cref="BillOutcomeRules.MaxAttempts"/> it is not asked for again.</summary>
    public int Attempts { get; set; }
}

/// <summary>How a bill ended, as e-seimas's status says.</summary>
internal static class BillOutcomeKinds
{
    public const string Adopted = "adopted";

    public const string Rejected = "rejected";

    public const string Withdrawn = "withdrawn";
}

/// <summary>A bill's end as one e-seimas status names it (<see cref="BillOutcomeKinds"/>), its day and the adopted act's number.</summary>
internal sealed record StatedOutcome(string Outcome, DateOnly DecidedOn, string? ActNumber);

/// <summary>One line of a bill's e-seimas chronology: its day, what happened and its note (a registration or act number).</summary>
internal sealed record ChronologyEntry(DateOnly Day, string Event, string? Note);

/// <summary>A vote as the outcome rules see it.</summary>
internal sealed record OutcomeVote(long Id, DateTimeOffset HeldAt, string? Wording, VoteKind Kind, BillStage? Stage);

/// <summary>
/// Design 7.2, "How a bill ended" (owner, 2026-12-22): the votes come first and e-seimas's status, which comes hours or days
/// later, confirms or corrects them. Pure.
/// </summary>
internal static partial class BillOutcomeRules
{
    /// <summary>Pages read in one run.</summary>
    public const int PerRun = 30;

    /// <summary>Fetches of one bill's page that may fail in a row before it is left.</summary>
    public const int MaxAttempts = 5;

    public const int ActNumberMaxLength = LegalActRules.NumberMaxLength;

    /// <summary>For how long after its vote a bill's page is asked for again.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>
    /// How often the page of every other bill without an outcome is read: a secret ballot, a withdrawal and a vote the open data
    /// does not have end a bill without a vote that tells of it.
    /// </summary>
    public static readonly TimeSpan OpenAgain = TimeSpan.FromDays(7);

    /// <summary>
    /// For how long an adoption only the status tells of waits for its vote: the open data may bring it later, and a record
    /// closed on it shows how the MPs voted.
    /// </summary>
    public const int DaysForTheVote = 3;

    /// <summary>The job runs hourly: a read a few minutes short of its interval is due.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(30);

    /// <summary>TAIS's words for the event that ended a bill, the same in the open data and on the bill's page.</summary>
    private const string AdoptedEvent = "Priimtas teisės aktas";

    private const string RejectedEvent = "Projektas atmestas";

    private const string WithdrawnEvent = "Projektas atsiimtas";

    private const string RegisteredEvent = "Projektas užregistruotas registre";

    /// <summary>Pages read in one run only for the day the bill was registered.</summary>
    public const int RegistrationsPerRun = 100;

    /// <summary>A page that named no registration, or could not be read, is asked for it again after this.</summary>
    public static readonly TimeSpan RegistrationAgain = TimeSpan.FromDays(7);

    /// <summary>
    /// The day a chronology says the bill was registered: the earliest of its registrations, since every revision ("(2)") is
    /// registered again; null when it names none.
    /// </summary>
    public static DateOnly? RegisteredOn(IReadOnlyList<ChronologyEntry> chronology)
    {
        ArgumentNullException.ThrowIfNull(chronology);
        return chronology.Where(e => e.Event == RegisteredEvent).Select(e => (DateOnly?)e.Day).Min();
    }

    [GeneratedRegex(@"^[IVXLC]+-\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex ActNumber();

    /// <summary>
    /// The end a chronology names: its last line, when that is an adoption, a rejection or a withdrawal. A line after one (a new revision)
    /// means that the bill goes on. A note that is not an act's number is left out.
    /// </summary>
    public static StatedOutcome? Of(IReadOnlyList<ChronologyEntry> chronology)
    {
        ArgumentNullException.ThrowIfNull(chronology);
        return chronology.Count == 0
            ? null
            : chronology[^1] switch
            {
                { Event: AdoptedEvent } e => new StatedOutcome(BillOutcomeKinds.Adopted, e.Day, e.Note is { } n && ActNumber().IsMatch(n) ? n : null),
                { Event: RejectedEvent } e => new StatedOutcome(BillOutcomeKinds.Rejected, e.Day, null),
                { Event: WithdrawnEvent } e => new StatedOutcome(BillOutcomeKinds.Withdrawn, e.Day, null),
                _ => null,
            };
    }

    /// <summary>
    /// Whether a vote may have ended the bill without the site knowing it: an approved motion to reject, or a motion to adopt
    /// that the open data words as no decision.
    /// </summary>
    public static bool MayHaveEnded(string? wording) =>
        VoteRules.IsNoDecisionOnAdoption(wording)
        || (wording is not null && wording.TrimStart().StartsWith("Pritarta", StringComparison.OrdinalIgnoreCase)
            && (wording.Contains("atmesti", StringComparison.OrdinalIgnoreCase) || wording.EndsWith(" laikyti šį įstatymą nepriimtu", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Whether the page of a bill without an outcome is asked for now, by the votes of its last voting day
    /// (<paramref name="lastDay"/>). After a vote that may have ended it (<see cref="MayHaveEnded"/>): every six hours for a
    /// week, then daily for the rest of <see cref="Window"/>, and once however old. After an adoption, which the open data
    /// tells of within days: daily from the seventh day to the end of the window, in case it did not.
    /// </summary>
    public static bool IsDue(IReadOnlyCollection<OutcomeVote> lastDay, DateTimeOffset? checkedAt, int attempts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lastDay);
        if (attempts >= MaxAttempts || lastDay.Count == 0)
        {
            return false;
        }

        var age = now - lastDay.Max(v => v.HeldAt);
        var adopted = lastDay.Any(v => v is { Kind: VoteKind.StageResult, Stage: BillStage.Adoption });
        if (adopted ? age < Week || age > Window : !lastDay.Any(v => MayHaveEnded(v.Wording)))
        {
            return false;
        }

        return checkedAt is not { } last
            || (age <= Window && now - last >= (age > Week ? TimeSpan.FromDays(1) : TimeSpan.FromHours(6)) - Slack);
    }

    /// <summary>
    /// A vote on a ballot paper's text ("dėl slapto balsavimo biuletenio teksto"): on the day of a secret ballot it is the last one
    /// the open data has, and not the one that ended the bill.
    /// </summary>
    public static bool IsOnBallotPaper(string? wording) => wording?.Contains("biuleten", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Whether the page of a bill whose votes do not ask for it (<see cref="IsDue"/>) is read again: once, then every
    /// <see cref="OpenAgain"/>, until it names an outcome.
    /// </summary>
    public static bool IsOpenDue(DateTimeOffset? checkedAt, int attempts, DateTimeOffset now) =>
        attempts < MaxAttempts && (checkedAt is not { } last || now - last >= OpenAgain - Slack);

    /// <summary>
    /// The vote that adopted a bill which e-seimas says was adopted on <paramref name="day"/>, when no vote of that day is
    /// classified as its adoption: the day's last vote on adoption worded "Sprendimas nepriimtas". Null when there is no such
    /// vote or the adoption is known.
    /// </summary>
    public static long? AdoptingVote(DateOnly day, IEnumerable<OutcomeVote> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        var ofDay = votes.Where(v => VilniusTime.DateOf(v.HeldAt) == day).ToList();
        return ofDay.Any(v => v is { Kind: VoteKind.StageResult, Stage: BillStage.Adoption })
            ? null
            : ofDay.Where(v => VoteRules.IsNoDecisionOnAdoption(v.Wording)).OrderBy(v => v.HeldAt).ThenBy(v => v.Id).LastOrDefault()?.Id;
    }
}
