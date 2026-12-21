using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
/// Configuration section <c>ESeimas</c>: e-seimas, for a server the Seimas lets through, where the sitting days' draft agenda
/// documents are read (design 8.4, "Reading the draft agenda"). Empty <see cref="BaseAddress"/> means nothing reads
/// e-seimas; its host joins the outbound allowlist when set.
/// </summary>
internal sealed class ESeimasOptions
{
    public const string Section = "ESeimas";

    /// <summary><c>https://e-seimas.lrs.lt/</c>; empty: off.</summary>
    public Uri? BaseAddress { get; set; }

    public double TimeoutSeconds { get; set; } = 60;
}

/// <summary>
/// Design 8.4, "Reading the draft agenda", run by the worker: finds the upcoming sitting days' draft agenda documents through
/// e-seimas's document search (and, for a day the search does not list, the e-seimas address its last entry named), reads
/// each document's text, keeps it raw as the watcher keeps its pages
/// (<see cref="AgendaSnapshot"/>, once per distinct text, 90 days after its last read), and unless the day already holds the
/// document as it reads now, saves the day through <see cref="IAgendaEntries"/> by the system, after the checks of
/// <see cref="AgendaDocumentRules"/>. A document it cannot read, or a day that fails a check, changes nothing.
/// </summary>
internal sealed partial class AgendaDocumentReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    IAgendaEntries entries,
    TimeProvider clock,
    ILogger<AgendaDocumentReader> logger) : IAgendaDocuments
{
    public const string HttpClientName = "e-seimas";

    /// <summary>e-seimas's document search page, relative to the base address.</summary>
    public const string SearchPath = "portal/documentSearch/lt";

    /// <summary>An e-seimas document of the kind TAK (the agendas, stenograms, protocols): its portal or text address.</summary>
    [GeneratedRegex(@"^https://e-seimas\.lrs\.lt/(?:portal/legalAct/lt|rs/legalact)/TAK/(?<id>[0-9a-fA-F]{32})/?$", RegexOptions.CultureInvariant)]
    private static partial Regex TakAddress();

    /// <summary>The document's id when <paramref name="address"/> is a TAK document's portal or text address; null otherwise.</summary>
    public static string? DocumentId(string? address) =>
        address is not null && TakAddress().Match(address.Split('?', '#')[0]) is { Success: true } m ? m.Groups["id"].Value.ToLowerInvariant() : null;

    /// <summary>The portal address of a TAK document, the one people open and the entry names.</summary>
    public static string PortalAddress(string id) => "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + id;

    public async Task<IReadOnlyList<AgendaDocumentOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return [];
        }

        var today = VilniusTime.Today(clock);
        var outcomes = new List<AgendaDocumentOutcome>();
        var (found, problem) = await SearchAsync(baseAddress, cancellationToken);
        if (problem is not null)
        {
            outcomes.Add(new AgendaDocumentOutcome(new Uri(baseAddress, SearchPath).ToString(), null, AgendaDocumentStatuses.Failed, ReadingProblems.SearchFailed, problem));
        }

        foreach (var (id, day) in Documents(found.Where(h => h.Day >= today).ToList(), await EnteredAsync(today, cancellationToken)))
        {
            outcomes.Add(await ReadAsync(baseAddress, id, day, today, cancellationToken));
        }

        var problems = outcomes.Where(o => o.Status is AgendaDocumentStatuses.Held or AgendaDocumentStatuses.Failed).ToList();
        foreach (var outcome in problems)
        {
            logger.LogError("Agenda document {Address} ({Day}) {Status}: {Problem} {Detail}", outcome.Address, outcome.Day, outcome.Status, outcome.Problem, outcome.Detail);
        }

        await NoteAsync(problems, cancellationToken);

        logger.LogInformation(
            "Agenda documents read: {Documents}, saved {Saved}, unchanged {Unchanged}",
            outcomes.Count, outcomes.Count(o => o.Status == AgendaDocumentStatuses.Saved), outcomes.Count(o => o.Status == AgendaDocumentStatuses.Unchanged));
        return outcomes;
    }

    /// <summary>
    /// The documents to read, a day once and a document once, by day: each upcoming day the search found, with its newest
    /// document; and each day entered from an e-seimas document that the search did not find (it failed, or lists the day
    /// no longer), with that document.
    /// </summary>
    internal static IReadOnlyList<(string Id, DateOnly Day)> Documents(IReadOnlyList<AgendaSearchHit> found, IReadOnlyList<(string Id, DateOnly Day)> entered) =>
        found.Select(h => (h.Id, h.Day))
            .Concat(entered.Where(e => found.All(h => h.Day != e.Day)))
            .DistinctBy(d => d.Id)
            .OrderBy(d => d.Day)
            .ToList();

    /// <summary>The e-seimas TAK document of each day's last entry, from today on.</summary>
    private async Task<IReadOnlyList<(string Id, DateOnly Day)>> EnteredAsync(DateOnly today, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var latest = await db.AgendaEntries
            .Where(e => e.PlannedDate >= today)
            .GroupBy(e => e.PlannedDate)
            .Select(g => g.OrderByDescending(e => e.EnteredAt).Select(e => new { e.PlannedDate, e.SourceUrl }).First())
            .ToListAsync(cancellationToken);
        return latest
            .Select(e => (Id: DocumentId(e.SourceUrl), Day: e.PlannedDate))
            .Where(e => e.Id is not null)
            .Select(e => (e.Id!, e.Day))
            .ToList();
    }

    /// <summary>The document the day's last entry named, or null when the day has none.</summary>
    private async Task<string?> LastSourceAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.AgendaEntries.Where(e => e.PlannedDate == day).OrderByDescending(e => e.EnteredAt)
            .Select(e => e.SourceUrl).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Runs e-seimas's document search for the kind "Darbotvarkė" and the words "posėdžių darbotvarkė" as a browser runs it
    /// (<see cref="AgendaSearch"/>): the search page, whose session cookies go back with the partial request that presses
    /// the search button. Gives the sitting days' agendas found, or why the search failed. Its answers are not kept: they
    /// only point to the documents, which are.
    /// </summary>
    private async Task<(IReadOnlyList<AgendaSearchHit> Found, string? Problem)> SearchAsync(Uri baseAddress, CancellationToken cancellationToken)
    {
        try
        {
            using var client = http.CreateClient(HttpClientName);
            string page;
            List<string> cookies;
            using (var response = await client.GetAsync(new Uri(baseAddress, SearchPath), cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                page = await response.Content.ReadAsStringAsync(cancellationToken);
                cookies = response.Headers.TryGetValues("Set-Cookie", out var set)
                    ? set.Select(c => c.Split(';')[0].Trim()).Where(c => c.Contains('=', StringComparison.Ordinal)).ToList()
                    : [];
            }

            if (AgendaSearch.Form(page) is not { } form)
            {
                return ([], "no-form");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseAddress, form.Action.TrimStart('/')))
            {
                Content = new FormUrlEncodedContent(AgendaSearch.Request(form)),
            };
            request.Headers.Add("Faces-Request", "partial/ajax");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies));
            }

            using var answer = await client.SendAsync(request, cancellationToken);
            answer.EnsureSuccessStatusCode();
            var hits = AgendaSearch.Hits(await answer.Content.ReadAsStringAsync(cancellationToken));
            return hits is null ? ([], "no-results") : (hits, null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ([], Reason(ex));
        }
    }

    private async Task<AgendaDocumentOutcome> ReadAsync(Uri baseAddress, string id, DateOnly? expectedDay, DateOnly today, CancellationToken cancellationToken)
    {
        var portal = PortalAddress(id);
        var textUrl = new Uri(baseAddress, $"rs/legalact/TAK/{id}/");
        byte[] body;
        bool synthetic;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.GetAsync(textUrl, cancellationToken);
            response.EnsureSuccessStatusCode();
            body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            synthetic = SyntheticMarker.IsOn(response, body);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return new AgendaDocumentOutcome(portal, expectedDay, AgendaDocumentStatuses.Failed, ReadingProblems.FetchFailed, Reason(ex));
        }

        var parse = AgendaDocumentParser.Parse(Encoding.UTF8.GetString(body));
        var otherDay = parse.Failure is null && expectedDay is { } entered && parse.Day != entered;
        var failure = parse.Failure
            ?? (otherDay ? ReadingProblems.OtherDay : null)
            ?? (parse.Count == 0 ? ReadingProblems.NoBills : null);
        var changed = await KeepAsync(textUrl.ToString(), body, synthetic, failure, parse.Count, cancellationToken);
        if (failure is not null)
        {
            return new AgendaDocumentOutcome(portal, otherDay ? expectedDay : parse.Day, AgendaDocumentStatuses.Failed, failure,
                otherDay ? parse.Day!.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null);
        }

        var day = parse.Day!.Value;
        if (!AgendaEntryRules.DayAccepted(day, today))
        {
            return new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.OutOfRange, null);
        }

        var preview = await entries.PreviewAsync(day, portal, parse.Lines, cancellationToken);
        if (!preview.IsSuccess)
        {
            return preview.Error!.Code == AgendaEntryProblems.Approved
                ? new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Approved, null)
                : new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Held, ReadingProblems.Refused, preview.Error.Code);
        }

        // Unchanged only when the day already holds this document as it reads now: the text is the one last kept, the day's
        // last entry is from this document, and the preview would change nothing. A save that failed or never ran (a held
        // day, a day not yet in range, a worker stopped mid-way) is tried again at the next read, though the text is the same.
        var seen = preview.Value;
        if (!changed && seen.Refused.Count == 0 && seen.Removed.Count == 0 && seen.Count(AgendaEntryChanges.Unchanged) == seen.Bills.Count
            && await LastSourceAsync(day, cancellationToken) == portal)
        {
            return new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Unchanged, null);
        }

        var kept = seen.Count(AgendaEntryChanges.Unchanged) + seen.Count(AgendaEntryChanges.StageChanged);
        if (AgendaDocumentRules.Hold(parse.Count, seen.Refused.Count, seen.Bills.Count, kept, seen.Removed.Count) is { } hold)
        {
            var detail = hold switch
            {
                AgendaDocumentHolds.RefusedLines => Number(seen.Refused.Count),
                AgendaDocumentHolds.CountDiffers => $"{Number(seen.Bills.Count)}/{Number(parse.Count)}",
                _ => $"{Number(seen.Removed.Count)}/{Number(kept + seen.Removed.Count)}",
            };
            return new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Held, hold, detail);
        }

        var saved = await entries.SaveAsync(day, portal, parse.Lines, null, cancellationToken);
        return !saved.IsSuccess
            ? saved.Error!.Code == AgendaEntryProblems.Approved
                ? new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Approved, null)
                : new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Held, ReadingProblems.Refused, saved.Error.Code)
            : new AgendaDocumentOutcome(portal, day, AgendaDocumentStatuses.Saved, null);
    }

    /// <summary>
    /// How a fetch failed, made by the server for the public log: <c>HTTP {status}</c>, or <c>timeout</c>, <c>no-connection</c>,
    /// <c>paused</c> (the circuit breaker) or <c>host-not-allowed</c>. A failed search may also be <c>no-form</c> or <c>no-results</c>.
    /// </summary>
    private static string Reason(Exception ex) => ex switch
    {
        OutboundHostNotAllowedException => "host-not-allowed",
        HttpRequestException { StatusCode: { } status } => $"HTTP {(int)status}",
        HttpRequestException or IOException => "no-connection",
        Polly.CircuitBreaker.BrokenCircuitException => "paused",
        _ => "timeout",
    };

    private static string Number(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Notes each failed or held read for <c>/seimo-duomenys</c> (<see cref="ReadingProblem"/>): the same problem of the same
    /// document again on the same Vilnius day only counts once more. Problems not seen for 90 days are deleted.
    /// </summary>
    private async Task NoteAsync(IReadOnlyList<AgendaDocumentOutcome> problems, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        foreach (var p in problems)
        {
            var code = p.Problem ?? ReadingProblems.FetchFailed;
            var same = await db.ReadingProblems.FirstOrDefaultAsync(
                r => r.Source == ReadingSources.AgendaDocument && r.Address == p.Address && r.Code == code && r.Detail == p.Detail && r.Day == p.Day
                    && r.FirstAt >= dayStart,
                cancellationToken);
            if (same is not null)
            {
                same.LastAt = now;
                same.Times++;
                continue;
            }

            db.ReadingProblems.Add(new ReadingProblem
            {
                Id = Ids.New(clock),
                Source = ReadingSources.AgendaDocument,
                Address = p.Address,
                Day = p.Day,
                Code = code,
                Detail = p.Detail,
                FirstAt = now,
                LastAt = now,
                Times = 1,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.ReadingProblems.Where(r => r.LastAt < now - AgendaWatcher.Retention).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Keeps the text raw (a text the same as the latest kept for the address, read the same way, only moves its last read)
    /// and says whether it is new: a text never kept for the address, or one that differs from the latest.
    /// </summary>
    private async Task<bool> KeepAsync(string address, byte[] body, bool synthetic, string? failure, int rows, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(body));
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var latest = await db.AgendaSnapshots
            .Where(s => s.Url == address)
            .OrderByDescending(s => s.LastFetchedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var same = latest is not null && latest.Sha256 == sha256 && latest.Synthetic == synthetic && latest.Failure == failure;
        if (same)
        {
            latest!.LastFetchedAt = now;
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
                Rows = rows,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return !same;
    }
}
