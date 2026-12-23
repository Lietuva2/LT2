using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// The bill's page as the server renders it (design 8.12.1, design/ui/kreipimasis.html): one page for the bill and what
/// people ask of MPs, readable without JavaScript, every number with both sides and the older-account counts, the "not a
/// representative poll" note, nobody's side; the list /projektai and the old addresses.
/// </summary>
public sealed partial class AppealPageTests(DatabaseFixture database) : ApiTest(database)
{
    private static async Task<(HttpStatusCode Status, string Html)> PageAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// The page speaks of users, never the public; the bill's page says the numbers are not a representative poll, and a list
    /// of bills does not (owner, 2026-11-21: the bill's page, the summaries, the statistics and the methodology say it).
    /// </summary>
    private static void ShouldSpeakOfUsersNotThePublic(string html, bool notice = true)
    {
        const string NotAPoll = "Tai nėra reprezentatyvi apklausa: skaičiai rodo savanoriškai dalyvaujančių Lietuva 2.0 naudotojų nuomonę.";
        if (notice)
        {
            html.ShouldContain(NotAPoll);
        }
        else
        {
            html.ShouldNotContain(NotAPoll);
            html.ShouldNotContain("id=\"not-a-poll\"");
        }

        foreach (var word in new[] { "visuomen", "rinkėj", "referendum" })
        {
            Regex.IsMatch(MainOf(html), word, RegexOptions.IgnoreCase).ShouldBeFalse(word);
        }

        // A person's side is a "pozicija", never "balsavimas" (the Seimas's own votes are linked, and may be; on the bill's
        // page they are listed in the stages, in the side column since 2026-11-16, and in the votes; the side column follows
        // the votes since 2026-11-18, so the rest of it is read too).
        var people = Regex.Replace(MainOf(html), "<section[^>]*aria-labelledby=\"h-stages\".*?</section>", "", RegexOptions.Singleline);
        var seimas = people.IndexOf("aria-labelledby=\"h-votes\"", StringComparison.Ordinal);
        var aside = people.IndexOf("<aside", StringComparison.Ordinal);
        people = seimas < 0 ? people : people[..seimas] + (aside > seimas ? people[aside..] : "");

        // The Seimas panel's note is the Seimas's own text (design 7.2: lrs.lt's sentence when the per-MP votes do not add
        // up, always for the invented votes, and any note of its own): its words about its vote, not ours about a side.
        people = Regex.Replace(people, "<p class=\"note note--quiet\" id=\"seimas-note\">[^<]*</p>", "");
        Regex.IsMatch(Regex.Replace(people, "<a [^>]*>[^<]*</a>|href=\"[^\"]*\"", ""), "balsavim", RegexOptions.IgnoreCase).ShouldBeFalse();
    }

    /// <summary>
    /// A hint as the page renders it (design 8.15): a button with the trigger's id opening its own popover panel, the
    /// answer, and the "Plačiau" address (null when there is none). The trigger is the words on the button or, for the icon
    /// variant (the circled "i"), the visually hidden question inside it.
    /// </summary>
    internal static (string Trigger, string Answer, string? More) HintOf(string html, string id)
    {
        var (trigger, answer, more, _) = HintWithIconOf(html, id);
        return (trigger, answer, more);
    }

    /// <summary><see cref="HintOf"/> and whether the trigger is the icon variant (the circled "i" with the question hidden).</summary>
    internal static (string Trigger, string Answer, string? More, bool Icon) HintWithIconOf(string html, string id)
    {
        var at = Regex.Escape(id);
        var match = Regex.Match(html,
            $"<button type=\"button\" class=\"hint__trigger(?<icon> hint__trigger--icon)?\" id=\"{at}\" popovertarget=\"{at}-panel\" aria-describedby=\"{at}-says\">"
            + "(?:<span class=\"hint__icon\"><svg [^>]*>.*?</svg></span><span class=\"visually-hidden\">)?(?<trigger>[^<]*)(?:</span>)?</button>"
            + $"<span class=\"visually-hidden\" id=\"{at}-says\">Atveria trumpą paaiškinimą</span>"
            + $"<span class=\"hint__panel\" id=\"{at}-panel\" popover=\"auto\"><span class=\"hint__answer\">(?<answer>[^<]*)</span>(?:<a class=\"hint__more\" href=\"(?<more>[^\"]*)\">Plačiau</a>)?</span>",
            RegexOptions.Singleline);
        match.Success.ShouldBeTrue($"a hint #{id} on the page");
        Regex.Count(html, $"id=\"{at}\"").ShouldBe(1, $"#{id} is unique");
        return (match.Groups["trigger"].Value, match.Groups["answer"].Value, match.Groups["more"].Success ? match.Groups["more"].Value : null, match.Groups["icon"].Success);
    }

    /// <summary>The page's own content; the layout's navigation is checked elsewhere.</summary>
    private static string MainOf(string html) => html[html.IndexOf("<main", StringComparison.Ordinal)..html.IndexOf("</main>", StringComparison.Ordinal)];

    /// <summary>
    /// Found by Playwright on the stack: a member's record page renders several components that read runtime settings at
    /// the same moment; with the settings cache cold they all reached the one scoped settings context and the page
    /// answered 500. Every request here starts with an empty cache.
    /// </summary>
    [Fact]
    public async Task A_members_record_page_renders_when_the_settings_cache_is_empty()
    {
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "against");
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var cache = (Microsoft.Extensions.Caching.Memory.MemoryCache)Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(Factory.Services);

        for (var i = 0; i < 10; i++)
        {
            cache.Clear();
            var (status, _) = await PageAsync(member, "/seimas/XVP-0618");
            status.ShouldBe(HttpStatusCode.OK, $"request {i + 1}");
        }
    }

    /// <summary>Design 8.1: a record is opened without arguments, so a published one may have none, on either side.</summary>
    [Fact]
    public async Task An_open_record_without_participants_or_arguments_says_so_on_both_sides_without_javascript()
    {
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, side: null);
        using var stranger = NewBrowser();

        var (status, html) = await PageAsync(stranger, "/seimas/XVP-0618");
        status.ShouldBe(HttpStatusCode.OK);
        var main = MainOf(html);
        Regex.Count(main, "Argumentų dar nėra\\.").ShouldBe(2, "one empty state per side, server-rendered");
        main.ShouldContain("Tai nėra reprezentatyvi apklausa");
        (await stranger.RecordAsync(AppealSteps.ThirdBill)).Counts.ShouldBe(new SideCountsResponse(0, 0, 0, 0));
        var (listStatus, _) = await PageAsync(stranger, "/projektai");
        listStatus.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_record_page_shows_both_sides_with_older_account_counts_the_description_arguments_and_the_note()
    {
        var (initiator, initiatorEmail) = await Factory.MemberAsync(displayName: null);
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "against", threshold: 1000);
        await Database.AgeAccountAsync(initiatorEmail, 60);
        var (supporter, _) = await Factory.MemberAsync();
        using var _s = supporter;
        (await supporter.TakeSideAsync(AppealSteps.ThirdBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var stranger = NewBrowser();
        var (status, html) = await PageAsync(stranger, "/seimas/XVP-0618");
        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("Apie ką projektas");
        Regex.Count(html, "<h1[ >]").ShouldBe(1);
        html.ShouldNotContain("atidarė", customMessage: "nothing says who was first");
        html.ShouldNotContain("Rūta Mockutė", customMessage: "the first participant's name is nowhere but beside an argument they wrote");
        html.ShouldContain("Prašo balsuoti už");
        html.ShouldContain("Prašo balsuoti prieš");
        html.ShouldContain("iš jų 0 – paskyros senesnės nei 30 d.");
        html.ShouldContain("iš jų 1 – paskyros senesnės nei 30 d.");
        html.ShouldContain(AppealSteps.Description);
        html.ShouldContain("Parašė moderatorius");
        html.ShouldContain(AppealSteps.AgainstReason, customMessage: "the arguments are prerendered, readable without JavaScript");
        html.ShouldContain("Man svarbu · 0");
        html.ShouldContain("riba 1 000");
        html.ShouldContain("Šio projekto ribą nustatė moderatorius.");
        html.ShouldContain("Lietuvos Respublikos Seimo atvirieji duomenys");
        html.ShouldNotContain(" style=\"");
        ShouldSpeakOfUsersNotThePublic(html);

        // Before its first summary the record says so, and the public answer behind it is empty.
        html.ShouldContain("Suvestinėse Seimo nariams");
        html.ShouldContain("Šis projektas dar nebuvo nė vienoje suvestinėje.");
        (await stranger.GetJsonAsync<List<Lt2.Api.Contracts.Digests.RecordDigestResponse>>(Lt2.Api.Contracts.Digests.DigestRoutes.OfRecordOn(AppealSteps.ThirdBill))).ShouldBeEmpty();

        // Visitors get links to sign in instead of buttons: they work without JavaScript.
        html.ShouldContain("<a class=\"btn btn--for btn--wide\" href=\"/prisijungti#tikslas=%2Fseimas%2FXVP-0618\">Prašau balsuoti už</a>");
        html.ShouldNotContain("Jūs prašote balsuoti");

        // Owner, 2026-11-17: the kind and the number in the way back and no label line; "Sekti" with one hint in the line under
        // the title; a visitor's "Man svarbu" a sign-in link back to the bill; the texts at the full width after the side
        // column, and no part for responses or statements when there is none.
        html.ShouldContain("<li>Įstatymo projektas <span class=\"num\">XVP-0618</span></li>");
        html.ShouldNotContain("<p class=\"label num\">");
        var follow = HintOf(html, "follow-what-bill");
        follow.Trigger.ShouldBe("Kas yra sekimas?");
        HintWithIconOf(html, "follow-what-bill").Icon.ShouldBeTrue("beside \"Sekti\": the circled \"i\", the question hidden");
        follow.Answer.ShouldStartWith("Prisijungę galite sekti projektą ir el. paštu sužinoti, kada jis įtrauktas į darbotvarkę");
        Regex.Count(html, "Prisijungę galite sekti projektą").ShouldBe(1, "the sentence beside \"Sekti\" is only in its hint");
        Regex.IsMatch(html, "<a class=\"mark act__item num\" id=\"mark-[0-9a-f-]+\" href=\"/prisijungti#tikslas=%2Fseimas%2FXVP-0618\">").ShouldBeTrue("a visitor's \"Man svarbu\" signs in and comes back");
        html.ShouldNotContain("id=\"responses\"", Case.Sensitive, "nobody answered: no part");
        html.ShouldNotContain("id=\"organisations\"", Case.Sensitive, "no statement: no section");
        // Owner, 2026-11-18: the side column is the page's last part, after the arguments and the votes (on a phone it comes
        // after them; .bill-body puts it beside the main column on a wide screen); only the data source line follows it. The
        // note that the numbers are no poll stands in "Ko prašo", under the counts and the side buttons, above the threshold.
        var reasons = html.IndexOf("id=\"reasons\"", StringComparison.Ordinal);
        var votes = html.IndexOf("aria-labelledby=\"h-votes\"", StringComparison.Ordinal);
        var aside = html.IndexOf("<aside class=\"stack bill-body__aside\">", StringComparison.Ordinal);
        html.ShouldContain("<div class=\"bill-body\">");
        html.IndexOf("class=\"stack stack--loose bill-body__main\"", StringComparison.Ordinal).ShouldBeLessThan(reasons, "the main column comes first");
        reasons.ShouldBeLessThan(votes, "the votes follow the arguments");
        votes.ShouldBeLessThan(aside, "the side column follows the votes");
        aside.ShouldBeLessThan(html.IndexOf("id=\"stages\"", StringComparison.Ordinal));
        html.IndexOf("id=\"stages\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("id=\"digests\"", StringComparison.Ordinal));
        html.IndexOf("</aside>", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("Lietuvos Respublikos Seimo atvirieji duomenys", StringComparison.Ordinal), "the data source line closes the page");
        Regex.Count(html, "id=\"not-a-poll\"").ShouldBe(1);
        var sides = html[html.IndexOf("id=\"sides\"", StringComparison.Ordinal)..html.IndexOf("id=\"threshold\"", StringComparison.Ordinal)];
        sides.ShouldContain("id=\"side-picker\"");
        sides.IndexOf("id=\"side-picker\"", StringComparison.Ordinal).ShouldBeLessThan(sides.IndexOf("id=\"not-a-poll\"", StringComparison.Ordinal), "under the side buttons, above the threshold");
        sides.ShouldContain("<p class=\"note note--quiet\" id=\"not-a-poll\">Tai nėra reprezentatyvi apklausa");
    }

    [Fact]
    public async Task A_member_sees_only_their_own_side_on_the_page()
    {
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "against");
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.TakeSideAsync(AppealSteps.ThirdBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;

        var (_, mine) = await PageAsync(member, "/seimas/XVP-0618");
        mine.ShouldContain("Jūs prašote balsuoti už. Tai matote tik jūs.");
        mine.ShouldContain("id=\"side-for\" aria-pressed=\"true\"");

        var (_, theirs) = await PageAsync(other, "/seimas/XVP-0618");
        theirs.ShouldNotContain("Jūs prašote balsuoti");
        theirs.ShouldNotContain("aria-pressed=\"true\"");
        theirs.ShouldContain("Jūsų pasirinkimas nėra viešas.");
    }

    /// <summary>
    /// The member's own answer (with their arguments' texts) and writing restriction are carried into the page once for all
    /// the islands that use them (the side buttons, the arguments, the date flag), not once per island (MyBillState.CarriedMine).
    /// </summary>
    [Fact]
    public async Task The_members_own_answer_is_carried_into_the_page_once()
    {
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "against");
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.TakeSideAsync(AppealSteps.ThirdBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var response = await member.Client.GetAsync("/seimas/XVP-0618");
        var html = await response.Content.ReadAsStringAsync();

        html.ShouldContain("id=\"side-for\" aria-pressed=\"true\"", Case.Sensitive, "the page as before: the side the server read");
        var entries = PersistedEntries(html);
        entries.Count(e => e.Contains("\"myReasons\"", StringComparison.Ordinal)).ShouldBe(1, "the own answer once, for every island");
        entries.Count(e => e.Contains("\"restricted\"", StringComparison.Ordinal)).ShouldBe(1, "the restriction once");
    }

    /// <summary>Every value of the page's persisted WebAssembly state (base64 JSON whose values are base64 JSON), as JSON text.</summary>
    private static List<string> PersistedEntries(string html)
    {
        var entries = new List<string>();
        foreach (Match state in PersistedState().Matches(html))
        {
            using var outer = System.Text.Json.JsonDocument.Parse(Convert.FromBase64String(state.Groups[1].Value));
            entries.AddRange(outer.RootElement.EnumerateObject()
                .Select(e => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(e.Value.GetString()!))));
        }

        return entries;
    }

    [GeneratedRegex("<!--Blazor-WebAssembly-Component-State:([A-Za-z0-9+/=]+)-->")]
    private static partial Regex PersistedState();

    [Fact]
    public async Task Everyone_sees_a_report_action_on_the_description_and_every_argument_and_a_visitor_is_told_how_to_report()
    {
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "against");
        var (writer, _) = await Factory.MemberAsync();
        using var _w = writer;
        (await writer.TakeSideAsync(AppealSteps.ThirdBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await writer.WriteReasonAsync(AppealSteps.ThirdBill, "for", "Gynyba finansuojama nekeliant PVM.")).StatusCode.ShouldBe(HttpStatusCode.Created);

        // A visitor without a session (this HTML is what a browser with JavaScript off gets): a <details> per argument and
        // one for the record, telling them to sign in or to write to the configured address. No form, no anonymous report.
        using var stranger = NewBrowser();
        var (_, html) = await PageAsync(stranger, "/seimas/XVP-0618");
        Regex.Count(html, "<details class=\"more report-visitor\">").ShouldBe(3, "two arguments and the description");
        html.ShouldContain("<summary class=\"linkish small\">Pranešti apie klaidą</summary>", customMessage: "design 8.13: beside the description");
        Regex.Count(html, "<summary class=\"menu__item\">Pranešti</summary>").ShouldBe(2);
        html.ShouldContain("Pranešti apie turinį moderatoriams gali prisijungę Lietuva 2.0 naudotojai:");
        html.ShouldContain("<a href=\"/prisijungti#tikslas=%2Fseimas%2FXVP-0618\">prisijunkite</a>");
        html.ShouldContain("<a href=\"mailto:moderatoriai@lt2.test\">moderatoriai@lt2.test</a>");
        html.ShouldNotContain("id=\"report-appeal\"");

        // A member reports in the product: a button on the record and on each argument.
        var (_, member) = await PageAsync(writer, "/seimas/XVP-0618");
        member.ShouldContain("id=\"report-appeal\"");
        Regex.Count(member, ">Pranešti</button>").ShouldBe(2);
        member.ShouldNotContain("report-visitor");
    }

    [Fact]
    public async Task The_old_appeal_addresses_redirect_permanently_to_the_bill()
    {
        using var stranger = NewBrowser();
        foreach (var (from, to) in new[]
        {
            ("/seimas/XVP-0533/kreipimasis", "/seimas/XVP-0533"),
            ("/seimas/XVP-0533/kreipimasis/istorija", "/seimas/XVP-0533/istorija"),
            ("/kreipimaisi/naujas", "/projektai"),
        })
        {
            using var response = await stranger.Client.GetAsync(from);
            response.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently, from);
            response.Headers.Location!.ToString().ShouldEndWith(to, Case.Sensitive, from);
        }
    }

    /// <summary>Design 8.12.5 (decided 2026-11-14): the list moved to /projektai; its old address answers 301 with its query.</summary>
    [Fact]
    public async Task The_old_list_address_redirects_permanently_to_projektai_with_its_query()
    {
        using var stranger = NewBrowser();
        foreach (var (from, to) in new[]
        {
            ("/kreipimaisi", "/projektai"),
            ("/kreipimaisi?rikiuoti=dalyviai&q=x", "/projektai?rikiuoti=dalyviai&q=x"),
            ("/kreipimaisi?q=pajamu&nuo=2", "/projektai?q=pajamu&nuo=2"),
        })
        {
            using var response = await stranger.Client.GetAsync(from);
            response.StatusCode.ShouldBe(HttpStatusCode.MovedPermanently, from);
            response.Headers.Location!.OriginalString.ShouldBe(to, from);
        }

        using var unrelated = await stranger.Client.GetAsync("/kreipimaisi-x");
        unrelated.StatusCode.ShouldNotBe(HttpStatusCode.MovedPermanently, "only the list's own address is redirected");
        unrelated.Headers.Location.ShouldBeNull();
    }

    [Fact]
    public async Task A_bill_nobody_took_part_in_shows_the_same_controls_with_zero_counts_and_one_line_saying_so()
    {
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        using var stranger = NewBrowser();
        var (status, html) = await PageAsync(stranger, "/seimas/XVP-0533");
        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("id=\"nobody-yet\"");
        html.ShouldContain("Dėl šio projekto dar niekas nenurodė, ko prašo Seimo narių.");
        html.ShouldContain("Šio projekto aprašymo dar nėra.");
        html.ShouldContain("<a class=\"btn btn--for btn--wide\" href=\"/prisijungti#tikslas=%2Fseimas%2FXVP-0533\">Prašau balsuoti už</a>");
        Regex.Count(MainOf(html), "Argumentų dar nėra\\.").ShouldBe(2);
        // Design 8.15: what the threshold is, answered in place by a hint with the number that holds now; the default needs
        // no sentence of its own.
        HintOf(html, "threshold-what").ShouldBe(("Kas yra riba?", "Riba – dalyvių skaičius (abi pusės kartu), kurį pasiekęs projektas gali patekti į suvestines Seimo nariams. Dabar – 100.", "/metodika#threshold"));
        html.ShouldNotContain("<a href=\"/metodika#threshold\" id=\"threshold-what\"", customMessage: "no link leaves the page only to explain the term");
        // Owner, 2026-11-23: the hint is the circled "i" right after the heading "Riba" it explains; the question stays as hidden text.
        HintWithIconOf(html, "threshold-what").Icon.ShouldBeTrue("the icon variant");
        Regex.IsMatch(html, "<h3 id=\"h-reach\">Riba</h3>\\s*<span class=\"hint hint--icon\"><button [^>]*id=\"threshold-what\"").ShouldBeTrue("beside the heading");
        html.ShouldNotContain("Riba ta pati visiems projektams.");
        html.ShouldNotContain("Pranešti apie klaidą", customMessage: "no description, nothing to report");
        foreach (var gone in new[] { "Noriu kreipimosi", "kreipimosi dar nėra", "Atidaryti kreipimąsi", "pasiūl", "iniciator" })
        {
            MainOf(html).ShouldNotContain(gone, Case.Insensitive, gone);
        }

        ShouldSpeakOfUsersNotThePublic(html);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.bill_record WHERE bill_number = 'XVP-0533'")).ShouldBe(0, "showing the page creates nothing");

        var (missing, _) = await PageAsync(stranger, "/seimas/XVP-9999");
        missing.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_list_shows_active_bills_by_activity_with_participants_and_arguments_and_one_number_a_side()
    {
        // XVP-0533 with nothing, not even the followers earlier tests left (they count into activity), after XVP-0618 with a side.
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        await Database.UnfollowBillAsync(AppealSteps.SecondBill);
        var (initiator, _) = await Factory.MemberAsync();
        using var _i = initiator;
        await Database.PrepareBillAsync(initiator, (await ModeratorAsync()).Browser, AppealSteps.ThirdBill, "for");

        using var stranger = NewBrowser();
        var (status, html) = await PageAsync(stranger, "/projektai");
        status.ShouldBe(HttpStatusCode.OK);

        // Design 8.12.5 (decided 2026-11-14): the menu item, the heading and the title are "Projektai". Design 8.21: the menu
        // item's dropdown holds this page and is current here; this page is the tab "Projektai".
        html.ShouldContain("<title>Projektai · Lietuva 2.0</title>");
        html.ShouldContain("<title>Projektai · Lietuva 2.0</title>");
        html.ShouldContain("<h1 class=\"seimas-title\">Seimas</h1>");
        html.ShouldContain("<a class=\"drop__toggle drop__link\" href=\"/darbotvarke\" id=\"nav-projects\" aria-current=\"true\">Seimas</a>", customMessage: "the menu item");
        html.ShouldContain("<a href=\"/darbotvarke\" id=\"tab-bills\" aria-current=\"page\">Projektai</a>", customMessage: "the tab");
        html.ShouldContain("<a href=\"/darbotvarke\" id=\"view-agenda\">Darbotvarkė</a>", customMessage: "the views of the tab");
        html.ShouldContain("<b aria-current=\"page\" id=\"tab-active\">Aktyvūs</b>");
        html.ShouldContain("<a href=\"/projektai/uzdaryti\" id=\"tab-closed\">Uždaryti</a>");
        html.ShouldNotContain("Kreipimaisi");
        html.ShouldContain("href=\"/seimas/XVP-0618\"");
        html.ShouldContain("href=\"/seimas/XVP-0533\"", customMessage: "every active bill is listed, also one nobody took part in");
        // Owner, 2026-11-21: no note under the list (no count in brackets to explain, no hint "Kas yra riba?").
        html.ShouldNotContain("Skliaustuose");
        html.ShouldNotContain("id=\"older-note\"");
        html.ShouldNotContain("id=\"threshold-what\"");
        html.IndexOf("id=\"bill-XVP-0618\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("id=\"bill-XVP-0533\"", StringComparison.Ordinal), "most activity first");
        // Design 8.16.5 (owner, 2026-11-21): the list's sheet has no heading of its own, so the tab row of Seimas stays at the
        // top of the screen; the heading, the views, the lead and the search scroll away, the count line is ordinary.
        var head = ListHeadSteps.SeimasHead(html);
        head.ShouldContain("id=\"project-tabs\"");
        head.ShouldNotContain("Lietuva 2.0");
        head.ShouldNotContain("id=\"tab-active\"");
        html.ShouldNotContain("<p class=\"label\">Lietuva 2.0</p>");
        html.ShouldMatch("<div class=\"stack page-head__rest\">\\s*<nav class=\"views\" aria-label=\"Projektų sąrašai\" data-keep-place>");
        html.ShouldContain("<p class=\"small num\" role=\"status\" id=\"found\">Rasta projektų: ");

        // Owner, 2026-11-23: the row is the agenda's: the sides' numbers stand in the side column with the bar (one number a
        // side, without the count for accounts older than 30 days, owner 2026-11-21), the participants' line there ends with
        // the number of arguments, and the text line says neither; two orders; the planned filter is a box in the form.
        var row = html[html.IndexOf("id=\"bill-XVP-0618\"", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</li>", StringComparison.Ordinal)];
        var side = row[row.IndexOf("tl-item__side", StringComparison.Ordinal)..];
        side.ShouldMatch("id=\"home-counts-XVP-0618\">\\s*<span class=\"nowrap\"><span class=\"choice choice--for\">už</span> 1 ·</span>\\s*<span class=\"nowrap\"><span class=\"choice choice--against\">prieš</span> 0</span>\\s*</span>");
        side.ShouldNotContain("(0)");
        side.IndexOf("už</span> 1", StringComparison.Ordinal).ShouldBeLessThan(side.IndexOf("<svg", StringComparison.Ordinal), "the numbers, then the bar");
        var text = row[..row.IndexOf("tl-item__side", StringComparison.Ordinal)];
        side.ShouldMatch("<b>1</b> dalyvis ·</span>\\s*<span class=\"nowrap\">argumentų 1 ·</span>\\s*<span class=\"nowrap\">riba [\\d\\s]+</span>");
        text.ShouldNotContain("argumentų", customMessage: "the arguments are said in the right column, after the participants (owner, 2026-11-23)");
        text.ShouldNotContain("dalyvių", customMessage: "the participants are said once, in the right column (owner, 2026-11-23)");
        text.ShouldNotContain("už</span> 1", customMessage: "not in the text line");
        text.ShouldContain("<a class=\"tag tag--ink num\" href=\"/seimas/XVP-0618\">XVP-0618</a>", customMessage: "the number tag leads to the bill, as in the agenda");
        row.ShouldNotContain("id=\"counts-XVP-0618\"", customMessage: "the shared figures replace the list's own counts");
        row.ShouldNotContain("id=\"reached-XVP-0618\"", customMessage: "nor does the list say the threshold on a line of its own");
        html.ShouldContain("<b aria-current=\"true\" id=\"sort-aktyvumas\">pagal aktyvumą</b>");
        html.ShouldContain("<a href=\"/projektai?rikiuoti=data\" id=\"sort-data\">pagal planuojamą datą</a>");
        html.ShouldNotContain("rikiuoti=argumentai");
        html.ShouldNotContain("rikiuoti=dalyviai");
        // Owner, 2026-11-21: the filter is a box in the search form, applied with it; no link of its own. Under "Filtrai",
        // above its "Rodyti" (owner, 2026-12-05).
        var form = html[html.IndexOf("id=\"bill-search\"", StringComparison.Ordinal)..];
        form = form[..form.IndexOf("</form>", StringComparison.Ordinal)];
        form.ShouldContain("<label class=\"check small\"><input type=\"checkbox\" id=\"planned-only\" name=\"planuojami\" value=\"taip\" /><span>Planuojami per 14 dienų</span></label>");
        form.IndexOf("id=\"planned-only\"", StringComparison.Ordinal).ShouldBeLessThan(form.IndexOf("id=\"bill-filters-apply\"", StringComparison.Ordinal), "above the panel's button");
        form.ShouldContain("id=\"q-search\">Ieškoti</button>", customMessage: "\"Ieškoti\" beside the search");
        html.ShouldNotContain("id=\"planned\"");
        var (_, oldSort) = await PageAsync(stranger, "/projektai?rikiuoti=argumentai");
        oldSort.ShouldContain("<b aria-current=\"true\" id=\"sort-aktyvumas\">", customMessage: "an old order falls back to the default");
        html.ShouldNotContain("/kreipimaisi", customMessage: "the site links to /projektai directly, not through the redirect");
        ShouldSpeakOfUsersNotThePublic(html, notice: false);

        var (_, found) = await PageAsync(stranger, "/projektai?q=pajamu%20mokescio");
        found.ShouldContain("id=\"bill-XVP-0412\"", customMessage: "Lithuanian letters are ignored (design 8.12.5, one search for every list of bills)");
        found.ShouldNotContain("id=\"bill-XVP-0533\"");
        var (_, foundLt) = await PageAsync(stranger, "/projektai?q=" + Uri.EscapeDataString("pajamų mokesčio"));
        foundLt.ShouldContain("id=\"bill-XVP-0412\"");
        foundLt.ShouldNotContain("id=\"bill-XVP-0533\"");

        // The planned filter keeps only bills planned within two weeks.
        await Database.PlanAsync(AppealSteps.SecondBill, ReasonsToComeSteps.VilniusToday().AddDays(3));
        try
        {
            var (_, planned) = await PageAsync(stranger, "/projektai?planuojami=taip");
            planned.ShouldContain("id=\"bill-XVP-0533\"");
            planned.ShouldNotContain("id=\"bill-XVP-0618\"");

            // While on, the box is ticked and the form keeps the order; the orders keep the search and the filter.
            var (_, searched) = await PageAsync(stranger, "/projektai?rikiuoti=data&q=rinkliav&planuojami=taip");
            searched.ShouldContain("<input type=\"checkbox\" id=\"planned-only\" name=\"planuojami\" value=\"taip\" checked />");
            searched.ShouldNotContain("type=\"hidden\" name=\"planuojami\"");
            searched.ShouldContain("type=\"hidden\" name=\"rikiuoti\" value=\"data\"");
            searched.ShouldContain("<a href=\"/projektai?q=rinkliav&planuojami=taip\" id=\"sort-aktyvumas\">");
            var (_, byDate) = await PageAsync(stranger, "/projektai?rikiuoti=data");
            byDate.IndexOf("id=\"bill-XVP-0533\"", StringComparison.Ordinal).ShouldBeLessThan(byDate.IndexOf("id=\"bill-XVP-0618\"", StringComparison.Ordinal), "the planned one first");
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
        }

        var (closedStatus, closed) = await PageAsync(stranger, "/projektai/uzdaryti");
        closedStatus.ShouldBe(HttpStatusCode.OK);
        closed.ShouldNotContain("id=\"bill-XVP-0618\"", customMessage: "an open bill is not on the closed tab");

        // Owner, 2026-11-23: the three views of "Projektai" each lead with their own paragraph, saying what the list is.
        const string activeLead = "<p class=\"lead\">Projektai, kurių Seimas dar nebaigė svarstyti. Dėl kiekvieno galite nurodyti, ko prašote Seimo narių, ir parašyti argumentų.</p>";
        const string closedLead = "<p class=\"lead\">Projektai, kuriuos Seimas jau baigė svarstyti: po galutinio balsavimo, atmesti ar atsiimti. Dalyvių skaičiai užfiksuoti ir nebesikeičia.</p>";
        const string agendaLead = "<p class=\"lead\">Projektai, kuriuos Seimas planuoja svarstyti artimiausiomis dienomis. Dėl kiekvieno galite nurodyti, ko prašote Seimo narių.</p>";
        var (_, active) = await PageAsync(stranger, "/projektai");
        var (_, agenda) = await PageAsync(stranger, "/darbotvarke");
        active.ShouldContain(activeLead);
        active.ShouldNotContain(closedLead);
        active.ShouldNotContain(agendaLead);
        closed.ShouldContain(closedLead);
        closed.ShouldNotContain(activeLead);
        closed.ShouldNotContain(agendaLead);
        agenda.ShouldContain(agendaLead);
        agenda.ShouldNotContain(activeLead);
        agenda.ShouldNotContain(closedLead);
    }

    /// <summary>
    /// Owner, 2026-11-23: the closed view of the list is its own address, <c>/projektai/uzdaryti</c>, the same page; no query
    /// parameter chooses a view, and an address under <c>/projektai</c> that is not the closed view is a plain 404.
    /// </summary>
    [Fact]
    public async Task The_closed_view_is_its_own_address_and_the_old_query_parameter_chooses_nothing()
    {
        using var stranger = NewBrowser();
        const string closedLead = "Projektai, kuriuos Seimas jau baigė svarstyti";
        const string activeLead = "Projektai, kurių Seimas dar nebaigė svarstyti";

        var (status, closed) = await PageAsync(stranger, "/projektai/uzdaryti");
        status.ShouldBe(HttpStatusCode.OK);
        closed.ShouldContain("<title>Projektai · Lietuva 2.0</title>");
        closed.ShouldContain(closedLead);
        closed.ShouldNotContain(activeLead);
        closed.ShouldContain("<b aria-current=\"page\" id=\"tab-closed\">Uždaryti</b>");
        closed.ShouldContain("<a href=\"/projektai\" id=\"tab-active\">Aktyvūs</a>");
        closed.ShouldContain("<a href=\"/darbotvarke\" id=\"view-agenda\">Darbotvarkė</a>");
        closed.ShouldContain("<a href=\"/darbotvarke\" id=\"tab-bills\" aria-current=\"page\">Projektai</a>", customMessage: "the tab Projektai stays current");
        closed.ShouldContain("<a class=\"drop__toggle drop__link\" href=\"/darbotvarke\" id=\"nav-projects\" aria-current=\"true\">Seimas</a>");
        closed.ShouldContain("id=\"nav-tab-bills\" aria-current=\"page\"", customMessage: "the dropdown marks the tab too");
        closed.ShouldContain("<form class=\"list-filters\" method=\"get\" action=\"/projektai/uzdaryti\"");
        closed.ShouldNotContain("name=\"skirtukas\"");
        closed.ShouldNotContain("id=\"sort\"", customMessage: "the closed view has no order");

        var (_, active) = await PageAsync(stranger, "/projektai");
        active.ShouldContain("<form class=\"list-filters\" method=\"get\" action=\"/projektai\"");
        active.ShouldContain("<b aria-current=\"page\" id=\"tab-active\">Aktyvūs</b>");
        active.ShouldContain("<a href=\"/projektai/uzdaryti\" id=\"tab-closed\">Uždaryti</a>");

        // The old query parameter is not read: it is the active view.
        var (oldStatus, old) = await PageAsync(stranger, "/projektai?skirtukas=uzdaryti");
        oldStatus.ShouldBe(HttpStatusCode.OK);
        old.ShouldContain(activeLead);
        old.ShouldNotContain(closedLead);
        old.ShouldContain("<b aria-current=\"page\" id=\"tab-active\">Aktyvūs</b>");

        // A search stays on the view it is made on, and its clear link too.
        var (_, searchedClosed) = await PageAsync(stranger, "/projektai/uzdaryti?q=XVP");
        searchedClosed.ShouldContain("action=\"/projektai/uzdaryti\"");
        searchedClosed.ShouldContain("<a class=\"small\" href=\"/projektai/uzdaryti\" id=\"bill-clear\">Išvalyti</a>");
        var (_, searchedActive) = await PageAsync(stranger, "/projektai?q=XVP");
        searchedActive.ShouldContain("action=\"/projektai\"");
        searchedActive.ShouldContain("<a class=\"small\" href=\"/projektai\" id=\"bill-clear\">Išvalyti</a>");

        // Nothing else lives under the list's address.
        foreach (var address in new[] { "/projektai/xyz", "/projektai/aktyvus", "/projektai/uzdaryti/xyz" })
        {
            (await PageAsync(stranger, address)).Status.ShouldBe(HttpStatusCode.NotFound, address);
        }
    }

    [Fact]
    public async Task The_list_answer_is_sorted_by_the_asked_order_and_public()
    {
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        var moderator = (await ModeratorAsync()).Browser;
        var (a, _) = await Factory.MemberAsync();
        var (b, _) = await Factory.MemberAsync();
        using var _a = a;
        using var _b = b;
        await Database.PrepareBillAsync(a, moderator, AppealSteps.ThirdBill, "for");
        (await b.TakeSideAsync(AppealSteps.ThirdBill, "against")).Dispose();
        for (var i = 0; i < 3; i++)
        {
            (await a.WriteReasonAsync(AppealSteps.SecondBill, "for", "Argumentas apie rinkliavas nr. " + i)).Dispose();
        }

        // Followers count into activity (8.12.5); here nobody follows either bill (a first side follows it, so those go), to
        // tie the two. XVP-0618: 2 participants, 1 argument (activity 3); XVP-0533: 0 participants, 3 arguments (activity 3).
        foreach (var bill in new[] { AppealSteps.SecondBill, AppealSteps.ThirdBill })
        {
            await Database.UnfollowBillAsync(bill);
        }

        using var stranger = NewBrowser();
        async Task<string[]> Order(string? sort) => (await stranger.GetJsonAsync<BillListResponse>(AppealRoutes.AppealsList(null, false, false, null, sort)))
            .Items.Select(i => i.Bill.Number).Where(n => n is AppealSteps.SecondBill or AppealSteps.ThirdBill).ToArray();
        (await Order("participants")).ShouldBe([AppealSteps.ThirdBill, AppealSteps.SecondBill]);
        (await Order("arguments")).ShouldBe([AppealSteps.SecondBill, AppealSteps.ThirdBill]);
        (await Order(null)).ShouldBe([AppealSteps.SecondBill, AppealSteps.ThirdBill], "equal activity, then by number");
        var item = (await stranger.GetJsonAsync<BillListResponse>(AppealRoutes.Appeals)).Items.Single(i => i.Bill.Number == AppealSteps.SecondBill);
        item.Arguments.ShouldBe(3);
        item.Counts.ShouldBe(new SideCountsResponse(0, 0, 0, 0));
        using var response = await stranger.Client.GetAsync(AppealRoutes.AppealsList(null, false, false, null, "arguments"));
        response.Headers.CacheControl!.Public.ShouldBeTrue();
    }
    [Theory]
    [InlineData("/moderavimas")]
    [InlineData("/administravimas/nustatymai")]
    [InlineData("/administravimas/paskyros")]
    public async Task Staff_pages_send_visitors_to_sign_in(string path)
    {
        using var stranger = NewBrowser();
        using var response = await stranger.Client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldStartWith("/prisijungti");
    }

    [Fact]
    public async Task The_moderation_page_lists_the_queue_for_a_moderator_and_refuses_a_member()
    {
        var (writer, _) = await Factory.MemberAsync();
        using var _w = writer;
        const string Flagged = "Daugiau rasite https://pavyzdys.test/rinkliavos";
        (await writer.WriteReasonAsync(AppealSteps.SecondBill, "for", Flagged)).Dispose();

        var (status, html) = await PageAsync((await ModeratorAsync()).Browser, "/moderavimas?skiltis=argumentai");
        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain(Flagged);
        // Each action is its own control (design 8.3); the fields open only when one is chosen.
        html.ShouldContain(">Skelbti</button>", customMessage: "a waiting argument is offered for publication");
        html.ShouldNotContain(">Grąžinti autoriui</button>");
        html.ShouldNotContain("Prašomi kreipimaisi");
        html.ShouldNotContain("id=\"statement-", customMessage: "no statement field before an action is chosen");

        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await PageAsync(member, "/moderavimas")).Html.ShouldContain("Moderuoti galima tik prisijungus darbuotojo prieigos raktu");
    }

    /// <summary>
    /// Design 8.15: "Kas yra riba?" answers in place with the number that holds now: a bill's own threshold when a moderator
    /// set one, otherwise the current setting, which the methodology's row "Riba" (without repeating the word) says too.
    /// </summary>
    [Fact]
    public async Task The_threshold_hint_says_the_number_that_holds_now_for_the_bill_and_follows_the_setting()
    {
        const string Meaning = "Riba – dalyvių skaičius (abi pusės kartu), kurį pasiekęs projektas gali patekti į suvestines Seimo nariams.";
        var moderator = (await ModeratorAsync()).Browser;
        await Database.PrepareBillAsync(moderator, moderator, AppealSteps.ThirdBill, side: null, threshold: 150);
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        using var stranger = NewBrowser();

        var (ownStatus, own) = await PageAsync(stranger, "/seimas/" + AppealSteps.ThirdBill);
        ownStatus.ShouldBe(HttpStatusCode.OK);
        HintOf(own, "threshold-what").ShouldBe(("Kas yra riba?", Meaning + " Šiam projektui moderatorius nustatė savą ribą: dabar – 150.", "/metodika#threshold"));
        own.ShouldContain("id=\"threshold-set-by\"", customMessage: "the moderator's own number is still said beside the progress");

        var admin = (await AdministratorAsync()).Browser;
        await using (await admin.WithSettingAsync("Digest:ThresholdDefault", 120))
        {
            HintOf((await PageAsync(stranger, "/seimas/" + AppealSteps.SecondBill)).Html, "threshold-what").Answer.ShouldBe(Meaning + " Dabar – 120.");
            HintOf((await PageAsync(stranger, "/seimas/" + AppealSteps.ThirdBill)).Html, "threshold-what").Answer.ShouldEndWith("dabar – 150.", customMessage: "a bill's own number does not follow the default");

            // Owner, 2026-11-21: the lists carry no hint; the bill's page and the methodology say what "riba" is.
            (await PageAsync(stranger, "/projektai")).Html.ShouldNotContain("id=\"threshold-what\"");
            (await PageAsync(stranger, "/darbotvarke")).Html.ShouldNotContain("id=\"threshold-what\"");

            (await PageAsync(stranger, "/metodika")).Html.ShouldContain("<dd class=\"num\">dalyvių skaičius (abi pusės kartu), kurį pasiekęs projektas gali patekti į suvestines Seimo nariams. Dabar – 120. Šį skaičių gali keisti administratorius");
        }

        HintOf((await PageAsync(stranger, "/seimas/" + AppealSteps.SecondBill)).Html, "threshold-what").Answer.ShouldBe(Meaning + " Dabar – 100.", "the setting is back");
    }

    [Fact]
    public async Task The_rules_for_moderators_and_the_summary_rules_with_their_current_values_are_public()
    {
        using var stranger = NewBrowser();
        var (rulesStatus, rules) = await PageAsync(stranger, "/moderavimo-taisykles");
        rulesStatus.ShouldBe(HttpStatusCode.OK);
        rules.ShouldContain("Moderavimo taisyklės");
        rules.ShouldContain("nemato, kas kurią pusę pasirinko");
        rules.ShouldContain("mailto:moderatoriai@lt2.test");

        var (_, method) = await PageAsync(stranger, "/metodika");
        method.ShouldContain("Kas patektų į suvestines Seimo nariams");
        // Design 8.15: the row "Riba" says what the threshold is, then its number as what holds now and who can change it.
        method.ShouldContain("<dt id=\"threshold\">Riba</dt><dd class=\"num\">dalyvių skaičius (abi pusės kartu), kurį pasiekęs projektas gali patekti į suvestines Seimo nariams. Dabar – 100. Šį skaičių gali keisti administratorius, o moderatorius – nustatyti projektui kitą, ne mažesnį už mažiausią ribą (dabar – 50).</dd>");
        method.ShouldNotContain("visiems projektams");
        method.ShouldContain("pirmadienį 07:00");
        method.ShouldContain("darbo dieną prieš posėdį, 12:00");
        method.ShouldContain("kiekviena suvestinė paruošiama 24 val. anksčiau", customMessage: "design 8.19.2, owner 2026-11-17");
        method.ShouldContain("Skaičiai – tokie, kokie yra išsiunčiant.");
        method.ShouldContain("savaitės riba vienam Seimo nariui: 2");
        method.ShouldContain("pasikeitė bent 10 %");
        method.ShouldContain("Argumentai yra vieši: kiekvienas rodomas su autoriaus vardu ir puse");
        method.ShouldContain("Savo argumentą autorius gali atsiimti, kol dalyvauti dėl projekto galima.");
        method.ShouldContain("Argumentų dėl vieno projekto</dt><dd class=\"num\">neribojama");
        method.ShouldContain("„Man svarbu“ žymų dėl vieno projekto</dt><dd class=\"num\">neribojama");
        method.ShouldContain("kai iš per paskutines 72 val. pateiktų pozicijų bent 30 %");
        // Design 8.4 (owner, 2026-11-17): the party group minimum is the setting Digest:PartyGroupMinimum, as it holds now.
        var groupMinimum = Lt2.SharedKernel.SettingKeys.DigestPartyGroupMinimum.Default;
        method.ShouldContain($"rodomi tik kai grupėje žmonių yra bent {groupMinimum}");

        var api = await stranger.GetJsonAsync<Lt2.Api.Contracts.Digests.DigestRulesResponse>(Lt2.Api.Contracts.Digests.DigestRoutes.Rules);
        api.ShouldBe(new Lt2.Api.Contracts.Digests.DigestRulesResponse(100, 50, "07:00", "12:00", 2, 0.10m, 0.30m, 50, 72, groupMinimum, 30, 2)
        {
            // Design 8.33.5: which supported proposals a summary names.
            ProposalMinimum = 10,
            ProposalSideMinimum = 10,
            ProposalsPerBill = 3, BeforeCommittee = "12:00", ProposalBringsBill = 50,
        });
    }

    [Fact]
    public async Task The_edit_history_of_a_description_is_public_without_the_editor()
    {
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        var staff = await ModeratorAsync();
        var moderator = staff.Browser;
        var first = AppealSteps.Description.Replace("32 %", "30 %", StringComparison.Ordinal);
        foreach (var text in new[] { first, AppealSteps.Description })
        {
            (await moderator.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(AppealSteps.SecondBill), new ModeratorDescriptionRequest { Description = text, Statement = "Bandymas." }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var stranger = NewBrowser();
        var history = await stranger.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(AppealSteps.SecondBill));
        history.Last().OldText.ShouldBe(first);
        history.Last().NewText.ShouldBe(AppealSteps.Description);

        var (status, html) = await PageAsync(stranger, "/seimas/XVP-0533/istorija");
        status.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain(first, Case.Sensitive, "the first version whole");
        // Owner, 2026-11-18: the next one shows what it changed against it.
        html.ShouldContain("<del><span class=\"visually-hidden\">pašalinta: </span>30</del><ins><span class=\"visually-hidden\">pridėta: </span>32</ins> %");
        // The text before the change, whole, one click away (owner, 2026-11-18): the original stays reachable in full even
        // when it was never stored as a version of its own.
        Regex.IsMatch(html, "<summary class=\"linkish small\">Rodyti tekstą prieš pakeitimą</summary>\\s*<p class=\"typed\">" + Regex.Escape(first) + "</p>\\s*</details>")
            .ShouldBeTrue("the text before the change, whole");
        html.IndexOf("pašalinta: </span>30</del>", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf(first, StringComparison.Ordinal), "newest first");
        html.ShouldContain(AppealSteps.Description);
        // The moderator's statement is public with each entry (design 8.13, owner 2026-11-25); who wrote it is not.
        html.ShouldContain("<span class=\"label\">Paaiškinimas</span>");
        Regex.Count(html, "<p class=\"typed\">Bandymas\\.</p>").ShouldBe(2, "one statement for each of the two entries");
        html.ShouldNotContain(staff.Email, Case.Insensitive, "nor the editor");
        history.ShouldAllBe(h => h.Statement == "Bandymas.");
        (await PageAsync(stranger, "/seimas/XVP-0533")).Html.ShouldContain("href=\"/seimas/XVP-0533/istorija\"");
    }
}
