using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Notifications.Alerts;

/// <summary>A row of <c>notify.alert</c>: what an alert says now (design 9.4). No person.</summary>
internal sealed class Alert
{
    /// <summary>One of <see cref="AlertKinds"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>One of <see cref="AlertStates"/>.</summary>
    public string State { get; set; } = AlertStates.Unknown;

    /// <summary>Since when it says so.</summary>
    public DateTimeOffset Since { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>What was seen, one sentence, while it is raised.</summary>
    public string? Detail { get; set; }

    /// <summary>When the receivers were last emailed about it, while it is raised.</summary>
    public DateTimeOffset? ToldAt { get; set; }

    /// <summary>Since when a raised alert's readings have been good; null while they are not.</summary>
    public DateTimeOffset? GoodSince { get; set; }
}

/// <summary>A row of <c>notify.alert_receiver</c>: a moderator's or an administrator's own choice of alerts (design 9.4).</summary>
internal sealed class AlertReceiver
{
    public Guid UserId { get; set; }

    /// <summary>The <see cref="AlertKinds"/> they get, in their order; no row when none.</summary>
    public string[] Kinds { get; set; } = [];

    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>When an alert is raised, repeated and over (design 9.4): pure rules.</summary>
internal static class AlertRules
{
    /// <summary>How often the receivers are reminded of an alert that stays raised.</summary>
    public static readonly TimeSpan RemindEvery = TimeSpan.FromHours(24);

    /// <summary>How long a raised alert's readings must stay good before it is over, so one that comes and goes is one alert.</summary>
    public static readonly TimeSpan CalmFor = TimeSpan.FromMinutes(30);

    /// <summary>How many failed runs in a row are more than an outage of an hour or two.</summary>
    public const int FailedRuns = 3;

    /// <summary>How old the last backup may be: a day and a margin for the time it takes.</summary>
    public static readonly TimeSpan BackupAge = TimeSpan.FromHours(26);

    /// <summary>How long before its end a certificate should have been renewed: Caddy renews one a month before.</summary>
    public static readonly TimeSpan CertificateLeft = TimeSpan.FromDays(10);

    /// <summary>The fewest addresses refused in a day that say something of the sending rather than of the addresses.</summary>
    public const int FewestBounces = 3;

    /// <summary>The share of a day's emails to MPs, in percent, that may come back.</summary>
    public const int BouncePercent = 5;

    public static readonly TimeSpan BounceWindow = TimeSpan.FromHours(24);

    /// <summary>
    /// Takes a reading into the alert and says which email it calls for, one of <see cref="AlertSteps"/>, or null for none. A
    /// reading that could not be made leaves a raised alert raised; one of something switched off ends it as a good one does.
    /// </summary>
    public static string? Take(Alert alert, string state, string? detail, DateTimeOffset now)
    {
        var first = alert.Since == default;
        alert.CheckedAt = now;
        if (state == AlertStates.Raised)
        {
            alert.Detail = detail;
            alert.GoodSince = null;
            if (alert.State != AlertStates.Raised)
            {
                (alert.State, alert.Since, alert.ToldAt) = (AlertStates.Raised, now, now);
                return AlertSteps.Raised;
            }

            if (alert.ToldAt is { } told && now - told < RemindEvery)
            {
                return null;
            }

            alert.ToldAt = now;
            return AlertSteps.Still;
        }

        if (alert.State == AlertStates.Raised)
        {
            if (state == AlertStates.Unknown)
            {
                return null;
            }

            alert.GoodSince ??= now;
            if (now - alert.GoodSince < CalmFor)
            {
                return null;
            }

            (alert.State, alert.Since) = (state, alert.GoodSince.Value);
            (alert.Detail, alert.ToldAt, alert.GoodSince) = (null, null, null);
            return AlertSteps.Over;
        }

        if (first || alert.State != state)
        {
            (alert.State, alert.Since) = (state, now);
        }

        return null;
    }

    /// <summary>Whether too many of a day's emails to MPs came back.</summary>
    public static bool ManyBounce(long bounced, long sent) =>
        bounced >= FewestBounces && bounced * 100 >= (bounced + sent) * BouncePercent;

    /// <summary>Since when agendas cannot be read, of the runs that read them; null while none has failed often enough.</summary>
    public static DateTimeOffset? FailingSince(IEnumerable<Pulse> runs) =>
        runs.Where(r => r.Failures >= FailedRuns).Min(r => r.FailingSince);

    /// <summary>Whether the last backup is too old.</summary>
    public static bool BackupIsLate(DateTimeOffset madeAt, DateTimeOffset now) => now - madeAt > BackupAge;

    /// <summary>Whether the certificate ends sooner than a renewed one would.</summary>
    public static bool EndsSoon(DateTimeOffset endsAt, DateTimeOffset now) => endsAt - now < CertificateLeft;

    /// <summary>The kinds in <see cref="AlertKinds.All"/>'s order, each once; null when one is not a kind.</summary>
    public static string[]? Chosen(IReadOnlyList<string> kinds) =>
        kinds.All(k => AlertKinds.All.Contains(k)) ? [.. AlertKinds.All.Where(k => kinds.Contains(k))] : null;
}
