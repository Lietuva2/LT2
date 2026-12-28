namespace Lt2.Vocabulary;

/// <summary>What the site tells its operators about by itself (design 9.4): the alerts a receiver can choose among.</summary>
public static class AlertKinds
{
    /// <summary>Emails wait and do not go, or several gave up (the words of <see cref="EmailAlertCodes"/>).</summary>
    public const string EmailsStopped = "emails-stopped";

    /// <summary>Many of the MPs' emails come back refused by their mailboxes.</summary>
    public const string Bounces = "bounces";

    /// <summary>The Seimas data has not been imported for hours.</summary>
    public const string ImportLate = "import-late";

    /// <summary>The draft agendas cannot be read run after run.</summary>
    public const string AgendaFailing = "agenda-failing";

    /// <summary>The day's backup has not reported that it was made.</summary>
    public const string BackupMissed = "backup-missed";

    /// <summary>The site's certificate ends soon.</summary>
    public const string Certificate = "certificate";

    /// <summary>Many more registrations than usual in a day.</summary>
    public const string Registrations = "registrations";

    /// <summary>Every kind, in the order the page lists them.</summary>
    public static readonly IReadOnlyList<string> All = [EmailsStopped, Bounces, ImportLate, AgendaFailing, BackupMissed, Certificate, Registrations];
}

/// <summary>What an alert says now (design 9.4).</summary>
public static class AlertStates
{
    /// <summary>Checked, and all is well.</summary>
    public const string Clear = "clear";

    /// <summary>What the alert watches for is so.</summary>
    public const string Raised = "raised";

    /// <summary>It could not be checked, or there is nothing to check yet.</summary>
    public const string Unknown = "unknown";

    /// <summary>What the alert watches is switched off, so there is nothing to go wrong.</summary>
    public const string Off = "off";
}

/// <summary>What an alert's email says (design 9.4).</summary>
public static class AlertSteps
{
    /// <summary>The alert was raised.</summary>
    public const string Raised = "raised";

    /// <summary>It is still raised a day after the last email about it.</summary>
    public const string Still = "still";

    /// <summary>It is over.</summary>
    public const string Over = "over";
}
