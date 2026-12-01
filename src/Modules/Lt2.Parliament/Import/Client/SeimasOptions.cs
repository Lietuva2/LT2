namespace Lt2.Parliament.Import.Client;

/// <summary>
/// Configuration section <c>Seimas</c>. The numbers are operational defaults, not product rules: the design asks for
/// retries, time-outs and a circuit breaker (3, 7.2) and about one request a second during the backfill, without values.
/// </summary>
internal sealed class SeimasOptions
{
    public const string Section = "Seimas";

    /// <summary>Base address of the open-data service, ending in a slash. Production: <c>https://apps.lrs.lt/sip/</c>.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>The term to import (<c>kadencijos_id</c>; 10 is 2024–2028).</summary>
    public int TermId { get; set; } = 10;

    /// <summary>Time-out of one attempt.</summary>
    public double AttemptTimeoutSeconds { get; set; } = 30;

    /// <summary>Time-out of one request with all its retries.</summary>
    public double TotalTimeoutSeconds { get; set; } = 180;

    /// <summary>Retries after a failed attempt (dropped connection, time-out, 5xx, 408, 429), with exponential back-off.</summary>
    public int RetryAttempts { get; set; } = 5;

    /// <summary>First back-off delay; doubles each retry, with jitter.</summary>
    public double RetryDelaySeconds { get; set; } = 2;

    /// <summary>
    /// Further attempts when the service answers 200 with a body that is not well-formed XML. The 2026 prototype
    /// (<c>fetch_vote.py</c>) had to retry until the expected element appeared.
    /// </summary>
    public int MalformedRetries { get; set; } = 2;

    /// <summary>Smallest gap between two requests (design 7.2: about one per second).</summary>
    public double MinimumIntervalMilliseconds { get; set; } = 1000;

    /// <summary>Agendas and proceedings of sittings that started within this many days, and the sittings of sessions
    /// that ended within them, are fetched again on every run; older ones only until they were fetched once. A vote
    /// whose per-MP result is still missing is asked for on every run within these days too.</summary>
    public int RefetchDays { get; set; } = 14;

    /// <summary>A vote's per-MP result, once stored, is fetched again on every run only while the vote is under this
    /// many days old: the sitting day and the next.</summary>
    public int ResultRefetchDays { get; set; } = 2;

    /// <summary>The agendas of this many sittings that have not started are read on every run: the next ones after the
    /// last that started (<c>ImportSchedule.UpcomingSittings</c>, design 7.2).</summary>
    public int UpcomingSittings { get; set; } = 4;
}
