namespace Lt2.Web.Client.Appeals;

/// <summary>Which of a bill's actions <c>ModerationActions</c> offers, and where their form opens (design 8.12.3).</summary>
public enum ModerationPart
{
    /// <summary>All of an item's actions, the form in their place: the moderators' page and "Moderuoti" under a text.</summary>
    All,

    /// <summary>The actions on a bill's description, beside it on the bill's page; the form opens in a dialog.</summary>
    Description,

    /// <summary>Every other action on a bill, in "Moderuoti" at the top of its page; the form opens in a dialog.</summary>
    Bill,
}
