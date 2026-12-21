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
/// the "Aiškinamasis raštas" its portal page's related-documents tab lists. Both are read as the browser skill reads them,
/// the note first, each with its portal address; nothing is kept. A request that fails, or a page whose form or list is
/// not where it was, is noted for <c>/seimo-duomenys</c> and leaves that document out; a bill with no e-seimas address, or
/// none of whose documents could be read, gives nothing (the summary job tries it again after seven days).
/// </summary>
internal sealed class BillTextReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    TimeProvider clock,
    ILogger<BillTextReader> logger) : IBillTextSource
{
    public bool CanRead => options.Value.BaseAddress is not null;

    /// <summary>The portal address of a bill's text, the address a description rests on.</summary>
    public static string PortalAddress(string id) => "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + id;

    public async Task<IReadOnlyList<BillDocument>?> ReadAsync(string billNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumber);
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return null;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var address = await db.Bills.Where(b => b.Number == billNumber).Select(b => b.ESeimasUrl).FirstOrDefaultAsync(cancellationToken);
        if (BillTextPages.BillDocumentId(address) is not { } id)
        {
            logger.LogInformation("Official texts of {Bill}: no e-seimas address to read them from", billNumber);
            return null;
        }

        var portal = PortalAddress(id);
        var problems = new List<ReadingProblemNote>();
        var documents = new List<BillDocument>();
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);

        var (noteId, relatedProblem) = await ExplanatoryNoteAsync(client, baseAddress, id, cancellationToken);
        if (relatedProblem is not null)
        {
            problems.Add(new ReadingProblemNote(portal, null, ReadingProblems.NoRelated, relatedProblem));
        }

        if (noteId is not null)
        {
            var notePortal = AgendaDocumentReader.PortalAddress(noteId);
            var (note, noteProblem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAK/{noteId}/"), cancellationToken);
            if (noteProblem is not null)
            {
                problems.Add(new ReadingProblemNote(notePortal, null, ReadingProblems.FetchFailed, noteProblem));
            }
            else if (note.Length > 0)
            {
                documents.Add(new BillDocument(BillDocumentKinds.ExplanatoryNote, note, notePortal));
            }
        }

        var (text, textProblem) = await TextAsync(client, new Uri(baseAddress, $"rs/legalact/TAP/{id}/"), cancellationToken);
        if (textProblem is not null)
        {
            problems.Add(new ReadingProblemNote(portal, null, ReadingProblems.FetchFailed, textProblem));
        }
        else if (text.Length > 0)
        {
            documents.Add(new BillDocument(BillDocumentKinds.BillText, text, portal));
        }

        if (problems.Count > 0)
        {
            foreach (var p in problems)
            {
                logger.LogWarning("Official texts of {Bill}: {Address} {Problem} {Detail}", billNumber, p.Address, p.Code, p.Detail);
            }

            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.BillText, problems, cancellationToken);
        }

        logger.LogInformation("Official texts of {Bill}: {Documents} read", billNumber, documents.Count);
        return documents.Count == 0 ? null : documents;
    }

    /// <summary>A document's text as plain paragraphs, or how its fetch failed.</summary>
    private static async Task<(string Text, string? Problem)> TextAsync(HttpClient client, Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(address, cancellationToken);
            response.EnsureSuccessStatusCode();
            return (BillTextPages.PlainText(await response.Content.ReadAsStringAsync(cancellationToken)), null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ("", AgendaDocumentReader.Reason(ex));
        }
    }

    /// <summary>
    /// The id of the bill's explanatory note (null when its related documents list none), or why they could not be listed:
    /// the portal page is read with the session cookies it sets, and its related-documents tab is opened as the browser
    /// opens it.
    /// </summary>
    private static async Task<(string? Id, string? Problem)> ExplanatoryNoteAsync(HttpClient client, Uri baseAddress, string id, CancellationToken cancellationToken)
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
                return (null, "no-form");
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
                ? (BillTextPages.ExplanatoryNote(related)?.Id, null)
                : (null, "no-list");
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return (null, AgendaDocumentReader.Reason(ex));
        }
    }
}
