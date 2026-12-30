namespace Lt2.Web.Client.Parliament;

/// <summary>What a moderator typed in correcting a vote's classification, or in taking the correction back (design 7.2).</summary>
public sealed record VoteClassificationDraft(string? Kind, string? Stage, string Statement);

/// <summary>What a moderator typed about one speaker (design 8.29.4).</summary>
public sealed record DebateDraftRow(string Key, string? Motive, string Text, string RepliedBy, string Reply);

/// <summary>What a moderator typed in the form of a debate's summaries (design 8.29.4).</summary>
public sealed record DebateDraft(string StenogramUrl, bool WrittenByAi, IReadOnlyList<DebateDraftRow> Rows)
{
    /// <summary>By the rows' texts, not by the list that holds them.</summary>
    public bool Equals(DebateDraft? other) =>
        other is not null && StenogramUrl == other.StenogramUrl && WrittenByAi == other.WrittenByAi && Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(StenogramUrl, WrittenByAi, Rows.Count);
}
