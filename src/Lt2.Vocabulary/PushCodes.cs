namespace Lt2.Vocabulary;

/// <summary>
/// The browsers' push services phone notifications go through (design 8.34): the one a device's browser uses, by the host of
/// the address the browser gave.
/// </summary>
public static class PushServices
{
    /// <summary>Apple's: Safari, and the site on an iPhone's or iPad's home screen.</summary>
    public const string Apple = "apple";

    /// <summary>Google's: Chrome and the other browsers built on it, on Android and computers.</summary>
    public const string Google = "google";

    /// <summary>Mozilla's: Firefox.</summary>
    public const string Mozilla = "mozilla";
}
