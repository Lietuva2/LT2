using Lt2.Api.Contracts.Meta;

namespace Lt2.Web.Client.Parliament;

/// <summary>What a line of the import log's day stands for.</summary>
public enum ImportLogLineKind
{
    /// <summary>One run, shown whole.</summary>
    Run,

    /// <summary>The day's runs that failed for the same reason and brought nothing.</summary>
    FailedAlike,

    /// <summary>The day's runs that succeeded and brought nothing.</summary>
    Quiet,

    /// <summary>What was entered from e-seimas between two runs that were not quiet.</summary>
    Entered,

    /// <summary>One agenda read again and again that day without a change.</summary>
    SameAgenda,
}

/// <summary>One line of the import log's day (design 7.2, "What each run brought"): its runs or its entries, newest first.</summary>
public sealed record ImportLogLine(ImportLogLineKind Kind, IReadOnlyList<ImportLogRunResponse> Runs, IReadOnlyList<ImportLogEntryResponse> Entries)
{
    public DateTimeOffset From => Entries.Count > 0 ? Entries[^1].At : Runs[^1].StartedAt;

    public DateTimeOffset To => Entries.Count > 0 ? Entries[0].At : Runs[0].StartedAt;
}

/// <summary>Design 7.2, "What each run brought": how the public log shows a day's runs and entries. Pure.</summary>
public static class ImportLogRules
{
    /// <summary>The page's address (design 7.2): <c>/seimo-duomenys</c>, a day as <c>?diena=yyyy-MM-dd</c>.</summary>
    public const string Path = "/seimo-duomenys";

    public static string DayPath(DateOnly day) => $"{Path}?diena={Display.Day(day)}";

    /// <summary>A run with nothing to tell: it succeeded and changed nothing a reader is told about. A run from before runs
    /// noted what they brought is quiet only when it changed no data row.</summary>
    public static bool IsQuiet(ImportLogRunResponse run) =>
        run.Status == ImportStatuses.Succeeded && run.Brought.Count == 0 && (run.ChangedAnswers is not null || run.Changes == 0);

    /// <summary>The day's lines, newest first by the last of each. What says the same is one line whatever stands between: the
    /// quiet runs, the runs that failed for one reason, the readings of one agenda that changed nothing. Every other run is
    /// its own line, and the other entries between two runs that were not quiet are one block.</summary>
    public static IReadOnlyList<ImportLogLine> Lines(IReadOnlyList<ImportLogRunResponse> runs, IReadOnlyList<ImportLogEntryResponse>? entries = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var newest = runs.OrderByDescending(r => r.StartedAt).ToList();
        var lines = new List<ImportLogLine>();
        if (newest.Where(IsQuiet).ToList() is { Count: > 0 } quiet)
        {
            lines.Add(new ImportLogLine(ImportLogLineKind.Quiet, quiet, []));
        }

        var loud = newest.Where(r => !IsQuiet(r)).ToList();
        var failed = loud.Where(r => r.Status == ImportStatuses.Failed && r.Brought.Count == 0)
            .GroupBy(r => (r.Problem, r.Interrupted)).Where(g => g.Count() > 1).ToList();
        lines.AddRange(failed.Select(g => new ImportLogLine(ImportLogLineKind.FailedAlike, [.. g], [])));
        lines.AddRange(loud.Except(failed.SelectMany(g => g), ReferenceEqualityComparer.Instance).Cast<ImportLogRunResponse>()
            .Select(r => new ImportLogLine(ImportLogLineKind.Run, [r], [])));

        var entered = (entries ?? []).OrderByDescending(e => e.At).ToList();
        var agendas = entered.Where(e => e.Agenda is { Added: 0, Changed: 0, Removed: 0 })
            .GroupBy(e => (e.Kind, e.Day, e.Committee?.Slug, e.Agenda!.Rows)).Where(g => g.Count() > 1).ToList();
        lines.AddRange(agendas.Select(g => new ImportLogLine(ImportLogLineKind.SameAgenda, [], [.. g])));
        // Entries with the same number of runs that were not quiet after them stand between the same two.
        lines.AddRange(entered.Except(agendas.SelectMany(g => g), ReferenceEqualityComparer.Instance).Cast<ImportLogEntryResponse>()
            .GroupBy(e => loud.Count(r => r.StartedAt > e.At))
            .Select(g => new ImportLogLine(ImportLogLineKind.Entered, [], [.. g])));
        return [.. lines.OrderByDescending(l => l.To)];
    }
}
