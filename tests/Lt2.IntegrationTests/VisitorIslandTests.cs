using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Owner, 2026-11-28 (design 2: only signed-in features use WebAssembly): a public page serves a visitor its islands as plain
/// HTML, so the browser never downloads or starts the WebAssembly runtime, and says nothing about needing JavaScript; a
/// signed-in session gets the same page with its islands.
/// </summary>
public sealed class VisitorIslandTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Island = "<!--Blazor:{\"type\":\"webassembly\"";

    private static readonly string[] PublicPages = ["/", "/projektai", "/darbotvarke", "/seimas/XVP-0412", "/p/jonas-petraitis", "/statistika"];

    private static async Task<string> PageAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_visitor_gets_public_pages_without_islands_and_a_member_gets_them_with()
    {
        using var visitor = Factory.NewBrowser();
        foreach (var path in PublicPages)
        {
            var html = await PageAsync(visitor, path);
            html.ShouldNotContain(Island, customMessage: path);
            html.ShouldNotContain("id=\"needs-script\"", customMessage: path);
        }

        // What an island shows a visitor is still there, as plain HTML: "Sekti" is a link to sign in that comes back.
        (await PageAsync(visitor, "/seimas/XVP-0412")).ShouldContain("id=\"follow-sign-in-bill\"");

        using var member = Factory.NewBrowser();
        await member.RegisterAndSignInAsync();
        var bill = await PageAsync(member, "/seimas/XVP-0412");
        bill.ShouldContain(Island);
        bill.ShouldContain("id=\"needs-script\"");
    }

    /// <summary>
    /// Design 8.11.5 (owner, 2026-12-29 and 2026-12-30): the plain address of a page about one thing can be shared by anyone, a
    /// bill's before a side is taken too; so can a list of bills or votes (owner, 2027-01-02), but no other list. Only a member's button knows where to ask for their invitation
    /// code (owner, 2027-01-01), and the code is not in the page. Organisations, members, summaries and the support campaign:
    /// their own tests.
    /// </summary>
    [Fact]
    public async Task A_visitor_and_a_member_can_share_a_page_about_one_thing_or_a_list_of_bills_and_only_a_members_link_asks_for_their_code()
    {
        using var visitor = Factory.NewBrowser();
        using var member = Factory.NewBrowser();
        await member.RegisterAndSignInAsync();
        var code = (await member.GetJsonAsync<MyInvitationResponse>(ApiRoutes.Me.Invitation)).Code;
        foreach (var browser in new[] { visitor, member })
        {
            foreach (var path in new[] { "/seimas/XVP-0412", "/p/jonas-petraitis", "/frakcijos/reformu-partijos-frakcija", "/komitetai/biudzeto-ir-finansu-komitetas", "/projektai", "/projektai/uzdaryti", "/projektai/pasiulymai", "/darbotvarke", "/seimas/balsavimai", "/p/jonas-petraitis/balsavimai" })
            {
                var html = await PageAsync(browser, path + "?rodyti=30");
                html.ShouldContain($"id=\"share\" aria-label=\"Dalintis\" title=\"Dalintis\" data-share=\"{path}\"", customMessage: path);
                html.ShouldContain("js/lt2-share");
                html.Contains($"data-share-code=\"{ApiRoutes.Me.Invitation}\"", StringComparison.Ordinal).ShouldBe(browser == member, path);
                html.Contains("data-copied-code=", StringComparison.Ordinal).ShouldBe(browser == member, path);
                html.ShouldNotContain(code, Case.Insensitive, path);
            }

            foreach (var list in new[] { "/", "/seimo-nariai", "/organizacijos", "/statistika" })
            {
                (await PageAsync(browser, list)).ShouldNotContain("data-share=", customMessage: list);
            }
        }
    }
}
