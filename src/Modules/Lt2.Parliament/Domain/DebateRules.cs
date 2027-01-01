using System.Globalization;
using System.Text.RegularExpressions;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Domain;

/// <summary>Where a speaker's card stands on a vote's page (design 8.29.3): its column and what the line above the name says.</summary>
/// <param name="Column">One of <c>DebateColumns</c>.</param>
/// <param name="Basis">One of <c>DebatePlaceBases</c>.</param>
/// <param name="Choice">For the basis <c>ballot</c>, the MP's ballot (<c>BallotChoices</c>); otherwise null.</param>
internal sealed record DebatePlace(string Column, string Basis, string? Choice);

/// <summary>One speech as the rules need it: who spoke and when it began.</summary>
internal sealed record SpeechLine(long? SeimasPersonId, string Name, string? Role, DateTimeOffset? StartsAt, long Id);

/// <summary>A speaker of a debate (design 8.29.1): all of one person's speeches, at their first.</summary>
internal sealed record DebateSpeakerLine(string Key, long? SeimasPersonId, string Name, string? Role, DateTimeOffset? FirstAt, DateTimeOffset? LastAt, int Speeches);

/// <summary>The counted rules of a debate on a vote's page (design 8.29): speakers, their keys and their places.</summary>
internal static partial class DebateRules
{
    /// <summary>A speaker's summary: one to three sentences (design 8.29.2).</summary>
    public const int TextMaxLength = 600;

    public const int SpeakerKeyMaxLength = 220;

    /// <summary>As the description's official text address (design 8.13).</summary>
    public const int StenogramUrlMaxLength = 500;

    /// <summary>How far back "Kalbos be santraukų" looks (design 8.29.4).</summary>
    public const int QueueDays = 30;

    /// <summary>
    /// Since when a summary carries the answer to its question (design 8.29.2, on the trial): an AI's summaries written before
    /// it may be rewritten (<see cref="IsRewritten"/>).
    /// </summary>
    public static readonly DateTimeOffset AnswersSince = new(2026, 12, 22, 12, 30, 0, TimeSpan.Zero);

    private const string MpPrefix = "mp:";

    /// <summary>A summary saying that its speaker asked something.</summary>
    [GeneratedRegex(@"\b(?:pa)?klausė\b|\bteiravosi\b|\bdomėjosi\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Question();

    /// <summary>An MP by their <c>asm_id</c>, anyone else by the name as given (trimmed, inner spaces single).</summary>
    public static string SpeakerKey(long? seimasPersonId, string name) =>
        seimasPersonId is { } id
            ? MpPrefix + id.ToString(CultureInfo.InvariantCulture)
            : DebateSpeakerKeys.OfName(name);

    /// <summary>
    /// The name in the key of someone who is not listed among the debate's speakers (design 8.29.2, "The answer": the open data
    /// leaves out some of the ministers and rapporteurs who answer); null for an MP's key or an empty name.
    /// </summary>
    public static string? NameOf(string key) =>
        key.StartsWith(DebateSpeakerKeys.NamePrefix, StringComparison.Ordinal) && key.Length > DebateSpeakerKeys.NamePrefix.Length
            ? key[DebateSpeakerKeys.NamePrefix.Length..]
            : null;

    /// <summary>
    /// Design 8.29.2, "The answer": an answer is written with who gave it, to a speaker whose own words are summarised, and by
    /// someone else: another of the debate's speakers, or a person the open data does not list, by name. No answer at all is
    /// as good.
    /// </summary>
    public static bool IsReply(string key, string? text, string? reply, string? repliedBy, IReadOnlySet<string> speakers)
    {
        ArgumentNullException.ThrowIfNull(speakers);
        if (string.IsNullOrWhiteSpace(reply) && string.IsNullOrWhiteSpace(repliedBy))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(reply) && !string.IsNullOrWhiteSpace(repliedBy) && !string.IsNullOrWhiteSpace(text)
            && repliedBy != key && repliedBy.Length <= SpeakerKeyMaxLength && (speakers.Contains(repliedBy) || NameOf(repliedBy) is not null);
    }

    /// <summary>
    /// Design 8.29.4, "Rewriting the older summaries": the server writes a debate's summaries again only when an AI wrote them
    /// and no person changed them, before answers stood under their questions, and somebody asked something but no answer is
    /// shown.
    /// </summary>
    public static bool IsRewritten(string source, DateTimeOffset writtenAt, IReadOnlyCollection<(string Text, string? Reply)> summaries)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        return source == DescriptionSources.Ai && writtenAt < AnswersSince
            && summaries.All(s => string.IsNullOrWhiteSpace(s.Reply)) && summaries.Any(s => Question().IsMatch(s.Text));
    }

    /// <summary>
    /// Design 8.29.3, "On one vote": of an agenda item's votes, the one its debate stands on, since what is said is about the
    /// item and not about each amendment or date voted on under it: the stage's result, otherwise the latest vote.
    /// </summary>
    public static T VoteOf<T>(IEnumerable<T> votes, Func<T, (VoteKind Kind, DateTimeOffset HeldAt, long Id)> of) =>
        votes.OrderBy(v => of(v).Kind == VoteKind.StageResult ? 0 : 1).ThenByDescending(v => of(v).HeldAt).ThenByDescending(v => of(v).Id).First();

    /// <summary>
    /// Whether a ballot at the vote says a speaker's side on the item (design 8.29.3): not at a vote on an amendment or another
    /// proposal ("Balsuota dėl pasiūlymo"), where "prieš" is against that alone.
    /// </summary>
    public static bool BallotIsSide(VoteKind kind) => kind != VoteKind.Amendment;

    /// <summary>
    /// The speakers of a debate: one per person, in the order of their first speech (by start, then by the speech's id when
    /// a start is missing), with the post of their latest speech that gives one.
    /// </summary>
    public static IReadOnlyList<DebateSpeakerLine> Speakers(IEnumerable<SpeechLine> speeches) =>
        speeches
            .OrderBy(s => s.StartsAt ?? DateTimeOffset.MaxValue).ThenBy(s => s.Id)
            .GroupBy(s => SpeakerKey(s.SeimasPersonId, s.Name), StringComparer.Ordinal)
            .Select(g => new DebateSpeakerLine(
                g.Key, g.First().SeimasPersonId, g.First().Name.Trim(), g.LastOrDefault(s => !string.IsNullOrWhiteSpace(s.Role))?.Role?.Trim(),
                g.First().StartsAt, g.Max(s => s.StartsAt), g.Count()))
            .ToList();

    /// <summary>What an MP's post in the Seimas's leadership begins with: "Seimo Pirmininkas", "Seimo Pirmininko pavaduotoja".</summary>
    public const string SeimasLeadership = "Seimo Pirminink";

    private const string Seimas = "Lietuvos Respublikos Seimas";

    /// <summary>
    /// The post a presenter's card shows (design 8.29.3): as the open data gives it ("Komiteto pirmininkas, Audito komitetas,
    /// Lietuvos Respublikos Seimas"), without its empty parts and, for an MP, without the Seimas's own name; when nothing is
    /// left, the MP's post in the Seimas's leadership on that day, or null.
    /// </summary>
    public static string? Post(string? given, bool isMp, string? leadership)
    {
        var parts = (given ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !isMp || !p.Equals(Seimas, StringComparison.OrdinalIgnoreCase)).ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : isMp ? leadership : null;
    }

    /// <summary>
    /// Design 8.29.3: the motive the stenogram records decides the column; otherwise an MP's ballot at this vote, for or
    /// against. Someone the open data lists as a presenter ("pranešėjas", no <c>asm_id</c>) stands in "Pristatė", with the post when
    /// it is given; any other MP in "Kiti kalbėtojai", saying they abstained or did not vote, or nothing (a vote without ballots).
    /// </summary>
    /// <param name="motive">One of <c>DebateMotives</c>, or null.</param>
    /// <param name="isMp">The speaker spoke as an MP (has an <c>asm_id</c>); an MP presenting a bill or a committee's conclusion is listed without one.</param>
    /// <param name="ballot">The MP's ballot at this vote (<c>BallotChoices</c>), null when the vote has no ballots or none for them.</param>
    public static DebatePlace Place(string? motive, bool isMp, string? ballot)
    {
        if (motive is DebateMotives.For or DebateMotives.Against)
        {
            return new DebatePlace(motive == DebateMotives.For ? DebateColumns.For : DebateColumns.Against, DebatePlaceBases.Motive, null);
        }

        if (!isMp)
        {
            return new DebatePlace(DebateColumns.Presenter, DebatePlaceBases.Role, null);
        }

        return ballot switch
        {
            BallotChoices.For => new DebatePlace(DebateColumns.For, DebatePlaceBases.Ballot, BallotChoices.For),
            BallotChoices.Against => new DebatePlace(DebateColumns.Against, DebatePlaceBases.Ballot, BallotChoices.Against),
            BallotChoices.Abstain or BallotChoices.DidNotVote => new DebatePlace(DebateColumns.Other, DebatePlaceBases.Ballot, ballot),
            _ => new DebatePlace(DebateColumns.Other, DebatePlaceBases.None, null),
        };
    }

    /// <summary>
    /// The source of a debate's summaries after a save (design 8.29.2, as 8.13): an AI agent's save is <c>ai</c>; a person's
    /// save over an AI text is <c>ai-draft</c>; otherwise <c>moderator</c>.
    /// </summary>
    public static string SourceAfterSave(string? before, bool writtenByAi) =>
        writtenByAi ? DescriptionSources.Ai
        : before is DescriptionSources.Ai or DescriptionSources.AiDraft ? DescriptionSources.AiDraft
        : DescriptionSources.Moderator;

    /// <summary>
    /// The stenogram's address, by the rule of the description's official text (design 8.13): empty, or an <c>https</c>
    /// address whose host is <c>lrs.lt</c> or under it, with no user name or password (no <c>@</c> before the path), no white
    /// space, control characters or backslashes, at most <see cref="StenogramUrlMaxLength"/>. A copy of
    /// <c>OfficialTextAddress.IsAcceptable</c> in the API contracts, which the form and the endpoint apply; a unit test holds the
    /// two together.
    /// </summary>
    public static bool IsStenogramUrl(string? url)
    {
        var address = NormaliseUrl(url);
        if (address is null)
        {
            return true;
        }

        const string Prefix = "https://";
        if (address.Length > StenogramUrlMaxLength || address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\')
            || !address.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var authority = address[Prefix.Length..];
        var end = authority.IndexOfAny(['/', '?', '#']);
        if ((end < 0 ? authority : authority[..end]).Contains('@', StringComparison.Ordinal)
            || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
        {
            return false;
        }

        var host = uri.IdnHost;
        return host.Equals("lrs.lt", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lrs.lt", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What is stored: the trimmed address, or null for an empty field.</summary>
    public static string? NormaliseUrl(string? url) => string.IsNullOrWhiteSpace(url) ? null : url.Trim();
}
