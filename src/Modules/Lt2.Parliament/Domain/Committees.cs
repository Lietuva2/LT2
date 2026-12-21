namespace Lt2.Parliament.Domain;

/// <summary>
/// A committee's sitting as the open data's events list it (design 8.32.1): one per committee and start time. A joint sitting
/// of two committees is a row of each.
/// </summary>
internal sealed class CommitteeSitting
{
    public Guid Id { get; set; }

    public Guid BodyId { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    /// <summary>The room as the event gives it (its place and description), or null.</summary>
    public string? Room { get; set; }

    /// <summary>The event's title as listed ("Biudžeto ir finansų komiteto posėdis").</summary>
    public string Title { get; set; } = "";

    public bool Closed { get; set; }

    public bool Remote { get; set; }

    public bool Extraordinary { get; set; }

    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>When a sitting ahead stopped being listed (moved or cancelled); null while it is listed or once it is past.</summary>
    public DateTimeOffset? GoneAt { get; set; }
}

/// <summary>A bill on a committee's day as its main committee, entered by staff (design 8.32.2).</summary>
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

/// <summary>Every saved committee day, kept as sent (design 8.32.2).</summary>
internal sealed class CommitteeEntry
{
    public Guid Id { get; set; }

    public Guid BodyId { get; set; }

    public DateOnly Day { get; set; }

    public string SourceUrl { get; set; } = "";

    public string Body { get; set; } = "";

    public DateTimeOffset EnteredAt { get; set; }

    public Guid EnteredBy { get; set; }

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

/// <summary>What an event's title says of a committee sitting.</summary>
internal sealed record CommitteeSittingMatch(IReadOnlyList<Guid> Committees, bool Closed, bool Remote, bool Extraordinary);

/// <summary>
/// Design 8.32.1: which of the open data's events are committee sittings, and of which committees. Pure.
/// </summary>
internal static class CommitteeSittingRules
{
    private const string Nominative = "komitetas";
    private const string Genitive = "komiteto";

    /// <summary>
    /// The committees whose sitting an event is: its title holds "posėd" (posėdis, posėdžio) and a committee's name in the
    /// genitive (the name's last word "komitetas" read as "komiteto"), case ignored; a subcommittee's sitting ("pakomitetis")
    /// is no committee's. A joint sitting names each committee. Null when it is no committee's sitting.
    /// </summary>
    public static CommitteeSittingMatch? Match(string title, IEnumerable<CommitteeName> committees)
    {
        ArgumentNullException.ThrowIfNull(committees);
        var text = Fold(title);
        if (!text.Contains("posėd", StringComparison.Ordinal) || text.Contains("pakomite", StringComparison.Ordinal))
        {
            return null;
        }

        var found = committees
            .Where(c => GenitiveOf(c.Name) is { } genitive && ContainsWord(text, Fold(genitive)))
            .Select(c => c.Id)
            .Distinct()
            .ToList();
        if (found.Count == 0)
        {
            return null;
        }

        return new CommitteeSittingMatch(
            found,
            Closed: text.Contains("uždar", StringComparison.Ordinal),
            Remote: text.Contains("nuotolin", StringComparison.Ordinal),
            Extraordinary: text.Contains("neeilin", StringComparison.Ordinal));
    }

    /// <summary>A committee's name in the genitive: its last word "komitetas" as "komiteto"; null for a name that is no committee's.</summary>
    public static string? GenitiveOf(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(Nominative, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^Nominative.Length] + Genitive
            : null;
    }

    /// <summary>The room: the place and the description together ("Seimo I rūmai, 315 kab." and "III r. 2 a."), or null.</summary>
    public static string? Room(string? place, string? description)
    {
        var parts = new[] { place, description }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        var room = string.Join(", ", parts);
        return room.Length == 0 ? null : room.Length > RoomMaxLength ? room[..RoomMaxLength] : room;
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
