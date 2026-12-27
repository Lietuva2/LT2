using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Import;

/// <summary>When the Seimas data is too old (design 9.4): a pure rule.</summary>
internal static class ImportAlertRules
{
    /// <summary>How old the last good import may be: the import runs at least hourly, so this is several failed or missing runs.</summary>
    public static readonly TimeSpan OldestGood = TimeSpan.FromHours(6);

    /// <param name="lastGood">When an import last succeeded; null when none has.</param>
    /// <param name="firstRun">When the first import started; null when none has.</param>
    /// <param name="now">The time of the check.</param>
    public static string State(DateTimeOffset? lastGood, DateTimeOffset? firstRun, DateTimeOffset now) =>
        (lastGood ?? firstRun) is not { } since ? AlertStates.Unknown
        : now - since > OldestGood ? AlertStates.Raised
        : lastGood is null ? AlertStates.Unknown
        : AlertStates.Clear;
}

/// <summary>The alert on Seimas data not imported for hours (design 9.4), from the import's own runs.</summary>
internal sealed class ImportLateSource(IDbContextFactory<ParliamentDb> contexts, TimeProvider clock) : IAlertSource
{
    public string Kind => AlertKinds.ImportLate;

    public async Task<AlertReading> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var lastGood = await db.ImportRuns.Where(r => r.Status == ImportStatuses.Succeeded).MaxAsync(r => r.FinishedAt, cancellationToken);
        var firstRun = await db.ImportRuns.MinAsync(r => (DateTimeOffset?)r.StartedAt, cancellationToken);
        return new AlertReading(Kind, ImportAlertRules.State(lastGood, firstRun, clock.GetUtcNow()), lastGood is { } at ? VilniusTime.Minute(at) : null);
    }
}
