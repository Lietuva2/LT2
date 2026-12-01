using System.Security.Cryptography;
using System.Text;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>
/// Configuration section <c>Agenda</c>: where the upcoming plenary agenda is read from (lrs.lt pages, not the open-data
/// service). Empty <see cref="BaseAddress"/> means the watcher does nothing: nothing fetches lrs.lt unless configured,
/// and the host must also be on <c>Outbound:AllowedHosts</c>.
/// </summary>
internal sealed class AgendaOptions
{
    public const string Section = "Agenda";

    /// <summary>Base address, ending in a slash; local stack: the stand-in. Assumption A7 for the real one.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>The page with the upcoming sittings and their items, relative to <see cref="BaseAddress"/> (A7).</summary>
    public string ListPath { get; set; } = "darbotvarke";

    public double TimeoutSeconds { get; set; } = 60;
}

/// <summary>
/// <c>parliament.agenda_snapshot</c>: an agenda page as fetched, kept raw, then parsed (design 5.1, 8.4). A fetch whose body,
/// stand-in mark and outcome are those of the latest page kept for the address stores nothing new and only moves that
/// row's <see cref="LastFetchedAt"/>; a row not fetched again for <see cref="AgendaWatcher.Retention"/> is deleted.
/// </summary>
internal sealed class AgendaSnapshot
{
    public Guid Id { get; set; }

    public string Url { get; set; } = "";

    public string Sha256 { get; set; } = "";

    public byte[] Body { get; set; } = [];

    public bool Synthetic { get; set; }

    /// <summary>When this body was first fetched.</summary>
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>When this body was last fetched: the watcher's last read of the page while it stays the same.</summary>
    public DateTimeOffset LastFetchedAt { get; set; }

    /// <summary>Why the page could not be read; null when it was.</summary>
    public string? Failure { get; set; }

    public int Rows { get; set; }
}

/// <summary>
/// <c>parliament.planned_item</c> (design 5.1): a bill planned for a sitting. Rows from the agenda page are replaced when
/// the date or stage moves (the old row gets <c>gone_at</c>); a moderator's row (source <c>moderator</c>) takes precedence
/// over scraped ones for the same bill until a moderator changes it again.
/// </summary>
internal sealed class PlannedItem
{
    public Guid Id { get; set; }

    public string BillNumber { get; set; } = "";

    public DateOnly PlannedDate { get; set; }

    public string? Stage { get; set; }

    /// <summary>
    /// The bill's place in its day's agenda, 1 first (design 8.11.1, "The order within a day"): an entered line's place in the
    /// day's text, the approved agenda's order (its sittings by time, each in its own order), the watcher's page order; null for
    /// a moderator's row, which takes the place of the bill's other row of that day (<see cref="Infrastructure.PlannedAgenda"/>).
    /// </summary>
    public int? Position { get; set; }

    public string? SourceUrl { get; set; }

    /// <summary>One of <see cref="PlannedSources"/>.</summary>
    public string Source { get; set; } = PlannedSources.Agenda;

    public DateTimeOffset FirstSeen { get; set; }

    public DateTimeOffset LastSeen { get; set; }

    public DateTimeOffset? GoneAt { get; set; }

    /// <summary>The moderator who entered or confirmed it.</summary>
    public Guid? ConfirmedBy { get; set; }

    public string? Note { get; set; }
}

/// <summary>The agenda watcher (design 8.4, 6.8), run by the worker.</summary>
internal sealed class AgendaWatcher(
    IHttpClientFactory http,
    IOptions<AgendaOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    TimeProvider clock,
    ILogger<AgendaWatcher> logger) : IAgendaWatch
{
    public const string HttpClientName = "lrs-agenda";

    /// <summary>The failure recorded for a page with sitting dates and no bill while planned items exist.</summary>
    internal const string EmptyPage = "sitting dates but no bill found while planned items exist: the page layout may have changed";

    /// <summary>
    /// How long a kept page lasts after its last fetch (owner, 2026-11-29): nothing reads an older one; the parsed rows live in
    /// <c>planned_item</c>, and no re-import or parser change reads the pages again.
    /// </summary>
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    public async Task<AgendaOutcome> RunAsync(CancellationToken cancellationToken)
    {
        await PurgeAsync(cancellationToken);
        if (options.Value.BaseAddress is null)
        {
            return new AgendaOutcome(AgendaWatchStatuses.Off, 0, 0, null);
        }

        var url = new Uri(options.Value.BaseAddress, options.Value.ListPath);
        byte[] body;
        bool synthetic;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            synthetic = SyntheticMarker.IsOn(response, body);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            // Alerting (design 9.4): an error line and a failed run. The last good dates and the moderators' corrections
            // stay. A host off the allowlist is a configuration error, reported the same way.
            logger.LogError(ex, "Agenda page could not be fetched ({Reason}); planned dates unchanged", ex.GetType().Name);
            return new AgendaOutcome(AgendaWatchStatuses.Failed, 0, 0, ex is OutboundHostNotAllowedException ? "host not allowed" : "fetch failed");
        }

        var html = Encoding.UTF8.GetString(body);
        var parse = AgendaParser.Parse(html, url.ToString());
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Design 6.8: a page with sitting dates but not one bill, while planned items exist, changes nothing.
        var today = VilniusTime.DateOf(now);
        var empty = parse.Succeeded && parse.Rows.Count == 0
            && await db.PlannedItems.AnyAsync(p => p.GoneAt == null && p.PlannedDate >= today, cancellationToken);
        var failure = empty ? EmptyPage : parse.Failure;
        var address = url.ToString();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(body));
        var latest = await db.AgendaSnapshots
            .Where(s => s.Url == address)
            .OrderByDescending(s => s.LastFetchedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is not null && latest.Sha256 == sha256 && latest.Synthetic == synthetic && latest.Failure == failure)
        {
            // The same page read the same way: no second copy, only the time of the last read moves.
            latest.LastFetchedAt = now;
        }
        else
        {
            db.AgendaSnapshots.Add(new AgendaSnapshot
            {
                Id = Ids.New(clock),
                Url = address,
                Sha256 = sha256,
                Body = ParliamentImporter.Compress(body),
                Synthetic = synthetic,
                FetchedAt = now,
                LastFetchedAt = now,
                Failure = failure,
                Rows = parse.Rows.Count,
            });
        }

        if (failure is not null)
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogError("Agenda page refused: {Failure}; planned dates unchanged until a moderator or a readable page changes them", failure);
            return new AgendaOutcome(empty ? AgendaWatchStatuses.Failed : AgendaWatchStatuses.Refused, parse.Rows.Count, 0, failure);
        }

        var changes = await ApplyAsync(db, parse.Rows, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Agenda read: {Rows} planned items, {Changes} changes", parse.Rows.Count, changes);
        return new AgendaOutcome(AgendaWatchStatuses.Succeeded, parse.Rows.Count, changes, null);
    }

    /// <summary>Deletes the kept pages not fetched again within <see cref="Retention"/>, also while the watcher is off.</summary>
    private async Task PurgeAsync(CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow() - Retention;
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var removed = await db.AgendaSnapshots.Where(s => s.LastFetchedAt < before).ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            logger.LogInformation("Agenda housekeeping removed {Rows} kept pages", removed);
        }
    }

    /// <summary>
    /// Brings the agenda rows in line with the page: unchanged rows are seen again, a moved date or stage replaces the
    /// row, and a future item missing from the page is marked gone. Moderator rows are never touched here.
    /// </summary>
    private async Task<int> ApplyAsync(ParliamentDb db, IReadOnlyList<AgendaRow> rows, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var today = VilniusTime.DateOf(now);
        var active = await db.PlannedItems.Where(p => p.Source == PlannedSources.Agenda && p.GoneAt == null).ToListAsync(cancellationToken);
        var changes = 0;
        var placed = new Dictionary<DateOnly, int>();
        foreach (var row in rows)
        {
            // A bill's place in its day is the page's order of that day's rows.
            var position = placed[row.SittingDate] = placed.GetValueOrDefault(row.SittingDate) + 1;
            var same = active.FirstOrDefault(p => p.BillNumber == row.BillNumber && p.PlannedDate == row.SittingDate && p.Stage == row.Stage);
            if (same is not null)
            {
                same.LastSeen = now;
                same.SourceUrl = row.SourceUrl;
                same.Position = position;
                continue;
            }

            db.PlannedItems.Add(new PlannedItem
            {
                Id = Ids.New(clock),
                BillNumber = row.BillNumber,
                PlannedDate = row.SittingDate,
                Stage = row.Stage,
                Position = position,
                SourceUrl = row.SourceUrl,
                Source = PlannedSources.Agenda,
                FirstSeen = now,
                LastSeen = now,
            });
            changes++;
        }

        foreach (var item in active.Where(p => p.PlannedDate >= today
            && !rows.Any(r => r.BillNumber == p.BillNumber && r.SittingDate == p.PlannedDate && r.Stage == p.Stage)))
        {
            item.GoneAt = now;
            changes++;
        }

        return changes;
    }
}
