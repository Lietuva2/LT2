namespace Lt2.Web.Client.Parliament;

/// <summary>What a moderator typed in correcting a vote's classification, or in taking the correction back (design 7.2).</summary>
public sealed record VoteClassificationDraft(string? Kind, string? Stage, string Statement);

/// <summary>
/// One speaker of the form (design 8.29.4): who, whether a moderator changed anything about them, and what the form holds. Who answered is
/// kept by their key (<paramref name="Answerer"/>, null when the text names nobody or several), since the text beside a namesake's name can
/// hold their place in the list.
/// </summary>
public sealed record DebateDraftRow(string Key, string Name, bool Typed, string? Motive, string Text, string RepliedBy, string? Answerer, string Reply)
{
    /// <summary>Whether anything would be lost with it.</summary>
    public bool HoldsText => Motive is not null || !string.IsNullOrWhiteSpace(Text) || !string.IsNullOrWhiteSpace(RepliedBy) || !string.IsNullOrWhiteSpace(Reply);
}

/// <summary>What a moderator typed in the form of a debate's summaries (design 8.29.4).</summary>
public sealed record DebateDraft(string StenogramUrl, bool WrittenByAi, IReadOnlyList<DebateDraftRow> Rows)
{
    /// <summary>By the rows' texts, not by the list that holds them.</summary>
    public bool Equals(DebateDraft? other) =>
        other is not null && StenogramUrl == other.StenogramUrl && WrittenByAi == other.WrittenByAi && Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(StenogramUrl, WrittenByAi, Rows.Count);
}
