namespace Lt2.Web.Client.Appeals;

/// <summary>What a moderator typed in the form of one action on a bill.</summary>
public sealed record ModerationDraft(
    string Description, string PlainTitle, string? DescriptionUrl, string Source, bool FromDraft, bool WrittenByAi, string Statement,
    int? Threshold, string? Planned, string Stage, string? CloseReason, string? DecidedOn, string? SourceUrl);

/// <summary>
/// The forms of a bill's actions closed before they were sent (design 8.12.3), so an Escape or a phone's "back" loses no typed text:
/// kept in the memory of the open tab, by the bill's number and the action, across the site's pages (a scoped service of the
/// browser lives as long as the tab), until sent, discarded or the tab is closed or reloaded. Nothing is stored in the browser
/// (design 8.22.1), and on the server nothing is ever kept.
/// </summary>
public sealed class ModerationDrafts
{
    private readonly Dictionary<string, ModerationDraft> _kept = new(StringComparer.OrdinalIgnoreCase);

    public ModerationDraft? Of(string number, string action) => _kept.GetValueOrDefault(Key(number, action));

    public void Keep(string number, string action, ModerationDraft draft) => _kept[Key(number, action)] = draft;

    public void Drop(string number, string action) => _kept.Remove(Key(number, action));

    private static string Key(string number, string action) => number + "/" + action;
}
