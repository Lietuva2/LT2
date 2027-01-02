using System.Globalization;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.Domain;

/// <summary>
/// A committee's sitting as the open data's list of committee sittings gives it (design 8.32.1): one per sitting and committee.
/// A joint sitting of two committees is a row of each, with the same <see cref="SeimasId"/>.
/// </summary>
internal sealed class CommitteeSitting
{
    public Guid Id { get; set; }

    /// <summary>The sitting's identifier in the open data (<c>posėdžio_id</c>), also its lrs.lt agenda page's <c>p_event_id</c>.</summary>
    public long SeimasId { get; set; }

    public Guid BodyId { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    /// <summary>The end its agenda plans (the latest end of its items), or null.</summary>
    public DateTimeOffset? EndsAt { get; set; }

    /// <summary>The room as the list gives it (its room and place), or null.</summary>
    public string? Room { get; set; }

    /// <summary>The title as listed ("Biudžeto ir finansų komiteto posėdis").</summary>
    public string Title { get; set; } = "";

    public bool Closed { get; set; }

    public bool Remote { get; set; }

    public bool Extraordinary { get; set; }

    /// <summary>The title says it is called off ("(ATŠAUKTA)"): its day's bills come off that committee's day (design 8.32.2).</summary>
    public bool Cancelled { get; set; }

    /// <summary>How many items its latest agenda lists; null until the agenda is read (design 8.32.2), 0 while it is not drawn up.</summary>
    public int? AgendaItems { get; set; }

    /// <summary>
    /// The bills its latest agenda lists with this committee as the main one, as the lines a committee's day is entered with
    /// (<c>number | stage | title</c>, one per line, <see cref="CommitteeAgendaRules.Line"/>); null until the agenda is read.
    /// </summary>
    public string? AgendaLines { get; set; }

    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>When a sitting ahead stopped being listed (moved); null while it is listed or once it is past.</summary>
    public DateTimeOffset? GoneAt { get; set; }
}

/// <summary>
/// A committee's sitting that is over, for the bills its agenda had (design 8.32.2): the open data keeps the whole term's, and each is read once after its
/// day. Only what the reading needs; the sittings the site shows are <see cref="CommitteeSitting"/>.
/// </summary>
internal sealed class PastCommitteeSitting
{
    public long SeimasId { get; set; }

    public Guid BodyId { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    /// <summary>When its agenda was read after the sitting; null until then.</summary>
    public DateTimeOffset? ReadAt { get; set; }

    /// <summary>When it last could not be read; null once it is. It is asked for again <see cref="CommitteeSittingRules.PastRetry"/> after, and never holds up the others.</summary>
    public DateTimeOffset? FailedAt { get; set; }
}

/// <summary>A committee that had the bill on a sitting's agenda (design 8.32.2), as its main committee or beside it.</summary>
internal sealed class BillCommittee
{
    public Guid BillId { get; set; }

    public Guid BodyId { get; set; }

    /// <summary>The agenda of its latest sitting with the bill says it is the main one.</summary>
    public bool Main { get; set; }

    /// <summary>The start of that sitting.</summary>
    public DateTimeOffset SittingAt { get; set; }
}

/// <summary>A bill on a committee's day as its main committee, entered by staff or read from its agenda (design 8.32.2).</summary>
internal sealed class CommitteeItem
{
    public Guid Id { get; set; }

    public Guid BodyId { get; set; }

    public DateOnly Day { get; set; }

    public Guid BillId { get; set; }

    /// <summary>The stage code (<c>ParliamentCodes</c> stage) or null when the line named none.</summary>
    public string? Stage { get; set; }

    /// <summary>The bill's 1-based line in the save that last listed it: the day's bills keep the agenda's order.</summary>
    public int Position { get; set; }

    public string SourceUrl { get; set; } = "";

    public Guid EntryId { get; set; }

    public DateTimeOffset FirstSeen { get; set; }

    public DateTimeOffset? GoneAt { get; set; }
}

/// <summary>Every saved committee day, kept as sent by staff or as read by the server (design 8.32.2).</summary>
internal sealed class CommitteeEntry
{
    public Guid Id { get; set; }

    public Guid BodyId { get; set; }

    public DateOnly Day { get; set; }

    public string SourceUrl { get; set; } = "";

    public string Body { get; set; } = "";

    public DateTimeOffset EnteredAt { get; set; }

    /// <summary>The staff member who saved it; null when the server read it from the committee sittings' agendas (design 8.32.2).</summary>
    public Guid? EnteredBy { get; set; }

    public int Rows { get; set; }

    public int Added { get; set; }

    public int Changed { get; set; }

    public int Removed { get; set; }

    public int CreatedBills { get; set; }
}

/// <summary>The main committee's conclusion on a bill (design 8.32.3), one per bill, committee and day.</summary>
internal sealed class CommitteeConclusion
{
    public Guid Id { get; set; }

    public Guid BillId { get; set; }

    public Guid BodyId { get; set; }

    public DateOnly Day { get; set; }

    /// <summary>One of <c>CommitteeDecisions</c>.</summary>
    public string Decision { get; set; } = "";

    public bool Consensus { get; set; }

    public int? VotesFor { get; set; }

    public int? VotesAgainst { get; set; }

    public int? VotesAbstain { get; set; }

    public string SourceUrl { get; set; } = "";

    public DateTimeOffset EnteredAt { get; set; }

    /// <summary>The staff member who entered it; null when the server read it from e-seimas (design 8.32.3).</summary>
    public Guid? EnteredBy { get; set; }
}

/// <summary>A committee of the term, by its name as the memberships give it ("Biudžeto ir finansų komitetas").</summary>
internal sealed record CommitteeName(Guid Id, string Name);

/// <summary>Which committees a listed sitting is of, and what its title says of it.</summary>
internal sealed record CommitteeSittingMatch(IReadOnlyList<Guid> Committees, bool Closed, bool Remote, bool Extraordinary, bool Cancelled);

/// <summary>
/// Design 8.32.1: which of the listed committee and commission sittings are committee sittings, and of which committees. Pure.
/// </summary>
internal static class CommitteeSittingRules
{
    private const string Nominative = "komitetas";
    private const string Genitive = "komiteto";

    /// <summary>The most agendas of sittings that are over one run reads.</summary>
    public const int PastPerRun = 100;

    /// <summary>After so many of them that could not be read, a run asks for no more.</summary>
    public const int PastFailures = 3;

    /// <summary>A past agenda that could not be read is asked for again after this.</summary>
    public static readonly TimeSpan PastRetry = TimeSpan.FromDays(1);

    /// <summary>
    /// The committees whose sitting a listed one is: its title holds "posėd" (posėdis, posėdžio), and it is the sitting of the
    /// committee it is listed under (<paramref name="listedUnder"/>, null for a commission) and of every committee its title
    /// names in the genitive (the name's last word "komitetas" read as "komiteto"), case ignored, so a joint sitting listed under
    /// one committee is each one's. A subcommittee's sitting ("pakomitetis"), a hearing or a meeting is no committee's. Null when
    /// it is no committee's sitting.
    /// </summary>
    public static CommitteeSittingMatch? Match(string title, Guid? listedUnder, IEnumerable<CommitteeName> committees)
    {
        ArgumentNullException.ThrowIfNull(committees);
        var text = Fold(title);
        if (!text.Contains("posėd", StringComparison.Ordinal) || text.Contains("pakomite", StringComparison.Ordinal))
        {
            return null;
        }

        var named = committees
            .Where(c => GenitiveOf(c.Name) is { } genitive && ContainsWord(text, Fold(genitive)))
            .Select(c => c.Id);
        var found = (listedUnder is { } unit ? named.Prepend(unit) : named).Distinct().ToList();
        if (found.Count == 0)
        {
            return null;
        }

        return new CommitteeSittingMatch(
            found,
            Closed: text.Contains("uždar", StringComparison.Ordinal),
            Remote: text.Contains("nuotolin", StringComparison.Ordinal),
            Extraordinary: text.Contains("neeilin", StringComparison.Ordinal),
            Cancelled: text.Contains("atšauk", StringComparison.Ordinal));
    }

    /// <summary>A committee's name in the genitive: its last word "komitetas" as "komiteto"; null for a name that is no committee's.</summary>
    public static string? GenitiveOf(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(Nominative, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^Nominative.Length] + Genitive
            : null;
    }

    /// <summary>
    /// The room: the list's room and place together ("Konstitucijos salė" and "I r. 2 a."), the place alone when it already holds
    /// the room ("Lietuvos Tarybos salė" and "I r. Lietuvos Tarybos salė"), or null.
    /// </summary>
    public static string? Room(string? room, string? place)
    {
        var parts = new[] { room, place }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        if (parts.Count == 2 && (parts[1].Contains(parts[0], StringComparison.OrdinalIgnoreCase) || parts[0].Contains(parts[1], StringComparison.OrdinalIgnoreCase)))
        {
            parts = [parts[0].Length >= parts[1].Length ? parts[0] : parts[1]];
        }

        var joined = string.Join(", ", parts);
        return joined.Length == 0 ? null : joined.Length > RoomMaxLength ? joined[..RoomMaxLength] : joined;
    }

    /// <summary>The longest room kept.</summary>
    public const int RoomMaxLength = 300;

    /// <summary>The longest title kept.</summary>
    public const int TitleMaxLength = 1000;

    private static string Fold(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    // The name starts at the title's start or after a space or a quote, so "Užsienio reikalų komiteto" is not found inside a longer name.
    private static bool ContainsWord(string text, string name)
    {
        var at = 0;
        while ((at = text.IndexOf(name, at, StringComparison.Ordinal)) >= 0)
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
            {
                return true;
            }

            at++;
        }

        return false;
    }
}

/// <summary>
/// Design 8.32.2 and 8.32.3: which committee day, conclusion day, address and result staff may send. Pure; the module's
/// service (<c>Application/CommitteeWork</c>) applies it for every caller.
/// </summary>
internal static class CommitteeEntryRules
{
    /// <summary>The furthest day back a committee's day can be entered, counted from today (Vilnius).</summary>
    public const int DaysBack = 7;

    /// <summary>The furthest day back a conclusion can be dated.</summary>
    public const int ConclusionDaysBack = 365;

    /// <summary>The most votes of one kind a committee's result may hold.</summary>
    public const int VotesMax = 30;

    /// <summary>The host of the conclusions.</summary>
    public const string ConclusionHost = "e-seimas.lrs.lt";

    /// <summary>A committee day from <see cref="DaysBack"/> days back to <see cref="AgendaEntryRules.DaysAhead"/> days ahead.</summary>
    public static bool DayAccepted(DateOnly day, DateOnly today) => day >= today.AddDays(-DaysBack) && day <= today.AddDays(AgendaEntryRules.DaysAhead);

    /// <summary>A conclusion's day: not after today, at most <see cref="ConclusionDaysBack"/> days back.</summary>
    public static bool ConclusionDayAccepted(DateOnly day, DateOnly today) => day <= today && day >= today.AddDays(-ConclusionDaysBack);

    /// <summary>The conclusion's address, trimmed, when it is an https address on e-seimas.lrs.lt; null otherwise.</summary>
    public static string? ConclusionSource(string? address) =>
        AgendaEntryRules.Source(address) is { } source && new Uri(source).IdnHost.Equals(ConclusionHost, StringComparison.OrdinalIgnoreCase)
            ? source
            : null;

    /// <summary>"bendru sutarimu" with no numbers, or no consensus and three numbers (for, against, abstained) each 0 to <see cref="VotesMax"/>.</summary>
    public static bool ResultAccepted(bool consensus, int? votesFor, int? against, int? abstain) =>
        consensus
            ? votesFor is null && against is null && abstain is null
            : InRange(votesFor) && InRange(against) && InRange(abstain);

    private static bool InRange(int? votes) => votes is >= 0 and <= VotesMax;
}

/// <summary>One sitting of a committee's day, as <see cref="CommitteeAgendaRules.Day"/> weighs it.</summary>
/// <param name="Joint">The sitting is also another committee's (one identifier, two committees).</param>
internal sealed record CommitteeDaySitting(long SeimasId, DateTimeOffset StartsAt, bool Joint, bool Cancelled, bool Gone, int? AgendaItems, string? AgendaLines);

/// <summary>What the committee sittings' agendas enter for one committee's day: the lines and the lrs.lt page they come from.</summary>
internal sealed record CommitteeDayAgenda(string Lines, string SourceUrl);

/// <summary>
/// Design 8.32.2, "Read by the server": a committee sitting's agenda item as a committee day's line, and which of a committee's
/// sittings decide its day. Pure; <c>ParliamentImporter</c> applies it after reading the agendas.
/// </summary>
internal static class CommitteeAgendaRules
{
    /// <summary>The address of a committee sitting's agenda page on lrs.lt, the one staff enter the day from.</summary>
    public static string PageOf(long seimasId) =>
        "https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=" + seimasId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The line an agenda item enters (<c>number | stage | title</c>): only an item whose committee is the main one and whose
    /// project number is a Seimas bill's and nothing else (<see cref="BillNumbers.Whole"/>, revision dropped); its stage and
    /// title as given, lower-cased stage, "|" in either read as "/", spaces collapsed, the title cut at
    /// <see cref="AgendaEntryRules.TitleMaxLength"/>. Null for any other item (an additional committee's, an EU document, a
    /// control question, the agenda's approval).
    /// </summary>
    public static string? Line(ParsedCommitteeAgendaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.Main || item.Number is null || BillNumbers.Whole(item.Number) is not { } bill)
        {
            return null;
        }

        var title = Clean(item.Title);
        if (title.Length == 0)
        {
            return null;
        }

        if (title.Length > AgendaEntryRules.TitleMaxLength)
        {
            title = title[..AgendaEntryRules.TitleMaxLength];
        }

        return bill.Number + " | " + Clean(item.Stage ?? "").ToLowerInvariant() + " | " + title;
    }

    /// <summary>The Seimas bills among the items, by number without the revision, each with whether the committee is its main one.</summary>
    public static IReadOnlyDictionary<string, bool> Bills(IEnumerable<ParsedCommitteeAgendaItem> items) =>
        items.Select(i => (Bill: i.Number is null ? null : BillNumbers.Whole(i.Number), i.Main))
            .Where(i => i.Bill is not null)
            .GroupBy(i => i.Bill!.Value.Number, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Any(i => i.Main), StringComparer.Ordinal);

    /// <summary>
    /// What a committee's day enters, from that committee's sittings that day; null when the agendas do not decide it yet, so the
    /// day stays as entered. The sittings that count are those listed and not called off. When none counts and one was called
    /// off, the day is empty (its bills come off). When every one that counts has its agenda drawn up (at least one item), the
    /// day is the lines of those that are this committee's alone, by start and then in each agenda's order (a joint sitting's
    /// main committee is not given, so its bills are entered by staff); otherwise, with any agenda not read or not drawn up, null.
    /// The page is the first counted sitting's, or the first called-off one's.
    /// </summary>
    public static CommitteeDayAgenda? Day(IReadOnlyCollection<CommitteeDaySitting> sittings)
    {
        ArgumentNullException.ThrowIfNull(sittings);
        var ordered = sittings.OrderBy(s => s.StartsAt).ThenBy(s => s.SeimasId).ToList();
        var counted = ordered.Where(s => !s.Gone && !s.Cancelled).ToList();
        if (counted.Count == 0)
        {
            return ordered.FirstOrDefault(s => !s.Gone && s.Cancelled) is { } called ? new CommitteeDayAgenda("", PageOf(called.SeimasId)) : null;
        }

        if (counted.Any(s => s.AgendaItems is not > 0 || s.AgendaLines is null))
        {
            return null;
        }

        var lines = counted.Where(s => !s.Joint).SelectMany(s => s.AgendaLines!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        return new CommitteeDayAgenda(string.Join('\n', lines), PageOf(counted[0].SeimasId));
    }

    private static string Clean(string text) =>
        string.Join(' ', text.Replace('|', '/').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
