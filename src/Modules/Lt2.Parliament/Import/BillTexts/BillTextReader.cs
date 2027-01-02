using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.BillTexts;

/// <summary>
/// Design 8.13, "Reading the official texts": the one <see cref="IBillTextSource"/> that reads, in the web host (a moderator's
/// AI draft) and in the worker (the summary job), when <c>ESeimas:BaseAddress</c> is set. The bill's e-seimas address
/// (<c>parliament.bill.e_seimas_url</c>, the latest revision the open data linked) names its text; its explanatory note is
/// the "Aiškinamasis raštas" its portal page's related-documents tab lists, or, when that version came without one, the one of the
/// nearest earlier version that has it, as a kind of its own. Both are read as the browser skill reads them,
/// the bill's own note first (an earlier version's last), each with its portal address; nothing is kept. A request that fails, or a page whose form or list is
/// not where it was, is noted for <c>/seimo-duomenys</c> and leaves that document out; a bill none of whose documents could
/// be read gives nothing (the summary job tries it again after seven days). A bill the Seimas data gave no address for is
/// looked up by its number in e-seimas's document search (<see cref="BillSearch"/>) and the address is stored with the bill;
/// one the search does not find gives nothing (the job tries it again the next day). The bill's comparison version, the
/// "Lyginamasis variantas" of the same tab, is read apart, only when the assistant found the other two not enough.
/// </summary>
internal sealed class BillTextReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    TimeProvider clock,
    ILogger<BillTextReader> logger) : IBillTextSource
{
    /// <summary>How many versions back an explanatory note is looked for: two requests each.</summary>
    private const int EarlierVersionsRead = 5;

    public bool CanRead => options.Value.BaseAddress is not null;

    /// <summary>The portal address of a bill's text, the address a description rests on.</summary>
    public static string PortalAddress(string id) => "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + id;

    public async Task<BillReading> ReadAsync(string billNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return BillReading.Nothing;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (known, document) = await AddressedAsync(db, billNumber, cancellationToken);
        document ??= known ? await FindAsync(db, client, baseAddress, billNumber, cancellationToken) : null;
        if (document is not { } id)
        {
            logger.LogInformation("Official texts of {Bill}: no e-seimas address to read them from", billNumber);
            return BillReading.Nothing;
        }

        var portal = PortalAddress(id);
        var problems = new List<ReadingProblemNote>();
        var documents = new List<BillDocument>();

        var (related, relatedProblem) = await RelatedAsync(client, baseAddress, id, cancellationToken);
        if (relatedProblem is not null)
        {
            problems.Add(new ReadingProblemNote(portal, null, ReadingProblems.NoRelated, relatedProblem));
        }

        var (foundNote, noteKind) = await NoteIdAsync(client, baseAddress, id, related, problems, cancellationToken);
        if (foundNote is { } noteId)
        {
            var notePortal = AgendaDocumentReader.PortalAddress(noteId);
            var (note, noteProblem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAK/{noteId}/"), cancellationToken);
            if (noteProblem is not null)
            {
                problems.Add(new ReadingProblemNote(notePortal, null, ReadingProblems.FetchFailed, noteProblem));
            }
            else if (note.Length > 0)
            {
                documents.Add(new BillDocument(noteKind, note, notePortal));
            }
        }

        var (text, textProblem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAP/{id}/"), cancellationToken);
        if (textProblem is not null)
        {
            problems.Add(new ReadingProblemNote(portal, null, ReadingProblems.FetchFailed, textProblem));
        }
        else if (text.Length > 0)
        {
            // Before an earlier version's note: when both do not fit into a request, the bill's own text is the one it needs.
            documents.Insert(noteKind == BillDocumentKinds.EarlierExplanatoryNote ? 0 : documents.Count, new BillDocument(BillDocumentKinds.BillText, text, portal));
        }

        await NoteAsync(db, billNumber, problems, cancellationToken);
        logger.LogInformation("Official texts of {Bill}: {Documents} read", billNumber, documents.Count);
        return new BillReading(portal, documents);
    }

    /// <summary>
    /// The id of the explanatory note <paramref name="related"/> lists; when there is none, of the nearest earlier version's that has one.
    /// An earlier version whose list cannot be read is added to <paramref name="problems"/> and ends the search.
    /// </summary>
    private static async Task<(string? Id, string Kind)> NoteIdAsync(
        HttpClient client, Uri baseAddress, string id, IReadOnlyList<RelatedDocument> related, List<ReadingProblemNote> problems, CancellationToken cancellationToken)
    {
        var kind = BillDocumentKinds.ExplanatoryNote;
        var read = new HashSet<string>(StringComparer.Ordinal) { id };
        while (true)
        {
            if (BillTextPages.ExplanatoryNote(related)?.Id is { } noteId)
            {
                return (noteId, kind);
            }

            if (read.Count > EarlierVersionsRead || BillTextPages.EarlierVersion(related) is not { } earlier || !read.Add(earlier))
            {
                return (null, kind);
            }

            kind = BillDocumentKinds.EarlierExplanatoryNote;
            (related, var problem) = await RelatedAsync(client, baseAddress, earlier, cancellationToken);
            if (problem is not null)
            {
                problems.Add(new ReadingProblemNote(PortalAddress(earlier), null, ReadingProblems.NoRelated, problem));
                return (null, kind);
            }
        }
    }

    public async Task<BillNote?> ReadNoteAsync(string billNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if ((await AddressedAsync(db, billNumber, cancellationToken)).Id is not { } id)
        {
            return new BillNote(null, null);
        }

        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (related, relatedProblem) = await RelatedAsync(client, baseAddress, id, cancellationToken);
        if (relatedProblem is not null)
        {
            await NoteAsync(db, billNumber, [new ReadingProblemNote(PortalAddress(id), null, ReadingProblems.NoRelated, relatedProblem)], cancellationToken);
            return null;
        }

        var beside = await PackageAsync(db, billNumber, related, cancellationToken);
        if (BillTextPages.ExplanatoryNote(related)?.Id is not { } noteId)
        {
            return new BillNote(null, beside);
        }

        var (note, noteProblem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAK/{noteId}/"), cancellationToken);
        if (noteProblem is not null)
        {
            await NoteAsync(db, billNumber, [new ReadingProblemNote(AgendaDocumentReader.PortalAddress(noteId), null, ReadingProblems.FetchFailed, noteProblem)], cancellationToken);
        }

        return new BillNote(note.Length == 0 ? null : note, beside);
    }

    public async Task<IReadOnlyList<string>?> ReadPackageAsync(string billNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if ((await AddressedAsync(db, billNumber, cancellationToken)).Id is not { } id)
        {
            return null;
        }

        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (related, problem) = await RelatedAsync(client, baseAddress, id, cancellationToken);
        if (problem is not null)
        {
            await NoteAsync(db, billNumber, [new ReadingProblemNote(PortalAddress(id), null, ReadingProblems.NoRelated, problem)], cancellationToken);
            return null;
        }

        return await PackageAsync(db, billNumber, related, cancellationToken);
    }

    /// <summary>The other bills among the documents a bill's page lists: a bill is known by the document its stored address names, however that address is written.</summary>
    private static async Task<IReadOnlyList<string>> PackageAsync(ParliamentDb db, string billNumber, IReadOnlyList<RelatedDocument> related, CancellationToken cancellationToken)
    {
        var listed = related.Where(d => d.Category == "TAP").Select(d => d.Id.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (listed.Count == 0)
        {
            return [];
        }

        var bills = await db.Bills.AsNoTracking().Where(b => b.ESeimasUrl != null && b.ESeimasUrl != "" && b.Number != billNumber)
            .Select(b => new { b.Number, b.ESeimasUrl }).ToListAsync(cancellationToken);
        return bills.Where(b => BillTextPages.BillDocumentId(b.ESeimasUrl) is { } id && listed.Contains(id)).Select(b => b.Number).Order(StringComparer.Ordinal).ToList();
    }

    public async Task<BillDocument?> ReadComparisonAsync(string billNumber, string? address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (options.Value.BaseAddress is not { } baseAddress || BillTextPages.BillDocumentId(address) is not { } id)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (related, relatedProblem) = await RelatedAsync(client, baseAddress, id, cancellationToken);
        if (relatedProblem is not null)
        {
            await NoteAsync(db, billNumber, [new ReadingProblemNote(PortalAddress(id), null, ReadingProblems.NoRelated, relatedProblem)], cancellationToken);
            return null;
        }

        if (BillTextPages.Comparison(related)?.Id is not { } comparisonId)
        {
            logger.LogInformation("Comparison version of {Bill}: none listed", billNumber);
            return null;
        }

        var portal = AgendaDocumentReader.PortalAddress(comparisonId);
        var (text, problem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAK/{comparisonId}/"), cancellationToken, MarkedText.Of);
        if (problem is not null)
        {
            await NoteAsync(db, billNumber, [new ReadingProblemNote(portal, null, ReadingProblems.FetchFailed, problem)], cancellationToken);
            return null;
        }

        logger.LogInformation("Comparison version of {Bill}: {Characters} characters read", billNumber, text.Length);
        return text.Length == 0 ? null : new BillDocument(BillDocumentKinds.Comparison, text, portal);
    }

    /// <summary>What could not be read, in the log and for <c>/seimo-duomenys</c>.</summary>
    private async Task NoteAsync(ParliamentDb db, string billNumber, List<ReadingProblemNote> problems, CancellationToken cancellationToken)
    {
        if (problems.Count == 0)
        {
            return;
        }

        foreach (var p in problems)
        {
            logger.LogWarning("Official texts of {Bill}: {Address} {Problem} {Detail}", billNumber, p.Address, p.Code, p.Detail);
        }

        await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.BillText, problems, cancellationToken);
    }

    /// <summary>Whether a bill has the number, and the id of the document its stored address names.</summary>
    private static async Task<(bool Known, string? Id)> AddressedAsync(ParliamentDb db, string billNumber, CancellationToken cancellationToken)
    {
        var bill = await db.Bills.Where(b => b.Number == billNumber).Select(b => new { b.ESeimasUrl }).FirstOrDefaultAsync(cancellationToken);
        return (bill is not null, BillTextPages.BillDocumentId(bill?.ESeimasUrl));
    }

    /// <summary>
    /// The id of the bill's text as e-seimas's search finds it by the bill's number, its address stored with the bill. When the
    /// import stored one meanwhile that one is the bill's, and its id is the answer; null when the search does not list the bill, or failed (noted for <c>/seimo-duomenys</c>).
    /// </summary>
    private async Task<string?> FindAsync(ParliamentDb db, HttpClient client, Uri baseAddress, string billNumber, CancellationToken cancellationToken)
    {
        var (answer, problem) = await DocumentSearch.RunAsync(client, baseAddress, form => BillSearch.Request(form, billNumber), cancellationToken);
        var (read, id) = problem is null ? BillSearch.Document(answer, billNumber) : default;
        if (!read)
        {
            problem ??= "no-results";
            logger.LogWarning("Address of {Bill}: the search failed: {Problem}", billNumber, problem);
            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.BillText,
                [new ReadingProblemNote(new Uri(baseAddress, DocumentSearch.Path).ToString(), null, ReadingProblems.SearchFailed, problem)], cancellationToken);
            return null;
        }

        if (id is not null)
        {
            var portal = PortalAddress(id);
            var stored = await db.Bills.Where(b => b.Number == billNumber && (b.ESeimasUrl == null || b.ESeimasUrl == ""))
                .ExecuteUpdateAsync(b => b.SetProperty(x => x.ESeimasUrl, portal), cancellationToken);
            if (stored == 0 && (await AddressedAsync(db, billNumber, cancellationToken)).Id is { } given)
            {
                logger.LogInformation("Address of {Bill}: the import gave one while it was looked up", billNumber);
                return given;
            }

            logger.LogInformation("Address of {Bill}: found by its number, {Address}", billNumber, portal);
        }

        return id;
    }

    /// <summary>A document's text as plain paragraphs (or as <paramref name="read"/> reads its HTML), or how its fetch failed.</summary>
    private static async Task<(string Text, string? Problem)> TextAsync(HttpClient client, Uri address, CancellationToken cancellationToken, Func<string, string>? read = null)
    {
        try
        {
            using var response = await client.GetAsync(address, cancellationToken);
            response.EnsureSuccessStatusCode();
            return ((read ?? BillTextPages.PlainText)(await response.Content.ReadAsStringAsync(cancellationToken)), null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ("", AgendaDocumentReader.Reason(ex));
        }
    }

    /// <summary>
    /// The documents the bill's related-documents tab lists, or why they could not be listed: the portal page is read with the
    /// session cookies it sets, and the tab is opened as the browser opens it.
    /// </summary>
    private static async Task<(IReadOnlyList<RelatedDocument> Related, string? Problem)> RelatedAsync(HttpClient client, Uri baseAddress, string id, CancellationToken cancellationToken)
    {
        try
        {
            string page;
            List<string> cookies;
            using (var response = await client.GetAsync(new Uri(baseAddress, $"portal/legalAct/lt/TAP/{id}"), cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                page = await response.Content.ReadAsStringAsync(cancellationToken);
                cookies = response.Headers.TryGetValues("Set-Cookie", out var set)
                    ? set.Select(c => c.Split(';')[0].Trim()).Where(c => c.Contains('=', StringComparison.Ordinal)).ToList()
                    : [];
            }

            if (BillTextPages.Form(page) is not { } form)
            {
                return ([], "no-form");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseAddress, form.Action.TrimStart('/')))
            {
                Content = new FormUrlEncodedContent(BillTextPages.RelatedRequest(form)),
            };
            request.Headers.Add("Faces-Request", "partial/ajax");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies));
            }

            using var answer = await client.SendAsync(request, cancellationToken);
            answer.EnsureSuccessStatusCode();
            return BillTextPages.Related(await answer.Content.ReadAsStringAsync(cancellationToken)) is { } related
                ? (related, null)
                : ([], "no-list");
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ([], AgendaDocumentReader.Reason(ex));
        }
    }
}
