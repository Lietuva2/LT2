using System.Globalization;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Identity.Infrastructure;

/// <summary>When a day's registrations are many more than usual (design 9.4): a pure rule.</summary>
internal static class RegistrationAlertRules
{
    /// <summary>The fewest registrations in a day that are worth a look, whatever is usual.</summary>
    public const int Fewest = 50;

    /// <summary>How many times the usual day's number is many.</summary>
    public const int Times = 3;

    /// <summary>The days before the last one that say what is usual.</summary>
    public const int UsualDays = 14;

    /// <summary>The usual number in a day.</summary>
    public static double Usual(int inUsualDays) => (double)inUsualDays / UsualDays;

    public static bool Jumped(int lastDay, int inUsualDays) => lastDay >= Fewest && lastDay >= Times * Usual(inUsualDays);
}

/// <summary>The alert on many registrations in a day (design 9.4): counts only, never who.</summary>
internal sealed class RegistrationsSource(IDbContextFactory<IdentityDb> contexts, TimeProvider clock) : IAlertSource
{
    public string Kind => AlertKinds.Registrations;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        var day = clock.GetUtcNow().AddDays(-1);
        var usualFrom = day.AddDays(-RegistrationAlertRules.UsualDays);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var members = Application.Members.Registered(db.Profiles.AsNoTracking());
        var lastDay = await members.CountAsync(p => p.RegisteredAt >= day, cancellationToken);
        var before = await members.CountAsync(p => p.RegisteredAt >= usualFrom && p.RegisteredAt < day, cancellationToken);
        return new AlertReading(
            Kind,
            RegistrationAlertRules.Jumped(lastDay, before) ? AlertStates.Raised : AlertStates.Clear,
            lastDay.ToString(CultureInfo.InvariantCulture),
            Math.Round(RegistrationAlertRules.Usual(before)).ToString(CultureInfo.InvariantCulture));
    }
}
