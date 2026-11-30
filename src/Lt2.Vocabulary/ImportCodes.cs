// The statuses of the Seimas import and of the agenda watcher (design 7.2, 8.4): stored in parliament.import_run, read by the
// jobs, and sent by GET /api/v1/meta/imports (design 7.4) as the last run's status.
namespace Lt2.Vocabulary;

/// <summary>The status of one Seimas import run, as stored and as <c>GET /api/v1/meta/imports</c> carries it.</summary>
public static class ImportStatuses
{
    /// <summary>Started and not finished; a run still running while another holds the lock was cut off and is failed.</summary>
    public const string Running = "running";

    public const string Succeeded = "succeeded";

    /// <summary>The service failed; what was fetched is kept and the next run resumes.</summary>
    public const string Failed = "failed";

    /// <summary>Another import was running, so this one did not start (never stored).</summary>
    public const string Skipped = "skipped";
}

/// <summary>What one read of the agenda watcher did (design 8.4).</summary>
public static class AgendaWatchStatuses
{
    /// <summary>Not configured (<c>Agenda:BaseAddress</c> is empty).</summary>
    public const string Off = "off";

    public const string Succeeded = "succeeded";

    /// <summary>The page was read but its layout is not the one the parser knows; nothing changed.</summary>
    public const string Refused = "refused";

    /// <summary>The page could not be fetched, or held no rows.</summary>
    public const string Failed = "failed";
}
