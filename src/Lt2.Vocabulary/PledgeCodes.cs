namespace Lt2.Vocabulary;

/// <summary>
/// How a pledge would be given (design 8.30.2), and how a cost of the campaign's estimate is paid (8.30.1): once, or every month
/// for a number of months.
/// </summary>
public static class PledgeKinds
{
    public const string Once = "once";
    public const string Monthly = "monthly";

    public static readonly IReadOnlyList<string> All = [Once, Monthly];

    /// <summary>The whole sum: a one-time amount as it is, a monthly one times its months.</summary>
    public static long Counted(int amount, string kind, int months) => kind == Monthly ? (long)amount * months : amount;
}

/// <summary>Where a pledge campaign is (design 8.30.1): taking pledges, past its last day and not closed, or closed.</summary>
public static class CampaignStates
{
    public const string Open = "open";
    public const string Awaiting = "awaiting";
    public const string Closed = "closed";

    public static readonly IReadOnlyList<string> All = [Open, Awaiting, Closed];
}

/// <summary>How an administrator closed a pledge campaign (design 8.30.1).</summary>
public static class CampaignOutcomes
{
    public const string Reached = "reached";
    public const string NotReached = "not-reached";

    public static readonly IReadOnlyList<string> All = [Reached, NotReached];
}

/// <summary>Where an entry of "Gauta be pažado" came from (design 8.30.1).</summary>
public static class PledgeReceivedSources
{
    /// <summary>An administrator's entry, with its description (a transfer, cash, a correction).</summary>
    public const string Admin = "admin";

    /// <summary>Support without a pledge paid through Paysera, or a payment whose pledge is gone.</summary>
    public const string Paysera = "paysera";

    /// <summary>What was paid against a pledge that was withdrawn.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>What was paid against the pledges of a campaign closed unreached.</summary>
    public const string NotReached = "not-reached";

    /// <summary>What was paid against the pledge of an account that was deleted.</summary>
    public const string Erased = "erased";

    public static readonly IReadOnlyList<string> All = [Admin, Paysera, Withdrawn, NotReached, Erased];
}

/// <summary>
/// A pledge's payment code (design 8.30.2): "LT2-" and four characters that cannot be mistaken for one another (no 0, O, 1, I or
/// L). Carried after the # of the emails' pay links; the pledger never sees it.
/// </summary>
public static class PledgeReferences
{
    public const string Prefix = "LT2-";
    public const int Length = 8;
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>A code as typed (any case, spaces, with or without the prefix), or null when it cannot be one.</summary>
    public static string? Read(string? typed)
    {
        var t = new string((typed ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (t.StartsWith("LT2", StringComparison.Ordinal) && t.Length == 7)
        {
            t = t[3..];
        }

        return t.Length == 4 && t.All(c => Alphabet.Contains(c, StringComparison.Ordinal)) ? Prefix + t : null;
    }
}
