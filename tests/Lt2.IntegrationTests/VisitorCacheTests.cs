using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Agenda;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 9.5, the visitors' copy: a signed-out visitor's public page is answered from a copy kept a few seconds, which is
/// the same for every visitor; a write through the API evicts the copies it changed; a session (even an ended one), a
/// private, token or API address, and an answer that sets a cookie are never kept.
/// </summary>
public sealed partial class VisitorCacheTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Bill = AppealSteps.ThirdBill;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_visitor_gets_the_kept_copy_until_a_side_taken_through_the_api_evicts_it_and_a_session_never_does()
    {
        await Database.FreeBillAsync(Bill);
        await using var factory = new CachingFactory(Database);
        var (first, firstEmail) = await factory.MemberAsync();
        using var _first = first;
        (await first.TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var visitor = factory.NewBrowser();
        var (kept, keptAge) = await PageAsync(visitor, "/seimas/" + Bill);
        keptAge.ShouldBeNull("the first visitor's page is rendered");
        Score(kept).ShouldBe("1 : 0");

        // The side goes without the API (nothing is evicted): another visitor still gets the kept copy, byte for byte.
        await Database.ExecuteAsync("DELETE FROM appeals.position WHERE user_id = @u", ("u", await Database.UserIdAsync(firstEmail)));
        using var other = factory.NewBrowser();
        var (copy, copyAge) = await PageAsync(other, "/seimas/" + Bill);
        copyAge.ShouldNotBeNull("answered from the copy");
        copy.ShouldBe(kept);

        // A signed-in member is never answered from it: their page is rendered and shows the side gone.
        var (mine, mineAge) = await PageAsync(first, "/seimas/" + Bill);
        mineAge.ShouldBeNull();
        Score(mine).ShouldBe("0 : 0");

        // Nor a browser whose session ended but which still sends the session cookie.
        var (ended, endedEmail) = await factory.MemberAsync();
        using var _ended = ended;
        await Database.ExecuteAsync("DELETE FROM identity.session WHERE user_id = @u", ("u", await Database.UserIdAsync(endedEmail)));
        var (endedPage, endedAge) = await PageAsync(ended, "/seimas/" + Bill);
        endedAge.ShouldBeNull();
        Score(endedPage).ShouldBe("0 : 0");

        // A side taken through the API evicts the bill's copy before its answer: the next visitor sees it.
        var (second, _) = await factory.MemberAsync();
        using var _second = second;
        (await second.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var (fresh, freshAge) = await PageAsync(other, "/seimas/" + Bill);
        freshAge.ShouldBeNull();
        Score(fresh).ShouldBe("0 : 1");
        await Database.FreeBillAsync(Bill);
    }

    /// <summary>blazor.web.js compares the header with "allow" exactly; with another case every kept page was a full page load (found 2026-12-23).</summary>
    [Fact]
    public async Task A_kept_page_lets_blazor_patch_it_in_as_a_rendered_one_does()
    {
        await using var factory = new CachingFactory(Database);
        using var visitor = factory.NewBrowser();
        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/metodika");
            request.Headers.TryAddWithoutValidation("Accept", "text/html; blazor-enhanced-nav=on");
            using var response = await visitor.Client.SendAsync(request, Ct);
            response.Headers.Age.HasValue.ShouldBe(i == 1, "the second is the kept copy");
            response.Headers.GetValues("blazor-enhanced-nav").Single().ShouldBe("allow");
        }
    }

    [Fact]
    public async Task A_kept_page_still_carries_the_security_headers_and_another_query_is_another_copy()
    {
        await using var factory = new CachingFactory(Database);
        using var visitor = factory.NewBrowser();
        using (var first = await visitor.Client.GetAsync("/seimo-nariai", Ct))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var hit = await visitor.Client.GetAsync("/seimo-nariai", Ct);
        hit.Headers.Age.ShouldNotBeNull();
        hit.Headers.GetValues("Content-Security-Policy").Single().ShouldStartWith("default-src 'self'");
        hit.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        hit.Headers.Contains("Set-Cookie").ShouldBeFalse();

        using var query = await visitor.Client.GetAsync("/seimo-nariai?q=Petraitis", Ct);
        query.Headers.Age.ShouldBeNull("another query is rendered for itself");
        using var otherCase = await visitor.Client.GetAsync("/SEIMO-NARIAI", Ct);
        otherCase.Headers.Age.ShouldBeNull("the path is kept as typed");
    }

    [Fact]
    public async Task Private_token_and_api_addresses_are_never_kept()
    {
        await using var factory = new CachingFactory(Database);
        using var visitor = factory.NewBrowser();
        string[] never =
        [
            "/prisijungti", "/paskyra", "/moderavimas", "/administravimas/nustatymai", "/seimo-narys/perimti", "/organizacijos/nauja",
            "/laiskai/nebegauti/" + new string('a', 43), "/suvestines/nustatymai/" + new string('b', 43), "/atsiliepimai",
            ParliamentRoutes.Mps, ApiRoutes.Auth.Antiforgery, "/nerasta-tokio-puslapio",
        ];
        foreach (var path in never)
        {
            (await visitor.Client.GetAsync(path, Ct)).Dispose();
            using var again = await visitor.Client.GetAsync(path, Ct);
            again.Headers.Age.ShouldBeNull(path);
        }

        // The check can fail: a public page asked twice is answered from the copy.
        (await visitor.Client.GetAsync("/statistika", Ct)).Dispose();
        using var kept = await visitor.Client.GetAsync("/statistika", Ct);
        kept.Headers.Age.ShouldNotBeNull();
    }

    [Fact]
    public async Task An_answer_that_sets_a_cookie_is_not_kept()
    {
        var agenda = new CountingAgenda();
        await using var factory = new CachingFactory(Database, agenda);
        using var visitor = factory.NewBrowser();

        agenda.SetsCookie = true;
        (await visitor.Client.GetAsync("/darbotvarke", Ct)).Dispose();
        using (var again = await visitor.Client.GetAsync("/darbotvarke", Ct))
        {
            again.Headers.Age.ShouldBeNull();
        }

        agenda.Reads.ShouldBe(2);

        // Without the cookie the same page is kept: the second visit reads nothing.
        agenda.SetsCookie = false;
        (await visitor.Client.GetAsync("/darbotvarke", Ct)).Dispose();
        using (var kept = await visitor.Client.GetAsync("/darbotvarke", Ct))
        {
            kept.Headers.Age.ShouldNotBeNull();
        }

        agenda.Reads.ShouldBe(3);
    }

    /// <summary>
    /// What the copy rests on: every page on <see cref="VisitorCache.Pages"/> renders byte for byte the same for two visitors,
    /// one of whom carries the request-forgery cookie and asks by enhanced navigation's header, and sets no cookie and nothing
    /// that forbids keeping it. Rendered afresh (the shared factory keeps no copy).
    /// </summary>
    [Fact]
    public async Task Every_kept_page_is_the_same_for_every_visitor()
    {
        using var setup = NewBrowser();
        var votes = JsonDocument.Parse(await (await setup.Client.GetAsync(ParliamentRoutes.Votes, Ct)).Content.ReadAsStringAsync(Ct));
        var vote = votes.RootElement.GetProperty("items")[0].GetProperty("summary").GetProperty("vote").GetProperty("id").GetInt64();
        var faction = JsonDocument.Parse(await (await setup.Client.GetAsync(ParliamentRoutes.Factions, Ct)).Content.ReadAsStringAsync(Ct))
            .RootElement[0].GetProperty("slug").GetString();
        var committee = JsonDocument.Parse(await (await setup.Client.GetAsync(ParliamentRoutes.Committees, Ct)).Content.ReadAsStringAsync(Ct))
            .RootElement[0].GetProperty("slug").GetString();
        var (member, _, profileId) = await Factory.PublicMemberAsync();
        using var _m = member;
        var organisation = await member.RegisterOrganisationAsync();

        // A week's summary page needs a summary made in that week: the first the list links to, when an earlier test made one.
        var digest = DigestLinkRegex().Match(await setup.Client.GetStringAsync("/suvestines", Ct)) is { Success: true } link ? link.Value : null;
        var paths = new Dictionary<string, string>
        {
            ["/"] = "/", ["/darbotvarke"] = "/darbotvarke", ["/projektai"] = "/projektai", ["/projektai/uzdaryti"] = "/projektai/uzdaryti",
            ["/seimas/{Number}"] = "/seimas/XVP-0412", ["/seimas/{Number}/istorija"] = "/seimas/XVP-0412/istorija",
            ["/seimas/balsavimai"] = "/seimas/balsavimai", ["/seimas/balsavimai/{Id:long}"] = $"/seimas/balsavimai/{vote}",
            ["/seimo-nariai"] = "/seimo-nariai", ["/p/{Slug}"] = "/p/jonas-petraitis", ["/p/{Slug}/balsavimai"] = "/p/jonas-petraitis/balsavimai",
            ["/frakcijos/{Slug}"] = $"/frakcijos/{faction}", ["/komitetai/{Slug}"] = $"/komitetai/{committee}",
            ["/organizacijos"] = "/organizacijos", ["/o/{Slug}"] = $"/o/{organisation.Slug}", ["/nariai/{Id}"] = $"/nariai/{profileId}",
            ["/statistika"] = "/statistika", ["/suvestines"] = "/suvestines", ["/suvestines/{Date}"] = digest ?? "",
            ["/metodika"] = "/metodika", ["/seimo-duomenys"] = "/seimo-duomenys", ["/taisykles"] = "/taisykles", ["/privatumas"] = "/privatumas",
            ["/moderavimo-taisykles"] = "/moderavimo-taisykles", ["/kontaktai"] = "/kontaktai",
        };
        paths.Keys.ShouldBe(VisitorCache.Pages, ignoreOrder: true, "every kept page is checked here");

        using var plain = NewBrowser();
        using var other = NewBrowser();
        (await other.Client.GetAsync(ApiRoutes.Auth.Antiforgery, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var path in paths.Values.Where(p => p.Length > 0))
        {
            var address = await CurrentAddressAsync(plain, path);
            using var a = await plain.Client.GetAsync(address, Ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("Accept", "text/html; blazor-enhanced-nav=on");
            using var b = await other.Client.SendAsync(request, Ct);
            using var c = await other.Client.GetAsync(address, Ct);
            foreach (var response in new[] { a, b, c })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK, address);
                response.Headers.Contains("Set-Cookie").ShouldBeFalse(address);
                (response.Headers.CacheControl?.NoStore ?? false).ShouldBeFalse(address);
            }

            var ha = await a.Content.ReadAsStringAsync(Ct);
            PersistedTokens(await b.Content.ReadAsStringAsync(Ct)).ShouldBeEmpty(address);
            PersistedTokens(ha).ShouldBeEmpty(address);
            (await c.Content.ReadAsStringAsync(Ct)).ShouldBe(ha, address);
        }
    }

    /// <summary>
    /// A member's page still carries the request-forgery token for its islands, under the key Blazor's own provider uses (so
    /// the browser's provider restores it), and that token is accepted by a write through the API.
    /// </summary>
    [Fact]
    public async Task A_members_page_carries_a_working_token_under_blazors_own_key()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var html = await member.Client.GetStringAsync("/seimas/" + AppealSteps.TaxBill, Ct);

        var type = typeof(Microsoft.AspNetCore.Components.Forms.AntiforgeryStateProvider);
        var key = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join('.', type.Assembly.FullName, type.FullName, "CurrentToken"))));
        var tokens = PersistedTokenEntries(html);
        tokens.Keys.ShouldBe([key]);

        using var request = new HttpRequestMessage(HttpMethod.Put, Lt2.Api.Contracts.Follows.FollowRoutes.BillOf(AppealSteps.TaxBill));
        request.Headers.Add(ApiHeaders.Antiforgery, tokens[key]);
        using var follow = await member.Client.SendAsync(request, Ct);
        follow.StatusCode.ShouldBe(HttpStatusCode.NoContent, await follow.Content.ReadAsStringAsync(Ct));
        (await member.SendAsync(HttpMethod.Delete, Lt2.Api.Contracts.Follows.FollowRoutes.BillOf(AppealSteps.TaxBill))).Dispose();
    }

    [Fact]
    public void The_kept_pages_are_pages_of_the_site_and_none_is_private()
    {
        var routes = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Components.Endpoints.ComponentTypeMetadata>() is not null)
            .Select(e => e.RoutePattern.RawText)
            .ToHashSet();
        foreach (var page in VisitorCache.Pages)
        {
            routes.ShouldContain(page);
            var path = new PathString(page.Split('{')[0].TrimEnd('/') is { Length: > 0 } p ? p : "/");
            Lt2.Web.Security.SecurityHeaders.IsPrivatePage(path).ShouldBeFalse(page);
            Lt2.Web.Security.SecurityHeaders.IsMpLinkPage(path).ShouldBeFalse(page);
            Lt2.Web.Security.SecurityHeaders.IsStopLinkPage(path).ShouldBeFalse(page);
        }
    }

    private static async Task<string> CurrentAddressAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path, Ct);
        return response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.PermanentRedirect
            ? response.Headers.Location!.OriginalString
            : path;
    }

    private static async Task<(string Html, TimeSpan? Age)> PageAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return (await response.Content.ReadAsStringAsync(Ct), response.Headers.Age);
    }

    /// <summary>The request-forgery tokens in the page's persisted WebAssembly state (base64 JSON whose values are base64 JSON).</summary>
    private static List<string> PersistedTokens(string html) => [.. PersistedTokenEntries(html).Values];

    /// <summary>The persisted state's request-forgery tokens by their key.</summary>
    private static Dictionary<string, string> PersistedTokenEntries(string html)
    {
        var tokens = new Dictionary<string, string>();
        foreach (Match state in PersistedStateRegex().Matches(html))
        {
            using var outer = JsonDocument.Parse(Convert.FromBase64String(state.Groups[1].Value));
            foreach (var entry in outer.RootElement.EnumerateObject())
            {
                var inner = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(entry.Value.GetString()!));
                if (inner.Contains("formFieldName", StringComparison.Ordinal) && TokenRegex().Match(inner) is { Success: true } token)
                {
                    tokens[entry.Name] = token.Groups[1].Value;
                }
            }
        }

        return tokens;
    }

    [GeneratedRegex("/suvestines/\\d{4}-\\d{2}-\\d{2}")]
    private static partial Regex DigestLinkRegex();

    [GeneratedRegex("<!--Blazor-WebAssembly-Component-State:([A-Za-z0-9+/=]+)-->")]
    private static partial Regex PersistedStateRegex();

    [GeneratedRegex("\"value\":\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private static string Score(string html) =>
        SideCountRegex().Matches(html) is { Count: 2 } sides ? string.Join(" : ", sides.Select(m => m.Groups[1].Value)) : "(none)";

    [GeneratedRegex("id=\"count-(?:for|against)\">([^<]*)<")]
    private static partial Regex SideCountRegex();

    /// <summary>The agenda as the server reads it, counted; when asked, the page's answer sets a cookie.</summary>
    private sealed class CountingAgenda
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public bool SetsCookie { get; set; }

        public void Read(HttpContext? context)
        {
            Interlocked.Increment(ref _reads);
            if (SetsCookie)
            {
                context?.Response.Cookies.Append("test-cookie", "1", new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax });
            }
        }
    }

    private sealed class CountedAgendaApi(IAgendaApi inner, CountingAgenda counter, IHttpContextAccessor accessor) : IAgendaApi
    {
        public Task<ApiResult<AgendaResponse>> GetAgendaAsync(CancellationToken cancellationToken = default)
        {
            counter.Read(accessor.HttpContext);
            return inner.GetAgendaAsync(cancellationToken);
        }
    }

    /// <summary>The web application keeping visitors' copies long enough that no step of a test outlives them.</summary>
    private sealed class CachingFactory(DatabaseFixture database, CountingAgenda? agenda = null) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("VisitorCache:Seconds", "600");
            if (agenda is not null)
            {
                builder.ConfigureTestServices(services => services.AddScoped<IAgendaApi>(provider => new CountedAgendaApi(
                    provider.GetRequiredService<ServerAgendaApi>(), agenda, provider.GetRequiredService<IHttpContextAccessor>())));
            }
        }
    }
}
