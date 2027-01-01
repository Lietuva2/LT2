using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>Design 7.3: the parliament pages as the server renders them (no JavaScript involved).</summary>
public sealed partial class ParliamentPageTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Nbsp = " ";

    private async Task<(HttpStatusCode Status, string Html)> PageAsync(string path)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(path);
        return (response.StatusCode, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    private async Task<string> OkAsync(string path)
    {
        var (status, html) = await PageAsync(path);
        status.ShouldBe(HttpStatusCode.OK, path);
        return html;
    }

    public static TheoryData<string> Pages() => new(
        "/seimo-nariai", "/p/jonas-petraitis", "/p/jonas-petraitis/balsavimai", "/frakcijos/reformu-partijos-frakcija",
        "/komitetai/biudzeto-ir-finansu-komitetas", "/seimas/XVP-0412", "/seimas/balsavimai", "/seimas/balsavimai/99100002", "/metodika", "/seimo-duomenys");

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_parliament_page_is_server_rendered_in_lithuanian_with_one_h1_the_attribution_and_nothing_inline(string path)
    {
        var html = await OkAsync(path);

        html.ShouldContain("<html lang=\"lt\">");
        H1().Count(html).ShouldBe(1, path);
        html.ShouldContain("Lietuvos Respublikos Seimo atvirieji duomenys");
        html.ShouldContain("href=\"https://creativecommons.org/licenses/by/4.0/deed.lt\"");
        html.ShouldNotContain(" style=\"");
        InlineScript().Matches(html).ShouldBeEmpty();
        html.ShouldContain("Seimo narių ir balsavimų duomenys čia išgalvoti");
    }
    [Fact]
    public async Task The_mp_list_shows_sitting_and_former_mps_and_filters_with_a_plain_get_form()
    {
        var html = await OkAsync("/seimo-nariai");
        html.ShouldContain("<form class=\"list-filters\" method=\"get\" action=\"/seimo-nariai\"", customMessage: "design 8.16: the filters lie on the ground above the list's sheet");
        ListHeadSteps.Heading(html, "Seimo nariai");
        // Design 7.3: a list in the order of the last names shows the last name first.
        foreach (var name in new[] { "Petraitis Jonas", "Jonaitienė Ona", "Kadagytė Aurelija" })
        {
            html.ShouldContain($">{name}</a>");
        }

        html.ShouldNotContain(">Jonas Petraitis</a>");
        html.ShouldContain("<span class=\"small\">Mišri Seimo narių grupė</span>", Case.Sensitive, "an MP of no faction has the mixed group in its place");

        html.IndexOf("Dabartiniai Seimo nariai", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("Buvę šios kadencijos Seimo nariai", StringComparison.Ordinal));
        html[html.IndexOf("Buvę šios kadencijos Seimo nariai", StringComparison.Ordinal)..].ShouldContain("Alksninis Tadas</a>");
        // Design 8.16.5 (owner, 2026-11-21): each group's heading row stays at the top of the screen.
        ListHeadSteps.StickyRow(html, ">Dabartiniai Seimo nariai</h2>").ShouldBe("<div class=\"row list-head\"><h2>Dabartiniai Seimo nariai</h2></div>");
        // Design 7.3: the faction as small print, the whole row to the profile; the fixture's few MPs need no letters.
        html.ShouldNotContain("Iškėlė");
        html.ShouldNotContain("id=\"mp-letters\"");
        ListHeadSteps.StickyRow(html, ">Buvę šios kadencijos Seimo nariai</h2>").ShouldBe("<div class=\"row list-head\"><h2>Buvę šios kadencijos Seimo nariai</h2></div>");

        var filtered = await OkAsync("/seimo-nariai?frakcija=reformu-partijos-frakcija");
        filtered.ShouldContain("Rasta: 4");
        filtered.ShouldNotContain("Jonaitienė Ona</a>");
        (await OkAsync("/seimo-nariai?q=azuol")).ShouldContain("Rasta: 1");
        // The list shows the last name first, so a name typed either way round finds the MP.
        (await OkAsync("/seimo-nariai?q=jonas+petraitis")).ShouldContain(">Petraitis Jonas</a>");
        (await OkAsync("/seimo-nariai?q=petraitis+jonas")).ShouldContain(">Petraitis Jonas</a>");
    }

    [Fact]
    public async Task A_profile_shows_both_statistics_with_their_counts_in_whole_per_cent_with_a_no_break_space()
    {
        var html = await OkAsync("/p/jonas-petraitis");

        html.ShouldContain("<h1>Jonas Petraitis</h1>");
        html.ShouldContain("Seimo narys");
        html.ShouldContain("Dalyvavimas balsavimuose");
        html.ShouldContain($"100{Nbsp}%");
        html.ShouldContain("balsavo 7 iš 7");
        html.ShouldContain("Balsavo kaip frakcija");
        html.ShouldContain($"71{Nbsp}%");
        html.ShouldContain("5 iš 7, kai frakcija turėjo poziciją");
        html.ShouldContain("frakcija balsavo laisvai: 0");
        html.ShouldContain("pavyzdys.jonas.petraitis@lrs.lt");
        html.ShouldNotContain("Profilis sudarytas automatiškai", customMessage: "the source line says it (design 8.15, annex M-2)");
        html.ShouldContain("Šaltinis:");
    }

    [Fact]
    public async Task A_consensus_vote_is_listed_only_in_the_full_history_and_has_no_choice_or_numbers()
    {
        const string vote = "/seimas/balsavimai/99100003";
        (await OkAsync("/p/jonas-petraitis")).ShouldNotContain(vote);
        var html = await OkAsync("/p/jonas-petraitis/balsavimai");
        html.ShouldContain(vote);
        var row = html[html.IndexOf(vote, StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</li>", StringComparison.Ordinal)];

        row.ShouldContain("Pritarta bendru sutarimu");
        row.ShouldContain("Atskirų Seimo narių balsų nėra");
        row.ShouldNotContain("choice");
    }

    [Fact]
    public async Task A_share_with_nothing_to_count_shows_no_data_never_zero_per_cent()
    {
        await Database.ExecuteAsync(
            "UPDATE parliament.mp_stat SET votes_held = 0, votes_taken_part = 0, votes_with_faction_position = 0, voted_with_faction = 0, free_votes = 0 " +
            "WHERE person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = 99000013)");
        try
        {
            var html = await OkAsync("/p/aurelija-kadagyte");
            var record = html[html.IndexOf("id=\"participation\"", StringComparison.Ordinal)..html.IndexOf("Naujausi balsavimai", StringComparison.Ordinal)];

            record.ShouldContain("Duomenų nėra");
            record.ShouldNotContain($"0{Nbsp}%");
        }
        finally
        {
            await Database.ExecuteAsync(
                "UPDATE parliament.mp_stat SET votes_held = 4, votes_taken_part = 4, votes_with_faction_position = 2, voted_with_faction = 2, free_votes = 2 " +
                "WHERE person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = 99000013)");
        }
    }

    [Fact]
    public async Task A_mixed_group_member_shows_the_group_in_the_factions_place_and_under_roles_and_counts_only_the_faction_time_votes()
    {
        var html = await OkAsync("/p/rasa-ievaite");

        html.ShouldContain("<dt>Mišri Seimo narių grupė</dt>");
        html.ShouldContain("<span class=\"tag tag--ink\">Mišri Seimo narių grupė</span>", Case.Sensitive, "where the MP is today stands at the top (owner, 2027-01-01)");
        html.ShouldNotContain("class=\"tag tag--ink\" href=\"/frakcijos/", customMessage: "the faction the MP left is not a tag");
        html.ShouldContain("3 iš 3, kai frakcija turėjo poziciją");
        html.ShouldContain("frakcija balsavo laisvai: 0", Case.Sensitive, "the line shows while the MP has faction-time votes");
    }

    [Fact]
    public async Task The_Speaker_has_the_post_in_the_factions_place()
    {
        const string speaker = "WHERE \"to\" IS NULL AND person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = 99000014)";
        await Database.ExecuteAsync("UPDATE parliament.membership SET role = 'Seimo Pirmininkė' " + speaker);
        try
        {
            (await OkAsync("/p/rasa-ievaite")).ShouldContain("<span class=\"tag tag--ink\">Seimo Pirmininkė</span>");
            (await OkAsync("/seimo-nariai?q=ievaite")).ShouldContain("<span class=\"small\">Seimo Pirmininkė</span>");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.membership SET role = 'Grupės narė' " + speaker);
        }
    }

    [Fact]
    public async Task A_sitting_MP_in_no_faction_and_no_mixed_group_is_shown_as_without_a_faction()
    {
        const string mixed = "WHERE body_id IN (SELECT id FROM parliament.body WHERE name = 'Mišri Seimo narių grupė') " +
            "AND person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = 99000014)";
        await Database.ExecuteAsync("UPDATE parliament.membership SET \"to\" = \"from\" " + mixed);
        try
        {
            (await OkAsync("/p/rasa-ievaite")).ShouldContain("<span class=\"tag tag--ink\">Be frakcijos</span>");
            (await OkAsync("/seimo-nariai?q=ievaite")).ShouldContain("<span class=\"small\">Be frakcijos</span>");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.membership SET \"to\" = NULL " + mixed);
        }
    }

    [Fact]
    public async Task When_faction_time_does_not_cover_the_mandate_the_figure_names_the_faction_and_the_period()
    {
        var rasa = await OkAsync("/p/rasa-ievaite");

        rasa.ShouldContain("id=\"faction-period\"");
        rasa.ShouldContain("Skaičiuojama tik narystės frakcijoje laikotarpiu: Reformų partijos frakcija, 2024 m. lapkričio 14 d. – 2026 m. balandžio 30 d.</span>");
        rasa.ShouldNotContain("30 d..", customMessage: "the date's full stop ends the sentence");
    }

    [Theory]
    [InlineData("/p/jonas-petraitis")]
    [InlineData("/p/darius-liepaitis")]
    [InlineData("/p/tadas-alksninis")]
    public async Task When_faction_time_covers_the_whole_mandate_no_period_line_is_shown(string path) =>
        (await OkAsync(path)).ShouldNotContain("id=\"faction-period\"", customMessage: "a move between factions or an ended mandate leaves no gap");

    [Fact]
    public async Task A_former_mp_is_labelled_as_such_with_the_end_of_the_mandate()
    {
        var html = await OkAsync("/p/tadas-alksninis");

        html.ShouldContain("Buvęs Seimo narys");
        html.ShouldContain("Mandatas iki");
        html.ShouldContain("2026 m. balandžio 15 d.");
    }

    /// <summary>
    /// Design 7.1, 8.5.2: no ranking or score on a profile, and a profile nobody took over says nothing about joining. Ona
    /// Jonaitienė's profile is never taken over by any test, so it keeps guarding the profile nobody took over; the line of a
    /// taken-over profile ("Profilį tvarko Seimo narys arba jo biuras") is checked in <c>MpLinkTests</c>.
    /// </summary>
    [Fact]
    public async Task Nothing_on_a_profile_ranks_scores_or_mentions_joining()
    {
        var html = (await OkAsync("/p/ona-jonaitiene")).ToLowerInvariant();
        html.ShouldContain("ona jonaitienė", customMessage: "the swept page is the profile");

        foreach (var word in new[] { "reiting", "vieta tarp", "balas", "prisijungęs prie lietuva", "neprisijung", "išlaid", "profilį tvarko", "managed-by" })
        {
            html.ShouldNotContain(word, customMessage: word);
        }
    }

    [Fact]
    public async Task A_faction_page_lists_members_and_its_positions_neutrally_with_free_votes_named()
    {
        var html = await OkAsync("/frakcijos/regionu-aljanso-frakcija");

        html.ShouldContain("<h1>Regionų aljanso frakcija</h1>");
        html.ShouldContain(">Liepaitis Darius</a>", customMessage: "design 7.3: the members, in the order of their last names, show the last name first");
        html.ShouldContain("Buvę nariai");
        html.ShouldContain("balsavo laisvai");
    }

    [Fact]
    public async Task A_committee_page_lists_its_members_with_roles()
    {
        var html = await OkAsync("/komitetai/biudzeto-ir-finansu-komitetas");

        html.ShouldContain("<h1>Biudžeto ir finansų komitetas</h1>");
        html.ShouldContain("Komiteto pirmininkė");
        html.ShouldContain(">Beržinytė Eglė</a>", customMessage: "design 7.3: the members, in the order of their last names, show the last name first");
    }

    [Fact]
    public async Task A_bill_page_shows_its_stages_with_results_and_the_stage_not_yet_voted_without_a_date()
    {
        var html = await OkAsync("/seimas/XVP-0412");

        html.ShouldContain("<h1>Gyventojų pajamų mokesčio įstatymo pataisa</h1>");
        html.ShouldContain("71 : 38");
        html.ShouldContain("74 : 44");
        html.ShouldContain("dar nebalsuota");
        html.ShouldNotContain("Planuojama", customMessage: "open data has no planned dates, so none is shown");
    }

    [Fact]
    public async Task A_vote_page_has_the_totals_a_seat_per_mp_and_every_ballot()
    {
        var html = await OkAsync("/seimas/balsavimai/99100002");

        html.ShouldContain("class=\"figure__num\">71</span>");
        html.ShouldContain("class=\"figure__num\">38</span>");
        html.ShouldContain("<svg class=\"seatmap\"");
        Regex.Count(html, "<rect [^>]*class=\"seat ").ShouldBe(13);
        Regex.IsMatch(html, "<circle [^>]*class=\"seat").ShouldBeFalse("a seat is a square, not a circle (the hint's drawn \"i\" has circles of its own)");
        html.ShouldContain("<svg class=\"splitbar");
        html.ShouldContain("Jonas Petraitis (RPF): Prieš");
    }

    [Fact]
    public async Task A_procedural_vote_says_what_it_was_about_once()
    {
        var html = await OkAsync("/seimas/balsavimai/99100101");

        html.ShouldContain("<h1>Dėl posėdžio darbotvarkės patvirtinimo</h1>");
        html.ShouldNotContain("id=\"vote-wording\"");
        Regex.Count(html[html.IndexOf("<main", StringComparison.Ordinal)..], ">[^<]*Dėl posėdžio darbotvarkės").ShouldBe(1, "in the text shown; \"Dalintis\" carries the title in an attribute");
    }

    [Fact]
    public async Task A_vote_on_a_bill_keeps_the_bill_as_heading_and_the_wording_under_it()
    {
        var html = await OkAsync("/seimas/balsavimai/99100002");

        html.ShouldContain("<h1>Gyventojų pajamų mokesčio įstatymo pataisa</h1>");
        html.ShouldContain("<p class=\"lead\" id=\"vote-wording\">Pritarti projektui po pateikimo</p>");
        Regex.IsMatch(html, "Posėdžio pradžia:\\s*<span class=\"num\">2026 m. kovo 17 d. 10:00</span>").ShouldBeTrue(html[html.IndexOf("Posėdžio", StringComparison.Ordinal)..][..120]);
    }

    [Fact]
    public async Task A_vote_approved_by_consensus_is_shown_without_numbers()
    {
        var html = await OkAsync("/seimas/balsavimai/99100003");

        html.ShouldContain("Pritarta bendru sutarimu");
        html.ShouldContain("todėl balsų skaičių nėra");
        html.ShouldNotContain("figure__num");
        html.ShouldNotContain("class=\"seat ");
    }

    [Fact]
    public async Task A_votes_page_shows_the_seat_map_with_the_numbers_before_what_was_said()
    {
        // Design 8.18 (owner, 2026-12-29, 2026-12-30): the numbers and the map first; then, as on a phone, what was said, the factions and the MPs' votes.
        var html = await OkAsync("/seimas/balsavimai/99100002");
        int At(string part) => html.IndexOf(part, StringComparison.Ordinal);

        At("id=\"h-result\"").ShouldBeLessThan(At("figure__num"));
        At("figure__num").ShouldBeLessThan(At("class=\"seatmap\""));
        At("class=\"seatmap\"").ShouldBeLessThan(At("id=\"debate\""));
        At("id=\"debate\"").ShouldBeLessThan(At("id=\"h-factions\""));
        At("id=\"h-factions\"").ShouldBeLessThan(At("id=\"h-ballots\""));
    }

    [Fact]
    public async Task The_official_mismatch_note_is_shown_next_to_the_result()
    {
        var html = await OkAsync("/seimas/balsavimai/99100004");
        var result = html[html.IndexOf("id=\"h-result\"", StringComparison.Ordinal)..html.IndexOf("id=\"h-seats\"", StringComparison.Ordinal)];

        result.ShouldContain("id=\"official-note\"");
        result.ShouldContain("neatitinka protokole įrašytų suminių rezultatų");
    }

    [Fact]
    public async Task The_methodology_states_the_rules_as_built_and_when_the_data_was_last_imported()
    {
        var html = await OkAsync("/metodika");

        html.ShouldContain("bent du trečdaliai balsavusių jos narių");
        html.ShouldContain("Nedalyvavimas atsispindi atskirame dalyvavimo rodiklyje");
        html.ShouldContain("Mišri Seimo narių grupė nėra frakcija, todėl pozicijos neturi");
        html.ShouldContain("bendru sutarimu");
        html.ShouldContain("Paskutinį kartą duomenys sėkmingai atnaujinti");
        html.ShouldContain("CC BY 4.0");
    }

    [Fact]
    public async Task The_import_log_shows_a_days_runs_with_what_each_brought_and_every_source_line_links_to_it()
    {
        using var browser = NewBrowser();
        var imports = (await browser.Client.GetFromJsonAsync<Lt2.Api.Contracts.Meta.ImportsResponse>(Lt2.Api.Contracts.ParliamentRoutes.Imports))!;
        var day = Lt2.Web.Client.Display.DayOf(imports.Sources.Single().LastRunAt!.Value);

        var html = await OkAsync($"/seimo-duomenys?diena={Lt2.Web.Client.Display.Day(day)}");

        html.ShouldContain("Seimo duomenų gavimas");
        html.ShouldContain($"<span class=\"num\">{Lt2.Web.Client.Display.Day(day)}</span>");
        html.ShouldContain("Pirmą kartą gauta projektų");
        html.ShouldContain("href=\"/seimas/XVP-0412\"");
        html.ShouldContain("Gauta balsavimų");
        html.ShouldContain("href=\"/seimas/balsavimai/99100002\"");
        var speeches = html[html.IndexOf("data-kind=\"speeches\"", StringComparison.Ordinal)..];
        speeches = speeches[..speeches.IndexOf("</li></ul>", StringComparison.Ordinal)];
        speeches.ShouldContain("Gauta kalbų");
        speeches.ShouldNotContain("<a ", Case.Sensitive, "the agenda items speeches were given on, without links");
        (await OkAsync("/seimas/balsavimai")).ShouldContain("<a href=\"/seimo-duomenys\" class=\"source-line__log\">");
        (await OkAsync("/metodika")).ShouldContain("id=\"m-source-log\"");
    }

    [Fact]
    public async Task The_import_log_of_a_day_without_runs_says_so_and_a_date_it_cannot_read_says_how_to_write_one()
    {
        (await OkAsync("/seimo-duomenys?diena=2001-01-01")).ShouldContain("id=\"import-log-empty\"");
        (await OkAsync("/seimo-duomenys?diena=vakar")).ShouldContain("id=\"import-log-none\"");
    }

    [Fact]
    public async Task The_import_log_says_why_a_run_failed_without_quoting_a_server_fault_and_lists_the_e_seimas_reads_that_failed()
    {
                // A day of its own, long past: three failed runs, two of them for one reason, and one failed read, removed after the test.
        var at = new DateTimeOffset(2001, 2, 3, 8, 0, 0, TimeSpan.Zero);
        const string Document = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/89bd6dc1aaaa11f1aaaa000000009301";
        try
        {
            await Database.ExecuteAsync(
                "INSERT INTO parliament.import_run (id, started_at, finished_at, status, source, synthetic, requests, changes, changed_answers, error) VALUES " +
                "(gen_random_uuid(), @a, @a, 'failed', 'test', false, 1, 0, 0, 'Seimas open data unavailable for p2b.ad_seimo_nariai: HTTP 403'), " +
                "(gen_random_uuid(), @b, @b, 'failed', 'test', false, 1, 0, 0, 'NpgsqlException: password authentication failed for user lt2_worker'), " +
                "(gen_random_uuid(), @c, @c, 'failed', 'test', false, 1, 0, 0, 'Seimas open data unavailable for p2b.ad_seimo_nariai: HTTP 502')",
                ("a", at), ("b", at.AddHours(1)), ("c", at.AddHours(2)));
            await Database.ExecuteAsync(
                "INSERT INTO parliament.reading_problem (id, source, address, day, code, detail, first_at, last_at, times) VALUES " +
                "(gen_random_uuid(), 'agenda-document', @u, @d, 'too-many-removed', '5/9', @a, @b, 3)",
                ("u", Document), ("d", new DateOnly(2001, 2, 6)), ("a", at.AddMinutes(25)), ("b", at.AddHours(2)));

            var html = await OkAsync("/seimo-duomenys?diena=2001-02-03");

            html.ShouldContain("Kodėl: Seimo atviri duomenys nepateikė tinkamo atsakymo (<span class=\"num\">p2b.ad_seimo_nariai: HTTP 403</span>).");
                        html.ShouldContain("Kodėl: vidinė klaida.");
            // Design 7.2: what failed for one reason is one line, each time under "Rodyti visus".
            var folded = html[html.IndexOf("<strong class=\"num\">10:00–12:00</strong>", StringComparison.Ordinal)..];
            folded = folded[..folded.IndexOf("</details>", StringComparison.Ordinal)];
            folded.ShouldContain("kartų: 2");
            folded.ShouldContain("Kodėl: Seimo atviri duomenys nepateikė tinkamo atsakymo.");
            folded.IndexOf("HTTP 502", StringComparison.Ordinal).ShouldBeGreaterThan(folded.IndexOf("Rodyti visus", StringComparison.Ordinal));
            html.ShouldNotContain("password");
            html.ShouldNotContain("Npgsql");
            var problems = html[html.IndexOf("id=\"import-log-problems\"", StringComparison.Ordinal)..];
            problems.ShouldContain($"<a href=\"{Document}\" rel=\"noopener\">Seimo posėdžių darbotvarkė</a>");
            problems.ShouldContain("2001-02-06");
            problems.ShouldContain("kartų: 3");
            problems.ShouldContain("Kodėl: iš dienos būtų išbraukta per daug projektų (<span class=\"num\">būtų išbraukta 5 iš 9</span>).");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.import_run WHERE source = 'test' AND started_at >= @a AND started_at < @b", ("a", at.AddDays(-1)), ("b", at.AddDays(1)));
            await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address = @u", ("u", Document));
        }
    }

    [Theory]
    [InlineData("/nera-tokio-puslapio")]
    [InlineData("/p/nera-tokio")]
    [InlineData("/seimas/XVP-9999")]
    [InlineData("/seimas/balsavimai/12345")]
    [InlineData("/frakcijos/nera-tokios")]
    public async Task An_unknown_address_gets_the_not_found_page_with_the_layout_and_the_notice(string path)
    {
        var (status, html) = await PageAsync(path);

        status.ShouldBe(HttpStatusCode.NotFound);
        html.ShouldContain("Puslapis nerastas");
        html.ShouldContain("class=\"page top\"");
        html.ShouldContain("Seimo narių ir balsavimų duomenys čia išgalvoti");
    }

    /// <summary>
    /// The notice depends on the import state, cached for a minute. A "not found" page is a re-executed request, which Blazor
    /// renders in one pass without waiting for asynchronous work, so with the state not cached (the first request after the
    /// start, or a minute after the last) the notice went missing. The state forgotten before each request reproduces that
    /// whatever ran before.
    /// </summary>
    [Fact]
    public async Task The_not_found_page_has_the_notice_also_when_the_import_state_is_not_cached()
    {
        var cache = Factory.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        foreach (var path in new[] { "/nera-tokio-puslapio", "/p/nera-tokio", "/seimas/XVP-9999" })
        {
            cache.Remove(Lt2.Parliament.Infrastructure.ParliamentQueries.ImportsCacheKey);
            cache.Remove(Lt2.Parliament.Infrastructure.ParliamentDataNotice.CacheKey);
            var (status, html) = await PageAsync(path);
            status.ShouldBe(HttpStatusCode.NotFound, path);
            html.ShouldContain("Puslapis nerastas", Case.Sensitive, path);
            html.ShouldContain("Seimo narių ir balsavimų duomenys čia išgalvoti", Case.Sensitive, path);
        }
    }
    [Fact]
    public async Task The_theme_switch_script_loads_in_the_head_from_our_origin_and_its_button_is_hidden_until_it_runs()
    {
        var html = await OkAsync("/seimo-nariai");
        var head = html[..html.IndexOf("</head>", StringComparison.Ordinal)];

        Regex.IsMatch(head, "<script src=\"/?js/lt2-theme[^\"]*\\.js\"></script>").ShouldBeTrue();
        html.ShouldContain("data-theme-switch data-permanent hidden");
    }

    [GeneratedRegex("<h1[ >]")]
    private static partial Regex H1();

    [GeneratedRegex("<script(?![^>]*\\bsrc=)[^>]*>")]
    private static partial Regex InlineScript();
}
