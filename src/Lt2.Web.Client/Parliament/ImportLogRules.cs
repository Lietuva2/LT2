using Lt2.Api.Contracts.Meta;

namespace Lt2.Web.Client.Parliament;

/// <summary>
/// One line of the import log's day (design 7.2, "What each run brought"), newest first: a run that brought something or did not
/// succeed, shown whole (<see cref="Run"/>); runs in a row that succeeded and brought nothing, folded into one line
/// (<see cref="Quiet"/>); or what was entered from e-seimas between two runs, one block (<see cref="Entries"/>, with the quiet runs
/// among them in <see cref="Quiet"/>).
/// </summary>
public sealed record ImportLogLine(ImportLogRunResponse? Run, IReadOnlyList<ImportLogRunResponse> Quiet, IReadOnlyList<ImportLogEntryResponse> Entries)
{
    public DateTimeOffset From => Entries.Count > 0 ? Entries[^1].At : Quiet[^1].StartedAt;

    public DateTimeOffset To => Entries.Count > 0 ? Entries[0].At : Quiet[0].StartedAt;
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

    /// <summary>The day's lines in time order, newest first: every run that is not quiet on its own, each stretch of quiet runs
    /// as one, and the entries between two runs that are not quiet as one block (a quiet run does not split a block).</summary>
    public static IReadOnlyList<ImportLogLine> Lines(IReadOnlyList<ImportLogRunResponse> runs, IReadOnlyList<ImportLogEntryResponse>? entries = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var events = runs.Select(r => (At: r.StartedAt, Run: (ImportLogRunResponse?)r, Entry: (ImportLogEntryResponse?)null))
            .Concat((entries ?? []).Select(e => (At: e.At, Run: (ImportLogRunResponse?)null, Entry: (ImportLogEntryResponse?)e)))
            .OrderByDescending(e => e.At)
            .ToList();
        var lines = new List<ImportLogLine>();
        var quiet = new List<ImportLogRunResponse>();
        var block = new List<ImportLogEntryResponse>();
        var blockQuiet = new List<ImportLogRunResponse>();
        void FlushQuiet()
        {
            if (quiet.Count > 0)
            {
                lines.Add(new ImportLogLine(null, quiet, []));
                quiet = [];
            }
        }

        void FlushBlock()
        {
            if (block.Count > 0)
            {
                // Quiet runs older than the block's first entry follow it as a line of their own.
                var oldest = block[^1].At;
                lines.Add(new ImportLogLine(null, blockQuiet.Where(r => r.StartedAt >= oldest).ToList(), block));
                quiet = blockQuiet.Where(r => r.StartedAt < oldest).ToList();
                block = [];
                blockQuiet = [];
            }
        }

        foreach (var e in events)
        {
            if (e.Entry is { } entry)
            {
                if (block.Count == 0)
                {
                    FlushQuiet();
                }

                block.Add(entry);
            }
            else if (IsQuiet(e.Run!))
            {
                (block.Count == 0 ? quiet : blockQuiet).Add(e.Run!);
            }
            else
            {
                FlushBlock();
                FlushQuiet();
                lines.Add(new ImportLogLine(e.Run, [], []));
            }
        }

        FlushBlock();
        FlushQuiet();
        return lines;
    }
}
