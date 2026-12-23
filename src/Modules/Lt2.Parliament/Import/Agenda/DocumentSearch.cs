using Lt2.Parliament.Import.Client;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;

namespace Lt2.Parliament.Import.Agenda;

/// <summary>
/// Runs e-seimas's document search as a browser runs it (<see cref="AgendaSearch"/> reads its form and answer): the search
/// page, whose session cookies go back with the partial request that presses the search button. Used for the draft agendas
/// (design 8.4) and for a bill's address by its number (design 8.13). Nothing is kept: the answers only point to documents.
/// </summary>
internal static class DocumentSearch
{
    public const string Path = "portal/documentSearch/lt";

    /// <summary>
    /// The search's answer, or how it failed: an HTTP status or no answer (<see cref="AgendaDocumentReader.Reason"/>), or
    /// <c>no-form</c> when the page's form is not there or <paramref name="fill"/> cannot fill it (gives null).
    /// </summary>
    public static async Task<(string Answer, string? Problem)> RunAsync(
        HttpClient client, Uri baseAddress, Func<AgendaSearchForm, IReadOnlyList<KeyValuePair<string, string>>?> fill, CancellationToken cancellationToken)
    {
        try
        {
            string page;
            List<string> cookies;
            using (var response = await client.GetAsync(new Uri(baseAddress, Path), cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                page = await response.Content.ReadAsStringAsync(cancellationToken);
                cookies = response.Headers.TryGetValues("Set-Cookie", out var set)
                    ? set.Select(c => c.Split(';')[0].Trim()).Where(c => c.Contains('=', StringComparison.Ordinal)).ToList()
                    : [];
            }

            if (AgendaSearch.Form(page) is not { } form || fill(form) is not { } fields)
            {
                return ("", "no-form");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseAddress, form.Action.TrimStart('/')))
            {
                Content = new FormUrlEncodedContent(fields),
            };
            request.Headers.Add("Faces-Request", "partial/ajax");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies));
            }

            using var answer = await client.SendAsync(request, cancellationToken);
            answer.EnsureSuccessStatusCode();
            return (await answer.Content.ReadAsStringAsync(cancellationToken), null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return ("", AgendaDocumentReader.Reason(ex));
        }
    }
}
