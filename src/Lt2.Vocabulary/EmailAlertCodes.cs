namespace Lt2.Vocabulary;

/// <summary>
/// What <c>/health/email</c> answers (design 9.4): <see cref="Ok"/>, or the words for what has stopped, which an outside monitor
/// quotes. No number, address or time.
/// </summary>
public static class EmailAlertCodes
{
    public const string Ok = "ok";

    /// <summary>The worker has not looked for due emails for some minutes: nothing is sent.</summary>
    public const string Worker = "worker";

    /// <summary>A sign-in code or an account's security email has waited too long.</summary>
    public const string Codes = "codes";

    /// <summary>The members' and the team's notices wait and none goes.</summary>
    public const string Notices = "notices";

    /// <summary>The MPs' emails wait and none goes.</summary>
    public const string Mp = "mp";

    /// <summary>The alerts to the site's operators wait and none goes.</summary>
    public const string Alerts = "alerts";

    /// <summary>Several emails gave up after their retries in the last day.</summary>
    public const string Failed = "failed";

    /// <summary>The outbox could not be read.</summary>
    public const string Unknown = "unknown";
}
