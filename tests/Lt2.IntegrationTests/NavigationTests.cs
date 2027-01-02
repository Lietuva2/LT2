using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.21: the menu, the account item and the footer as the server renders them. Nothing that says who the person is is in
/// the page as served: the header is the same for every member (the sign-out form's antiforgery token aside), and says of a session
/// only that it is a staff session, an MP's, or still to accept the terms (owner, 2026-12-31). The
/// footer, with the terms and the privacy notice (8.22), is on every page: public, a member's, and a page opened from an
/// MP's email link.
/// </summary>
public sealed partial class NavigationTests(DatabaseFixture database) : ApiTest(database)
{
    [GeneratedRegex("<header class=\"page top\">.*?</header>", RegexOptions.Singleline)]
    private static partial Regex Header();

    [GeneratedRegex("<footer class=\"page foot stack\">.*?</footer>", RegexOptions.Singleline)]
    private static partial Regex Footer();

    [GeneratedRegex("(name=\"__RequestVerificationToken\"[^>]*value=\")[^\"]*(\")")]
    private static partial Regex AntiforgeryValue();

    private static readonly string[] FooterLinks =
    [
        "/darbotvarke", "/seimas/balsavimai", "/seimo-nariai", "/suvestines", "/statistika",
        "/metodika", "/seimo-duomenys", "/moderavimo-taisykles", "/taisykles", "/privatumas", "/kontaktai", "/organizacijos", "/atsiliepimai", "/parama",
    ];

    private static string FooterOf(string html)
    {
        var footer = Footer().Match(html);
        footer.Success.ShouldBeTrue("the page has the footer");
        return WebUtility.HtmlDecode(footer.Value);
    }

    private static string HeaderOf(string html)
    {
        var header = Header().Match(html);
        header.Success.ShouldBeTrue("the page has the header");
        return header.Value;
    }

    [GeneratedRegex("<a href=\"([^\"]+)\" id=\"nav-[a-z-]+\"[^>]*>([^<]+)</a>")]
    private static partial Regex PanelLink();

    /// <summary>The links of one of the header's disclosures, in their order.</summary>
    private static List<(string Path, string Name)> LinksOf(string header, string id)
    {
        var menu = Regex.Match(header, $"<details class=\"account\" id=\"{id}\".*?</details>", RegexOptions.Singleline);
        menu.Success.ShouldBeTrue($"the header has #{id}");
        return [.. PanelLink().Matches(WebUtility.HtmlDecode(menu.Value)).Select(m => (m.Groups[1].Value, m.Groups[2].Value))];
    }

    private static readonly (string, string)[] AccountLinks =
    [
        ("/paskyra", "Profilis"), ("/paskyra/pranesimai", "Pranešimai"), ("/paskyra/organizacijos", "Organizacijos"), ("/paskyra/saugumas", "Saugumas ir duomenys"),
    ];

    private static readonly (string, string)[] ModerationLinks =
    [
        ("/moderavimas", "Laukia peržiūros"), ("/moderavimas/suvestines", "Suvestinės"), ("/moderavimas/atsiliepimai", "Atsiliepimai"),
        ("/moderavimas/zymos", "Žymos"), ("/moderavimas/darbotvarke", "Seimo darbotvarkė"), ("/moderavimas/komitetai", "Komitetai"), ("/moderavimas/ispejimai", "Įspėjimai"),
    ];

    private static readonly (string, string)[] AdministrationLinks =
    [
        ("/administravimas/nustatymai", "Nustatymai"), ("/administravimas/kvietimai", "Kvietimai"), ("/administravimas/paskyros", "Paskyros"),
        ("/administravimas/parama", "Paramos kampanija"), ("/administravimas/lankomumas", "Lankomumas"),
    ];

    /// <summary>Owner, 2026-12-31 (design 8.21): the account item is the person's own name, their address only while they gave no name; the rest of the header is every member's.</summary>
    [Fact]
    public async Task Two_members_get_the_same_header_but_for_their_own_name()
    {
        var (ruta, rutaEmail) = await Factory.MemberAsync("Rūta Mockutė");
        using var _r = ruta;
        var (ona, onaEmail) = await Factory.MemberAsync("Ona Jonaitienė");
        using var _o = ona;
        var moderator = await ModeratorAsync();

        var headers = new List<string>();
        foreach (var (browser, name, email) in new[] { (ruta, "Rūta Mockutė", rutaEmail), (ona, "Ona Jonaitienė", onaEmail), (moderator.Browser, "", moderator.Email) })
        {
            var header = HeaderOf(await browser.Client.GetStringAsync("/metodika"));
            AntiforgeryValue().IsMatch(header).ShouldBeTrue("the sign-out form carries its token");
            var text = WebUtility.HtmlDecode(header);
            if (name.Length > 0)
            {
                text.ShouldContain($"<span class=\"visually-hidden\">Paskyra: </span><span data-account-name>{name}</span>");
                text.ShouldNotContain(email, Case.Insensitive);
            }

            headers.Add(AntiforgeryValue().Replace(name.Length > 0 ? text.Replace(name, "…", StringComparison.Ordinal) : text, "$1…$2"));
        }

        headers[1].ShouldBe(headers[0]);
        LinksOf(headers[0], "account-menu").ShouldBe(AccountLinks);
        headers[0].ShouldNotContain("staff-menu");
        headers[0].ShouldNotContain("moderavimas");
        // Only a phone's browser can tell whether the site can be installed there (design 8.34.3): that item shows as the page starts.
        headers[0].Replace("<li data-install-item hidden>", "", StringComparison.Ordinal)
            .ShouldNotContain(" hidden>", customMessage: "the menu opens whole: nothing in it waits for the browser");
    }

    /// <summary>Owner, 2026-12-31 (design 8.21): "Moderavimas" is a menu item of its own, in the page as served, only in a staff session.</summary>
    [Fact]
    public async Task Moderavimas_is_its_own_item_with_the_screens_the_role_opens_and_the_account_item_stays_a_members()
    {
        var (moderator, administrator) = await StaffAsync();
        var asModerator = HeaderOf(await moderator.Browser.Client.GetStringAsync("/metodika"));
        LinksOf(asModerator, "staff-menu").ShouldBe(ModerationLinks);
        LinksOf(asModerator, "account-menu").ShouldBe(AccountLinks);
        asModerator.ShouldNotContain("/administravimas");

        var asAdministrator = HeaderOf(await administrator.Browser.Client.GetStringAsync("/administravimas/nustatymai"));
        // The dashboard is no Blazor page, so its link is a full page load.
        LinksOf(asAdministrator, "staff-menu").ShouldBe([.. ModerationLinks, .. AdministrationLinks, ("/administravimas/darbai", "Foniniai darbai")]);
        asAdministrator.ShouldContain("id=\"nav-jobs\" data-enhance-nav=\"false\"");
        LinksOf(asAdministrator, "account-menu").ShouldBe(AccountLinks);
        asAdministrator.ShouldContain("id=\"staff-toggle\" aria-current=\"true\"");
        asAdministrator.ShouldContain("id=\"nav-settings\" aria-current=\"page\"");

        // Every screen the menu names answers the role it is shown to.
        foreach (var (path, _) in ModerationLinks.Concat(AdministrationLinks))
        {
            using var response = await administrator.Browser.Client.GetAsync(path);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        }

        // A page answered 404 renders in one pass (SessionMenuRead): the item is there too.
        using var missing = await moderator.Browser.Client.GetAsync("/tokio-puslapio-nera");
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        LinksOf(HeaderOf(await missing.Content.ReadAsStringAsync()), "staff-menu").ShouldBe(ModerationLinks);
    }

    /// <summary>Design 6.2, 8.21: a staff account signed in by a code has no staff item but the way to its staff passkey, back to the page it is on.</summary>
    [Fact]
    public async Task A_staff_account_outside_its_staff_session_is_offered_the_staff_passkey()
    {
        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        using var byCode = NewBrowser();
        using (var asked = await byCode.PostAsync(ApiRoutes.Auth.Code, new RequestCodeRequest { Email = staff.Email }))
        {
            asked.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await byCode.SignInWithCodeAsync(staff.Email);

        var header = HeaderOf(await byCode.Client.GetStringAsync("/projektai?q=mokes"));
        header.ShouldNotContain("staff-menu");
        LinksOf(header, "account-menu").ShouldBe([.. AccountLinks, ("/prisijungti/raktas#grizti=%2Fprojektai%3Fq%3Dmokes", "Prisijungti darbuotojo prieigos raktu")]);
    }

    /// <summary>Design 8.22.2: what waits for the person stands first in their own menu: the terms to accept.</summary>
    [Fact]
    public async Task The_account_item_offers_the_terms_to_accept()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _ = member;
        await Database.ExecuteAsync("DELETE FROM identity.consent WHERE kind = 'terms' AND user_id = (SELECT id FROM identity.\"user\" WHERE email = @e)", ("e", email));
        LinksOf(HeaderOf(await member.Client.GetStringAsync("/metodika")), "account-menu")
            .ShouldBe([("/taisykles/sutikimas", "Sutikti su naudojimo taisyklėmis"), .. AccountLinks]);
    }

    /// <summary>Owner, 2026-12-31 (design 8.21): the organisation one represents is in one's own menu by name, under "Organizacijos", until it is closed; nobody else's menu names it.</summary>
    [Fact]
    public async Task The_organisation_one_represents_is_a_link_in_ones_own_menu()
    {
        var (representative, email) = await Factory.MemberAsync();
        using var _ = representative;
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        var name = OrganisationSteps.NewName("Pavyzdinė asociacija (meniu)");
        var slug = (await representative.RegisterOrganisationAsync(name)).Slug;

        string Item(string current) => $"<a href=\"/o/{slug}\" data-own-organisation{current}>{name}</a>";
        async Task<string> HeaderAsync(TestBrowser browser, string path) => WebUtility.HtmlDecode(HeaderOf(await browser.Client.GetStringAsync(path)));
        (await HeaderAsync(representative, "/metodika")).ShouldContain(Item(""));
        (await HeaderAsync(representative, "/o/" + slug)).ShouldContain(Item(" aria-current=\"page\""));
        (await HeaderAsync(other, "/metodika")).ShouldNotContain("data-own-organisation");

        await Database.ExecuteAsync("UPDATE appeals.organisation SET status = 'closed', closed_at = now() WHERE slug = @s", ("s", slug));
        (await HeaderAsync(representative, "/metodika")).ShouldNotContain("data-own-organisation");
    }

    /// <summary>
    /// Design 8.34.3 (owner, 2026-12-31): the way to install the site is served to a member only, hidden until js/lt2-install.js finds a
    /// phone where it can be installed: the item in their menu, the line and the steps on every page, a part of "Profilis".
    /// </summary>
    [Fact]
    public async Task The_way_to_install_the_site_is_served_hidden_and_to_members_only()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        foreach (var path in new[] { "/seimas/XVP-0412", "/metodika" })
        {
            var html = await member.Client.GetStringAsync(path);
            html.ShouldContain("<li data-install-item hidden>");
            html.ShouldContain("<dialog class=\"dialog\" id=\"install-steps\"");
            html.ShouldContain("id=\"install-offer\" data-install-offer hidden>");
            (await visitor.Client.GetStringAsync(path)).ShouldNotContain("data-install", customMessage: path);
        }

        (await member.Client.GetStringAsync("/paskyra")).ShouldContain("id=\"install-part\" data-install-item hidden>");
    }

    /// <summary>Owner, 2026-12-31 (design 8.21, 8.5.7): an MP's own list is an item of the header, for nobody else; in a staff session, which has "Moderavimas" there, it is in the account item.</summary>
    [Fact]
    public async Task Kreipimaisi_is_an_mps_own_item_in_the_header()
    {
        const string Page = "/seimo-narys/projektai";
        using var mp = await Factory.MpAccountAsync(MpSteps.Gluosnis);
        var elsewhere = HeaderOf(await mp.Browser.Client.GetStringAsync("/metodika"));
        elsewhere.ShouldContain($"<a href=\"{Page}\" id=\"nav-mp-bills\">Kreipimaisi</a>");
        LinksOf(elsewhere, "account-menu").ShouldBe(AccountLinks);
        elsewhere.ShouldNotContain("staff-menu");
        var own = HeaderOf(await mp.Browser.Client.GetStringAsync(Page));
        own.ShouldContain($"<a href=\"{Page}\" id=\"nav-mp-bills\" aria-current=\"page\">Kreipimaisi</a>");
        Regex.Count(own, "aria-current").ShouldBe(1, "the account item is not marked on it");

        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        HeaderOf(await member.Client.GetStringAsync("/metodika")).ShouldNotContain(Page);

        using var staff = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        await Database.ExecuteAsync(
            "INSERT INTO identity.politician_link (id, user_id, seimas_person_id, part, verified_by, created_at) SELECT gen_random_uuid(), u.id, l.seimas_person_id, 'office', l.verified_by, now() "
            + "FROM identity.\"user\" u, identity.politician_link l WHERE u.email = @e AND l.part = 'mp' AND l.ended_at IS NULL LIMIT 1",
            ("e", staff.Email));
        var both = HeaderOf(await staff.Browser.Client.GetStringAsync("/metodika"));
        LinksOf(both, "staff-menu").ShouldBe(ModerationLinks);
        LinksOf(both, "account-menu").ShouldBe([(Page, "Kreipimaisi"), .. AccountLinks]);
    }

    /// <summary>Owner, 2026-12-28 (design 8.21): one level, five sections and signing in; a page under a section marks it "true", its own page "page".</summary>
    [Fact]
    public async Task The_menu_is_one_level_of_five_sections_and_prisijungti_and_marks_the_section()
    {
        using var visitor = NewBrowser();
        async Task<string> Header(string path) => WebUtility.HtmlDecode(HeaderOf(await visitor.Client.GetStringAsync(path)));

        var agenda = await Header("/darbotvarke");
        Regex.Matches(agenda, "<a class=\"top__link\" href=\"([^\"]+)\" id=\"nav-([a-z-]+)\"[^>]*>([^<]+)</a>").Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value))
            .ShouldBe(
            [
                ("/darbotvarke", "projects", "Projektai"),
                ("/seimas/balsavimai", "votes", "Balsavimai"),
                ("/seimo-nariai", "mps", "Seimo nariai"),
                ("/suvestines", "digests", "Suvestinės"),
                ("/statistika", "statistics", "Statistika"),
            ]);
        agenda.ShouldContain("<a href=\"/prisijungti\" id=\"nav-sign-in\">Prisijungti</a>");
        Regex.Count(agenda, "<a ").ShouldBe(7, "the logo, the five sections and signing in");
        agenda.ShouldNotContain("<details", customMessage: "nothing to open");
        agenda.ShouldNotContain("data-theme-switch", customMessage: "the theme switch is in the footer");

        foreach (var (path, slug, mark) in new[]
                 {
                     ("/darbotvarke", "projects", "page"), ("/projektai", "projects", "true"), ("/projektai/uzdaryti", "projects", "true"), ("/seimas/XVP-0412", "projects", "true"),
                     ("/seimas/balsavimai", "votes", "page"), ("/seimo-nariai", "mps", "page"), ("/p/jonas-petraitis", "mps", "true"), ("/statistika", "statistics", "page"),
                 })
        {
            var header = await Header(path);
            Regex.Count(header, "aria-current").ShouldBe(1, path);
            header.ShouldContain($"id=\"nav-{slug}\" aria-current=\"{mark}\">", customMessage: path);
        }

        (await Header("/metodika")).ShouldNotContain("aria-current");
        (await Header("/")).ShouldNotContain("class=\"top__link\" aria-current", customMessage: "the logo is the way to the start page");
    }

    /// <summary>Owner, 2027-01-01 (design 8.21): a member has their own page first, in the menu and in the phone's bar; a visitor does not.</summary>
    [Fact]
    public async Task A_member_has_mano_veikla_first_in_the_menu_and_in_the_phones_bar()
    {
        using var visitor = NewBrowser();
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        async Task<string[]> Ids(string path) => [.. Regex.Matches(await member.Client.GetStringAsync(path), "<a class=\"(?:top__link|bar__item)\" href=\"[^\"]+\" id=\"([a-z-]+)\"").Select(m => m.Groups[1].Value)];

        (await Ids("/projektai")).ShouldBe(
        [
            "nav-activity", "nav-projects", "nav-votes", "nav-mps", "nav-digests", "nav-statistics",
            "bar-activity", "bar-projects", "bar-votes", "bar-mps",
        ]);
        var visited = await visitor.Client.GetStringAsync("/projektai");
        visited.ShouldNotContain("nav-activity");
        visited.ShouldNotContain("bar-activity");

        foreach (var (path, mark) in new[] { ("/veikla", "page"), ("/veikla/mano", "true"), ("/veikla/sekimas", "true") })
        {
            var html = await member.Client.GetStringAsync(path);
            html.ShouldContain($"id=\"nav-activity\" aria-current=\"{mark}\"", customMessage: path);
            html.ShouldContain($"id=\"bar-activity\" aria-current=\"{mark}\"", customMessage: path);
        }
    }

    /// <summary>Owner, 2026-12-28 (design 8.21): on a phone the first three sections stand at the bottom, the rest behind "Daugiau", without script.</summary>
    [Fact]
    public async Task The_phones_bar_holds_three_sections_and_the_rest_of_the_menu_and_the_footer_behind_daugiau()
    {
        using var visitor = NewBrowser();
        async Task<string> Bar(string path)
        {
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(path));
            var start = html.IndexOf("id=\"phone-bar\"", StringComparison.Ordinal);
            return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
        }

        var bar = await Bar("/projektai");
        var more = bar.IndexOf("<details class=\"bar__more\" id=\"bar-more\"", StringComparison.Ordinal);
        Regex.Matches(bar[..more], "id=\"bar-([a-z-]+)\"").Select(m => m.Groups[1].Value).ShouldBe(["projects", "votes", "mps"]);
        bar.ShouldContain("id=\"bar-projects\" aria-current=\"true\"");
        bar[more..].ShouldContain("<li><a href=\"/suvestines\" id=\"bar-digests\">Suvestinės</a></li>");
        bar[more..].ShouldContain("<li><a href=\"/statistika\" id=\"bar-statistics\">Statistika</a></li>");
        bar[more..].ShouldContain("href=\"/metodika\"", customMessage: "the footer's pages");
        bar[more..].ShouldNotContain("aria-current");
        bar[more..].ShouldNotContain("bar__links--", customMessage: "all of them look alike (owner, 2026-12-28)");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai"))
            .ShouldContain("<nav class=\"bar\" aria-label=\"Apatinis meniu\"", customMessage: "a name of its own beside the header's menu");

        var statistics = await Bar("/statistika");
        statistics.ShouldContain("id=\"bar-more-toggle\" aria-current=\"true\"", customMessage: "the closed \"Daugiau\" says the page is in it");
        statistics.ShouldContain("id=\"bar-statistics\" aria-current=\"page\"");

        var methodology = await Bar("/metodika");
        methodology.ShouldContain("id=\"bar-more-toggle\" aria-current=\"true\"", customMessage: "a page of the footer is in it as well");
        Regex.Count(methodology, "aria-current=\"page\"").ShouldBe(1);
    }

    [Theory]
    [InlineData("/darbotvarke", "Projektai")]
    [InlineData("/projektai", "Projektai")]
    [InlineData("/projektai/uzdaryti", "Projektai")]
    [InlineData("/seimas/balsavimai", "Balsavimai")]
    [InlineData("/seimo-nariai", "Seimo nariai")]
    public async Task Each_list_is_headed_by_its_own_name_with_an_i_that_says_what_it_is(string path, string name)
    {
        using var visitor = NewBrowser();
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(path));

        ListHeadSteps.Heading(html, name).ShouldContain("id=\"page-what\"");
    }

    /// <summary>
    /// Design 8.28.4: "Kur ką rasti" under the four steps of <c>/metodika</c> lists exactly the items of the menu and the footer
    /// (the menu's, then the footer's own), each with its line and each name a link, and each link leads to its page.
    /// </summary>
    [Fact]
    public async Task Kur_ka_rasti_lists_exactly_the_items_of_the_menu_and_the_footer_and_each_link_leads_to_its_page()
    {
        using var visitor = NewBrowser();
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/metodika"));

        var part = Regex.Match(html, "<section class=\"stack\" aria-labelledby=\"where-title\" id=\"where-to-find\">.*?</section>", RegexOptions.Singleline);
        part.Success.ShouldBeTrue("the part is on the page");
        html.IndexOf("id=\"how-it-works\"", StringComparison.Ordinal).ShouldBeLessThan(part.Index, "under the four steps");
        part.Value.ShouldContain("<h2 id=\"where-title\">Kur ką rasti</h2>");
        var links = Regex.Matches(part.Value, "<a href=\"([^\"]+)\" id=\"where-[a-z-]+\">([^<]+)</a></dt>\\s*<dd>([^<]+)</dd>")
            .Select(m => (Path: m.Groups[1].Value, Name: m.Groups[2].Value, Line: m.Groups[3].Value)).ToList();
        links.Select(l => l.Path).ShouldBe(
        [
            "/darbotvarke", "/seimas/balsavimai", "/seimo-nariai", "/suvestines", "/statistika", "/veikla", "/paskyra",
            "/metodika", "/seimo-duomenys", "/moderavimo-taisykles", "/taisykles", "/privatumas", "/kontaktai", "/organizacijos", "/atsiliepimai", "/parama",
        ]);
        links.Select(l => l.Path).Where(p => p is not ("/veikla" or "/paskyra")).ShouldBe(FooterLinks, "the footer's links, a member's two items besides");
        links.ShouldContain(("/seimo-nariai", "Seimo nariai", "Kiekvieno Seimo nario pareigos, balsavimai ir atsakymai."));
        links.ShouldContain(("/statistika", "Statistika", "Kiek projektų sulaukė dalyvių ir dėl kurių projektų dalyvių daugumos pozicija sutapo su Seimo daugumos balsais."));
        links.ShouldContain(("/veikla", "Veikla", "Naujienos apie tai, ką sekate, jūsų pozicijos ir tekstai."));
        links.ShouldContain(("/paskyra", "Paskyra", "Jūsų profilis, pranešimai, organizacijos ir duomenys."));

        foreach (var (path, _, _) in links)
        {
            using var response = await visitor.Client.GetAsync(path);
            // A member's items send a visitor to sign in and back (design 8.21); every other page answers itself.
            var expected = path is "/veikla" or "/paskyra" ? new[] { HttpStatusCode.OK, HttpStatusCode.Redirect, HttpStatusCode.Found } : [HttpStatusCode.OK];
            response.StatusCode.ShouldBeOneOf(expected, path);
        }
    }

    [Fact]
    public async Task The_methodology_page_is_called_metodika()
    {
        using var visitor = NewBrowser();
        var html = await visitor.Client.GetStringAsync("/metodika");
        html.ShouldContain("<title>Metodika · Lietuva 2.0</title>");
        html.ShouldContain(">Metodika</h1>");
        html.ShouldNotContain("Kaip skaičiuojama");
    }

    [Fact]
    public async Task The_footer_with_the_terms_and_the_privacy_notice_is_on_a_public_page_a_members_page_and_a_token_page()
    {
        using var visitor = NewBrowser();
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;

        var pages = new List<(string Where, string Html)>
        {
            ("public", await visitor.Client.GetStringAsync("/")),
            ("member", await member.Client.GetStringAsync("/paskyra")),
            ("account item", await member.Client.GetStringAsync("/projektai")),
        };

        // An MP's preferences page from an email link (design 8.19.4), opened by someone without an account; an unknown token
        // gets the same page as a wrong one, with the layout.
        using (var token = await visitor.Client.GetAsync("/suvestines/nustatymai/" + new string('b', 43)))
        {
            pages.Add(("token", await token.Content.ReadAsStringAsync()));
        }

        foreach (var (where, html) in pages)
        {
            var match = Footer().Match(html);
            match.Success.ShouldBeTrue($"{where}: the page has the footer");
            var footer = WebUtility.HtmlDecode(match.Value);
            foreach (var link in FooterLinks)
            {
                footer.ShouldContain($"href=\"{link}\"", customMessage: $"{where}: {link}");
            }

            footer.ShouldContain(">Naršyti</h2>");
            footer.ShouldContain(">Apie</h2>");
            footer.ShouldContain(">Dalyvauti</h2>");
            footer.ShouldContain(">Naudojimo taisyklės</a>");
            footer.ShouldContain(">Privatumas</a>");
            footer.ShouldContain("data-theme-switch data-permanent hidden", customMessage: $"{where}: the theme switch, hidden until its script runs");
            footer.ShouldContain("Lietuva 2.0 · uždaras bandymas");
        }
    }

    /// <summary>
    /// Owner, 2026-11-19: the footer repeats the menu's sections, so the end of a long page needs no scrolling back to the
    /// top: its first group lists the menu's five sections in its order, with the
    /// menu's words, as plain links that mark nothing current (the menu does). The front page lost its row of links for it.
    /// </summary>
    [Fact]
    public async Task The_footer_repeats_the_menus_sections_in_the_menus_order_on_the_front_page_a_tab_and_a_members_page()
    {
        using var visitor = NewBrowser();
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;

        foreach (var (where, html) in new[]
                 {
                     ("front page", await visitor.Client.GetStringAsync("/")),
                     ("agenda", await visitor.Client.GetStringAsync("/darbotvarke")),
                     ("statistics", await visitor.Client.GetStringAsync("/statistika")),
                     ("member", await member.Client.GetStringAsync("/paskyra")),
                 })
        {
            var footer = FooterOf(html);
            var group = Regex.Match(footer, "<section class=\"foot__group\" aria-labelledby=\"foot-browse\">.*?</section>", RegexOptions.Singleline);
            group.Success.ShouldBeTrue($"{where}: the group of the menu's sections");
            footer.IndexOf("id=\"foot-browse\"", StringComparison.Ordinal).ShouldBeLessThan(footer.IndexOf("id=\"foot-about\"", StringComparison.Ordinal), $"{where}: the first group");
            group.Value.ShouldContain("<h2 class=\"label\" id=\"foot-browse\">Naršyti</h2>");
            Regex.Matches(group.Value, "<li><a href=\"([^\"]+)\" id=\"([^\"]+)\">([^<]+)</a></li>")
                .Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value))
                .ShouldBe(
                [
                    ("/darbotvarke", "foot-projects", "Projektai"),
                    ("/seimas/balsavimai", "foot-votes", "Balsavimai"),
                    ("/seimo-nariai", "foot-mps", "Seimo nariai"),
                    ("/suvestines", "foot-digests", "Suvestinės"),
                    ("/statistika", "foot-statistics", "Statistika"),
                ],
                $"{where}: the menu's items in its order");
            footer.ShouldNotContain("aria-current", customMessage: $"{where}: the menu marks the current page, the footer does not");
        }
    }

    [Theory]
    [InlineData("/taisykles", "Naudojimo taisyklės", "id=\"leave\"", "2026-11-17")]
    [InlineData("/privatumas", "Privatumo pranešimas", "id=\"storage\"", "2027-01-02")]
    public async Task The_terms_and_the_privacy_notice_are_static_pages_with_a_version(string path, string title, string part, string version)
    {
        using var visitor = NewBrowser();
        using var response = await visitor.Client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        html.ShouldContain($"<title>{title} · Lietuva 2.0</title>");
        html.ShouldContain($">{title}</h1>");
        html.ShouldContain($"Versija {version}, galioja nuo {version}.");
        html.ShouldContain(part);
        html.ShouldContain("302692874", customMessage: "who is responsible");
        html.Contains("[bus įrašyta]", StringComparison.Ordinal).ShouldBe(path == "/privatumas", "what the owner has not given yet is marked, not invented");
    }

    /// <summary>Design 8.37; the terms and the privacy notice name the same organisation in their own text.</summary>
    [Fact]
    public async Task The_contacts_page_says_who_runs_the_site_and_the_legal_texts_say_the_same()
    {
        using var visitor = NewBrowser();
        var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/kontaktai"));

        html.ShouldContain("<title>Kontaktai · Lietuva 2.0</title>");
        html.ShouldContain("href=\"mailto:info@lietuva2.lt\"");
        foreach (var detail in (string[])["VšĮ LT2.0", "302692874", "Donatas Šimelis", "LT71 3500 0100 0101 3860"])
        {
            html.ShouldContain(detail);
        }

        html.ShouldNotContain("Pramonės", Case.Sensitive, "the address is in the terms and the privacy notice only (owner, 2027-01-01)");
        foreach (var path in (string[])["/taisykles", "/privatumas"])
        {
            var legal = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(path));
            legal.ShouldContain("<dd>VšĮ LT2.0", customMessage: path);
            legal.ShouldContain("302692874, Pramonės pr. 5-22, LT-51381 Kaunas", customMessage: path);
        }
    }

    [Fact]
    public async Task The_privacy_notice_lists_every_cookie_and_storage_key_of_the_inventory_and_nothing_else()
    {
        using var visitor = NewBrowser();
        var html = await visitor.Client.GetStringAsync("/privatumas");

        var listed = Regex.Matches(html, "data-storage=\"([^\"]+)\" data-storage-kind=\"([^\"]+)\"").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
        listed.ShouldBe(
        [
            ("__Host-lt2", "cookie"),
            ("__Host-lt2.passkey", "cookie"),
            ("__Host-lt2.af", "cookie"),
            ("__Host-lt2.device", "cookie"),
            ("lt2-theme", "local"),
            ("lt2-install", "local"),
            ("blazor-resource-hash:Lt2.Web.Client", "local"),
            ("lt2.return-path", "session"),
            ("lt2.invitation-code", "session"),
            ("/push-worker.js", "worker"),
        ]);
    }

    [GeneratedRegex("<(a|form)\\b[^>]*?\\b(href|action)=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LinkOrForm();

    /// <summary>
    /// Every page carries <c>&lt;base href="/"&gt;</c>, so a link whose address is only a fragment ("#part") resolves against
    /// the site's root and leads to the front page, not to a part of the page it is on (the account page's row of parts did).
    /// A link to a part of the same page carries the page's path ("/paskyra#profile"). This walks the pages as the server
    /// renders them, as a visitor, a member, a moderator and an administrator: every routed page without parameters, then the
    /// site's own links found on them (a few of each kind), and fails on any <c>&lt;a href&gt;</c> or
    /// <c>&lt;form action&gt;</c> that starts with "#". SVG references (<c>&lt;use href&gt;</c>) are no navigation and are
    /// not looked at.
    /// </summary>
    [Fact]
    public async Task No_served_page_has_a_link_whose_address_is_only_a_fragment()
    {
        using var visitor = NewBrowser();
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var moderator = await ModeratorAsync();
        var administrator = await AdministratorAsync();

        var seeds = new[] { typeof(Lt2.Web.Client.Pages.Hello).Assembly, typeof(Lt2.Web.Security.BrowserStorage).Assembly }
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), false))
            .Select(r => ((Microsoft.AspNetCore.Components.RouteAttribute)r).Template)
            .Where(t => !t.Contains('{', StringComparison.Ordinal))
            .Select(t => "/" + t.TrimStart('/'))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        seeds.ShouldContain("/paskyra");

        var offenders = new List<string>();
        var visited = new Dictionary<string, HashSet<string>>();
        foreach (var (who, browser) in new[] { ("visitor", visitor), ("member", member), ("moderator", moderator.Browser), ("administrator", administrator.Browser) })
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var perKind = new Dictionary<string, int>(StringComparer.Ordinal);
            var queue = new Queue<string>(seeds);
            seen.UnionWith(seeds);
            var read = new HashSet<string>(StringComparer.Ordinal);
            while (queue.Count > 0 && read.Count < 250)
            {
                var path = queue.Dequeue();
                using var response = await browser.Client.GetAsync(path);
                if (response.Headers.Location is { } location && Internal(location.OriginalString) is { } target && seen.Add(target))
                {
                    queue.Enqueue(target);
                }

                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType != "text/html")
                {
                    continue;
                }

                read.Add(path);
                var html = await response.Content.ReadAsStringAsync();
                foreach (Match link in LinkOrForm().Matches(html))
                {
                    var address = WebUtility.HtmlDecode(link.Groups[3].Value);
                    if (address.StartsWith('#'))
                    {
                        offenders.Add($"{who} {path}: <{link.Groups[1].Value} {link.Groups[2].Value}=\"{address}\">");
                        continue;
                    }

                    // Follow a few of each kind of the site's own pages (a bill, an MP, a vote …), not every one of them.
                    if (Internal(address) is { } next && !seen.Contains(next))
                    {
                        var kind = Kind(next);
                        var count = perKind.GetValueOrDefault(kind);
                        if (count < 3)
                        {
                            perKind[kind] = count + 1;
                            seen.Add(next);
                            queue.Enqueue(next);
                        }
                    }
                }
            }

            visited[who] = read;
        }

        // The sweep must be able to fail: it read the account page as the member, with its row of parts.
        visited["member"].ShouldContain("/paskyra");
        visited["member"].ShouldContain("/paskyra/saugumas", "the account screens are walked too");
        (await member.Client.GetStringAsync("/paskyra")).ShouldContain("id=\"account-parts\"");
        visited["visitor"].ShouldContain("/");
        visited["moderator"].ShouldContain("/moderavimas");
        offenders.ShouldBeEmpty($"pages read: {string.Join(", ", visited.Select(v => v.Key + " " + v.Value.Count))}");

        static string? Internal(string address)
        {
            if (!address.StartsWith('/') || address.StartsWith("//", StringComparison.Ordinal))
            {
                return null;
            }

            var path = address.Split('#')[0];
            var bare = path.Split('?')[0];
            return bare.StartsWith("/api/", StringComparison.Ordinal) || bare.StartsWith("/_", StringComparison.Ordinal)
                || bare.Split('/')[^1].Contains('.', StringComparison.Ordinal)
                ? null
                : path;
        }

        static string Kind(string path)
        {
            var segments = path.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
            return (segments.Length > 0 ? segments[0] : "") + "/" + segments.Length;
        }
    }

    [Fact]
    public void The_inventory_names_the_cookies_the_code_configures()
    {
        // Design 8.22.1: the notice is built from BrowserStorage.Inventory; these are the names the application really sets.
        var services = Factory.Services;
        var cookies = Lt2.Web.Security.BrowserStorage.Inventory.Where(i => i.Kind == Lt2.Web.Security.BrowserStorage.Cookie).Select(i => i.Name).ToList();
        var antiforgery = services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.Cookie.Name;
        var authentication = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        cookies.ShouldBe(
        [
            authentication.Get(IdentityConstants.ApplicationScheme).Cookie.Name!,
            authentication.Get(IdentityConstants.TwoFactorUserIdScheme).Cookie.Name!,
            antiforgery!,
            Lt2.Identity.IdentityModule.DeviceCookieName,
        ]);
    }
}
