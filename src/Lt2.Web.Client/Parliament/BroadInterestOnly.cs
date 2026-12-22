namespace Lt2.Web.Client.Parliament;

/// <summary>
/// "Aktualūs daugeliui" in a list's address (design 8.13.4), the same on every list that offers it: the list opens with the
/// marked bills while nothing is searched or filtered (owner, 2026-12-22), and <c>aktualus</c> says otherwise.
/// </summary>
public static class BroadInterestOnly
{
    public const string Parameter = "aktualus";

    /// <summary>Only the marked bills.</summary>
    public const string Value = "taip";

    /// <summary>Every bill.</summary>
    public const string All = "visi";

    /// <summary>What the address says: only the marked (true), every bill (false), or nothing (null), when the list decides.</summary>
    public static bool? Read(string? word) => word switch
    {
        Value => true,
        All => false,
        _ => null,
    };

    /// <summary>The address's part for a choice that the list does not make by itself.</summary>
    public static string Part(bool marked) => Parameter + "=" + (marked ? Value : All);
}
