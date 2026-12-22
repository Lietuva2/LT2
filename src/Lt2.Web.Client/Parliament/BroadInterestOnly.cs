namespace Lt2.Web.Client.Parliament;

/// <summary>"Aktualūs daugeliui" in a list's address (design 8.13.4): <c>aktualus=taip</c>, the same on every list that offers it.</summary>
public static class BroadInterestOnly
{
    public const string Parameter = "aktualus";

    public const string Value = "taip";

    /// <summary>Every bill, on the one list that opens with the marked ones (<c>/projektai</c>, design 8.12.5).</summary>
    public const string All = "visi";
}
