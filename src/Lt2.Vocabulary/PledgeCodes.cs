namespace Lt2.Vocabulary;

/// <summary>How a pledge would be given (design 8.29.2): once, or every month for a number of months.</summary>
public static class PledgeKinds
{
    public const string Once = "once";
    public const string Monthly = "monthly";

    public static readonly IReadOnlyList<string> All = [Once, Monthly];
}

/// <summary>Where a pledge campaign is (design 8.29.1): taking pledges, past its last day and not closed, or closed.</summary>
public static class CampaignStates
{
    public const string Open = "open";
    public const string Awaiting = "awaiting";
    public const string Closed = "closed";

    public static readonly IReadOnlyList<string> All = [Open, Awaiting, Closed];
}

/// <summary>How an administrator closed a pledge campaign (design 8.29.1).</summary>
public static class CampaignOutcomes
{
    public const string Reached = "reached";
    public const string NotReached = "not-reached";

    public static readonly IReadOnlyList<string> All = [Reached, NotReached];
}

/// <summary>What became of a bank statement's line on import (design 8.29.1).</summary>
public static class PledgeImportStatuses
{
    /// <summary>Its code is a pledge's and the line is not in yet: it will be added (a preview).</summary>
    public const string New = "new";

    /// <summary>Added against its code.</summary>
    public const string Added = "added";

    /// <summary>The same line was imported before: nothing is added.</summary>
    public const string Already = "already";

    /// <summary>No pledge of this campaign has the code.</summary>
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All = [New, Added, Already, Unknown];
}

/// <summary>
/// A pledge's payment code (design 8.29.2): "LT2-" and four characters that cannot be mistaken for one another (no 0, O, 1, I or
/// L). Read as an administrator types it and found in a bank statement's payment purpose.
/// </summary>
public static class PledgeReferences
{
    public const string Prefix = "LT2-";
    public const int Length = 8;
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private static readonly System.Buffers.SearchValues<char> Characters = System.Buffers.SearchValues.Create(Alphabet);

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

    /// <summary>
    /// The first code written in a free text such as a payment purpose ("Parama LT2-7KQ4", "lt2 7kq4", "LT27KQ4"), or null. In
    /// free text the prefix is required, and the four characters must not run on into further letters or digits.
    /// </summary>
    public static string? Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var upper = text.ToUpperInvariant();
        for (var at = upper.IndexOf("LT2", StringComparison.Ordinal); at >= 0; at = upper.IndexOf("LT2", at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && char.IsLetterOrDigit(upper[at - 1]))
            {
                continue;
            }

            var i = at + 3;
            while (i < upper.Length && upper[i] is ' ' or '-' or '_' or '.' or ':' or '/')
            {
                i++;
            }

            if (i + 4 <= upper.Length
                && upper.AsSpan(i, 4).IndexOfAnyExcept(Characters) < 0
                && (i + 4 == upper.Length || !char.IsLetterOrDigit(upper[i + 4])))
            {
                return string.Concat(Prefix, upper.AsSpan(i, 4));
            }
        }

        return null;
    }
}
