using Lt2.Api.Contracts.Meta;

namespace Lt2.Web.Client.Parliament;

/// <summary>
/// One line of the import log's day (design 7.2, "What each run brought"): a run that brought something or did not succeed,
/// shown whole; or runs in a row that succeeded and brought nothing, folded into one line (newest first, so
/// <see cref="Quiet"/> runs from the newest to the oldest).
/// </summary>
public sealed record ImportLogLine(ImportLogRunResponse? Run, IReadOnlyList<ImportLogRunResponse> Quiet)
{
    public DateTimeOffset From => Quiet[^1].StartedAt;

    public DateTimeOffset To => Quiet[0].StartedAt;
}

/// <summary>Design 7.2, "What each run brought": how the public log shows a day's runs. Pure.</summary>
public static class ImportLogRules
{
    /// <summary>The page's address (design 7.2): <c>/seimo-duomenys</c>, a day as <c>?diena=yyyy-MM-dd</c>.</summary>
    public const string Path = "/seimo-duomenys";

    public static string DayPath(DateOnly day) => $"{Path}?diena={Display.Day(day)}";

    /// <summary>A run with nothing to tell: it succeeded and changed nothing a reader is told about.</summary>
    public static bool IsQuiet(ImportLogRunResponse run) =>
        run.Status == ImportStatuses.Succeeded && run.Brought.Count == 0;

    /// <summary>The day's lines in the runs' order: every run that is not quiet on its own, each stretch of quiet runs as one.</summary>
    public static IReadOnlyList<ImportLogLine> Lines(IReadOnlyList<ImportLogRunResponse> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var lines = new List<ImportLogLine>();
        var quiet = new List<ImportLogRunResponse>();
        foreach (var run in runs)
        {
            if (IsQuiet(run))
            {
                quiet.Add(run);
                continue;
            }

            if (quiet.Count > 0)
            {
                lines.Add(new ImportLogLine(null, quiet));
                quiet = [];
            }

            lines.Add(new ImportLogLine(run, []));
        }

        if (quiet.Count > 0)
        {
            lines.Add(new ImportLogLine(null, quiet));
        }

        return lines;
    }
}
