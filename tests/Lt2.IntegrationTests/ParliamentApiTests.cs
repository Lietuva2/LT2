using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>Design 7.4: every public parliament operation over HTTP, on the invented parliament.</summary>
public sealed class ParliamentApiTests(DatabaseFixture database) : ApiTest(database)
{
    private async Task<T> GetAsync<T>(string url)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task The_current_term_is_term_10() =>
        (await GetAsync<TermResponse>(ParliamentRoutes.CurrentTerm)).ShouldBe(new TermResponse(10, "2024–2028 m. kadencija", new DateOnly(2024, 11, 14), null));

    [Fact]
    public async Task The_mps_are_listed_in_lithuanian_alphabetical_order_of_last_name_never_by_a_statistic()
    {
        var mps = await GetAsync<MpListResponse>(ParliamentRoutes.Mps);

        mps.Total.ShouldBe(14);
        mps.NextCursor.ShouldBeNull();
        mps.Items.Select(m => m.LastName).ShouldBe(
        [
            "Alksninis", "Ąžuolaitis", "Beržinytė", "Eglaitė", "Gluosnis", "Ievaitė", "Jonaitienė", "Kadagytė", "Klevinskas",
            "Liepaitis", "Petraitis", "Pušinskienė", "Šermukšnytė", "Uosytė",
        ]);
        mps.Items.Single(m => m.LastName == "Alksninis").Sitting.ShouldBeFalse();
        mps.Items.Single(m => m.LastName == "Liepaitis").Faction!.Name.ShouldBe("Regionų aljanso frakcija");
    }

    [Fact]
    public async Task The_mp_list_filters_by_faction_committee_and_name_without_diacritics()
    {
        (await GetAsync<MpListResponse>(ParliamentRoutes.Mps + "?faction=reformu-partijos-frakcija")).Items.Select(m => m.LastName)
            .ShouldBe(["Ąžuolaitis", "Beržinytė", "Klevinskas", "Petraitis"]);
        (await GetAsync<MpListResponse>(ParliamentRoutes.Mps + "?committee=biudzeto-ir-finansu-komitetas")).Total.ShouldBe(6);
        (await GetAsync<MpListResponse>(ParliamentRoutes.Mps + "?q=azuol")).Items.Single().LastName.ShouldBe("Ąžuolaitis");
        (await GetAsync<MpListResponse>(ParliamentRoutes.Mps + "?q=nera-tokio")).Total.ShouldBe(0);
    }

    [Fact]
    public async Task The_mp_list_pages_with_a_cursor()
    {
        using var browser = NewBrowser();
        var first = await browser.Client.GetFromJsonAsync<MpListResponse>(ParliamentRoutes.Mps + "?cursor=10");

        first!.Items.Select(m => m.LastName).ShouldBe(["Petraitis", "Pušinskienė", "Šermukšnytė", "Uosytė"]);
    }

    [Fact]
    public async Task A_profile_has_the_mandate_memberships_contacts_the_two_statistics_with_their_counts_and_recent_votes()
    {
        var jonas = await GetAsync<MpProfileResponse>(ParliamentRoutes.MpBySlug("jonas-petraitis"));

        jonas.Mp.ShouldBe(new MpListItem("jonas-petraitis", "Jonas", "Petraitis", "V", true, new BodyLink("reformu-partijos-frakcija", "Reformų partijos frakcija", "faction"), "Reformų partija"));
        jonas.Mandate.ShouldBe(new MandateResponse(new DateOnly(2024, 11, 14), null, "Reformų partija", "Pagal sąrašą", null, 2));
        jonas.Memberships.Select(m => (m.Body.Kind, m.Role)).ShouldBe([("faction", "Frakcijos narys"), ("committee", "Komiteto narys")]);
        jonas.Contacts.ShouldBe([new ContactResponse("El. p.", "pavyzdys.jonas.petraitis@lrs.lt")]);
        jonas.Statistics.ShouldBe(new MpStatisticsResponse(7, 7, 1m, 7, 5, 5m / 7m, 0));

        jonas.RecentVotes.Count.ShouldBe(7);
        jonas.RecentVotes[0].Vote.Id.ShouldBe(99100102);
        jonas.RecentVotes.ShouldAllBe(v => v.Choice == "for" || v.Choice == "against" || v.Choice == "abstain");
        var history = await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug("jonas-petraitis"));
        var consensus = history.Items.Single(v => v.Vote.IsConsensus);
        consensus.Choice.ShouldBeNull();
        consensus.Faction.ShouldBeNull();
        var presentation = jonas.RecentVotes.Single(v => v.Vote.Id == 99100002);
        presentation.Choice.ShouldBe("against");
        presentation.Faction.ShouldBe(new FactionSplitResponse("RPF", new BodyLink("reformu-partijos-frakcija", "Reformų partijos frakcija", "faction"), "for", 4, 1, 0, 0));
    }

    [Fact]
    public async Task A_former_mp_keeps_the_profile_and_their_votes_end_with_the_mandate()
    {
        var tadas = await GetAsync<MpProfileResponse>(ParliamentRoutes.MpBySlug("tadas-alksninis"));

        tadas.Mp.Sitting.ShouldBeFalse();
        tadas.Mandate.To.ShouldBe(new DateOnly(2026, 4, 15));
        tadas.RecentVotes.Select(v => v.Vote.Id).ShouldBe([99100002L, 99100001]);
        tadas.Statistics!.Participation.ShouldBe(2m / 3m);
    }

    [Fact]
    public async Task A_mixed_group_member_has_no_faction_and_votes_there_have_no_faction_split_or_figure()
    {
        var rasa = await GetAsync<MpProfileResponse>(ParliamentRoutes.MpBySlug("rasa-ievaite"));

        rasa.Mp.Faction.ShouldBeNull();
        rasa.Memberships.Where(m => m.Current).Select(m => (m.Body.Name, m.Body.Kind)).ShouldBe([("Mišri Seimo narių grupė", "group")]);
        rasa.Statistics.ShouldBe(new MpStatisticsResponse(7, 7, 1m, 3, 3, 1m, 0));
        rasa.RecentVotes.Single(v => v.Vote.Id == 99100005).Faction.ShouldBeNull();
        rasa.RecentVotes.Single(v => v.Vote.Id == 99100004).Faction!.Label.ShouldBe("RPF");

        (await GetAsync<VoteResponse>(ParliamentRoutes.VoteById(99100005))).Factions.Select(f => f.Label).ShouldBe(["RAF", "RPF", "PSF"]);
        (await GetAsync<MpListResponse>(ParliamentRoutes.Mps + "?faction=reformu-partijos-frakcija")).Items.ShouldNotContain(m => m.LastName == "Ievaitė");
    }

    [Fact]
    public async Task The_votes_of_an_mp_come_newest_first_with_a_cursor()
    {
        var votes = await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug("aurelija-kadagyte"));

        votes.Items.Select(v => v.Vote.Id).ShouldBe([99100102L, 99100101, 99100006, 99100005]);
        votes.NextCursor.ShouldBeNull();
    }

    [Fact]
    public async Task The_votes_of_an_mp_are_found_by_ballot_kind_day_and_bill_and_each_ballot_is_counted()
    {
        const string Slug = "jonas-petraitis";
        var route = ParliamentRoutes.MpVotesBySlug(Slug);
        var all = await GetAsync<MpVotesResponse>(route + "?limit=300");
        var c = all.Counts;

        all.Total.ShouldBe(all.Items.Count);
        c.All.ShouldBe(all.Total);
        c.For.ShouldBe(all.Items.Count(v => v.Choice == "for"));
        c.Against.ShouldBe(all.Items.Count(v => v.Choice == "against"));
        c.Abstain.ShouldBe(all.Items.Count(v => v.Choice == "abstain"));
        c.DidNotVote.ShouldBe(all.Items.Count(v => v.Choice == "did-not-vote"));
        (c.For + c.Against + c.Abstain + c.DidNotVote).ShouldBe(c.All - all.Items.Count(v => v.Choice is null), "consensus and votes without a result only under all");

        var against = await GetAsync<MpVotesResponse>(route + "?choice=against&limit=300");
        against.Items.ShouldAllBe(v => v.Choice == "against");
        against.Total.ShouldBe(c.Against);
        against.Counts.ShouldBe(c, "the counts are before the ballot is chosen");
        (await GetAsync<MpVotesResponse>(route + "?choice=did-not-vote&limit=300")).Items.Select(v => v.Vote.Id)
            .ShouldBe(all.Items.Where(v => v.Choice == "did-not-vote").Select(v => v.Vote.Id));

        var stages = await GetAsync<MpVotesResponse>(route + "?kind=stage-results&limit=300");
        stages.Items.ShouldAllBe(v => v.Vote.Kind == "stage-result" && v.Vote.Bill != null);
        stages.Items.Select(v => v.Vote.Id).ShouldBe(all.Items.Where(v => v.Vote.Kind == "stage-result" && v.Vote.Bill != null).Select(v => v.Vote.Id));
        (await GetAsync<MpVotesResponse>(route + "?kind=adoptions&limit=300")).Items.ShouldAllBe(v => v.Vote.Kind == "stage-result" && v.Vote.Stage == "adoption");

        var day = Lt2.Web.Client.Display.DayOf(all.Items[^1].Vote.HeldAt);
        var until = await GetAsync<MpVotesResponse>(route + $"?until={day:yyyy-MM-dd}&limit=300");
        until.Items.ShouldNotBeEmpty();
        until.Items.ShouldAllBe(v => Lt2.Web.Client.Display.DayOf(v.Vote.HeldAt) <= day);

        var number = all.Items.First(v => v.Vote.Bill != null).Vote.Bill!.Number;
        var found = await GetAsync<MpVotesResponse>(route + "?q=" + Uri.EscapeDataString(number) + "&limit=300");
        found.Items.ShouldNotBeEmpty();
        found.Items.ShouldContain(v => v.Vote.Bill!.Number == number);
        found.Total.ShouldBeLessThan(all.Total);

        (await GetAsync<MpVotesResponse>(route + "?kind=nera&choice=nera&until=vakar&limit=300")).Items.Select(v => v.Vote.Id)
            .ShouldBe(all.Items.Select(v => v.Vote.Id), "a value the API would not make falls back to its default");
    }

    [Fact]
    public async Task The_page_of_an_mps_votes_filters_by_one_get_form_and_the_ballots_links_without_script()
    {
        const string Slug = "jonas-petraitis";
        var all = await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug(Slug) + "?limit=300");
        using var browser = NewBrowser();

        var page = await browser.Client.GetStringAsync($"/p/{Slug}/balsavimai", TestContext.Current.CancellationToken);
        page.ShouldContain($"<form class=\"list-filters\" method=\"get\" action=\"/p/{Slug}/balsavimai\" data-enhance role=\"search\" id=\"mp-votes-search\">");
        page.ShouldContain($"<b aria-current=\"true\" id=\"mp-votes-choice-all\">Visi <span class=\"num\">{all.Counts.All}</span></b>");
        page.ShouldContain($"href=\"/p/{Slug}/balsavimai?balsas=pries\" id=\"mp-votes-choice-against\"");
        page.ShouldNotContain("id=\"mp-votes-clear\"");

        var against = await browser.Client.GetStringAsync($"/p/{Slug}/balsavimai?kas=etapai&balsas=pries", TestContext.Current.CancellationToken);
        against.ShouldContain("<input type=\"hidden\" name=\"balsas\" value=\"pries\" />");
        against.ShouldContain("<option value=\"etapai\" selected");
        against.ShouldContain($"href=\"/p/{Slug}/balsavimai\" id=\"mp-votes-clear\"");
        against.ShouldContain("<b aria-current=\"true\" id=\"mp-votes-choice-against\">");

        var none = WebUtility.HtmlDecode(await browser.Client.GetStringAsync($"/p/{Slug}/balsavimai?q=XVP-9999", TestContext.Current.CancellationToken));
        none.ShouldContain("id=\"mp-votes-none\">Nerasta nė vieno balsavimo.");
    }

    [Fact]
    public async Task The_page_of_an_mps_votes_opens_when_only_its_second_read_has_to_wait()
    {
        // The page is drawn once at its first wait: the first answer is there by then, and everything drawn from it has to be.
        await using var factory = new SecondReadWaitsFactory(Database);
        using var browser = factory.NewBrowser();

        using var response = await browser.Client.GetAsync("/p/jonas-petraitis/balsavimai", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("id=\"mp-votes-choice-all\">Visi <span");
    }

    private sealed class SecondReadWaitsFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddScoped<IParliamentApi>(provider =>
                SecondReadWaits.Wrap(provider.GetRequiredService<ServerParliamentApi>())));
        }
    }

    /// <summary>
    /// Every read is answered at once, as one already kept is, except an MP's votes read again: that one waits. The first answer
    /// about the votes says none is on a marked bill, so the page does read them again.
    /// </summary>
#pragma warning disable CA1852 // DispatchProxy makes its proxy as a subclass at run time
    private class SecondReadWaits : DispatchProxy
#pragma warning restore CA1852
    {
        private IParliamentApi _inner = null!;
        private int _votesReads;

        public static IParliamentApi Wrap(IParliamentApi inner)
        {
            var proxy = Create<IParliamentApi, SecondReadWaits>();
            ((SecondReadWaits)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var read = Task.Run(async () =>
            {
                var task = (Task)targetMethod!.Invoke(_inner, args)!;
                await task;
                return task;
            }).GetAwaiter().GetResult();
            if (read is not Task<ApiResult<MpVotesResponse>> votes)
            {
                return read;
            }

            return ++_votesReads == 1
                ? Task.FromResult(ApiResult<MpVotesResponse>.Ok(votes.Result.Value! with { BroadInterestTotal = 0 }))
                : LaterAsync(votes);
        }

        private static async Task<ApiResult<MpVotesResponse>> LaterAsync(Task<ApiResult<MpVotesResponse>> votes)
        {
            await Task.Delay(50);
            return await votes;
        }
    }

    [Fact]
    public async Task Recent_votes_exclude_missed_votes_that_the_full_history_keeps()
    {
        const string slug = "darius-liepaitis";
        var profile = await GetAsync<MpProfileResponse>(ParliamentRoutes.MpBySlug(slug));
        var history = await GetAsync<MpVotesResponse>(ParliamentRoutes.MpVotesBySlug(slug));

        history.Items.ShouldContain(v => v.Choice == "did-not-vote");
        profile.RecentVotes.ShouldNotBeEmpty();
        profile.RecentVotes.Select(v => v.Vote.Id).ShouldBe(history.Items
            .Where(v => v.Choice is "for" or "against" or "abstain").Select(v => v.Vote.Id));
    }

    [Theory]
    [InlineData("/api/v1/mps/nera-tokio")]
    [InlineData("/api/v1/mps/nera-tokio/votes")]
    [InlineData("/api/v1/factions/nera-tokios")]
    [InlineData("/api/v1/committees/nera-tokio")]
    [InlineData("/api/v1/bills/XVP-9999")]
    [InlineData("/api/v1/votes/12345")]
    public async Task Anything_unknown_is_a_404_problem_with_a_code(string url)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(url);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        (await response.Content.ReadFromJsonAsync<ApiProblem>())!.Code.ShouldBe("not-found");
    }

    [Fact]
    public async Task Factions_are_listed_with_their_current_members_and_a_faction_shows_its_recent_positions()
    {
        var factions = await GetAsync<List<BodyListItem>>(ParliamentRoutes.Factions);
        factions.Select(f => (f.Name, f.Members)).ShouldBe(
        [
            ("Pilietinės sąjungos frakcija", 3), ("Reformų partijos frakcija", 4), ("Regionų aljanso frakcija", 5),
        ]);

        var raf = await GetAsync<BodyResponse>(ParliamentRoutes.FactionBySlug("regionu-aljanso-frakcija"));
        // Owner, 2026-12-04: the head (seniūnas) first, then by name.
        raf.Members.Where(m => m.Current).Select(m => m.Mp.LastName).ShouldBe(["Gluosnis", "Eglaitė", "Kadagytė", "Liepaitis", "Šermukšnytė"]);
        raf.Members.Where(m => !m.Current).Select(m => m.Mp.LastName).ShouldBe(["Alksninis"]);
        raf.RecentVotes.Count.ShouldBe(7);
        raf.RecentVotes.Single(v => v.Vote.Id == 99100002).Split.Position.ShouldBe("free");
    }

    [Fact]
    public async Task Committees_are_listed_and_a_committee_shows_its_members_and_roles()
    {
        (await GetAsync<List<BodyListItem>>(ParliamentRoutes.Committees)).Select(c => c.Name)
            .ShouldBe(["Biudžeto ir finansų komitetas", "Socialinių reikalų ir darbo komitetas"]);

        var budget = await GetAsync<BodyResponse>(ParliamentRoutes.CommitteeBySlug("biudzeto-ir-finansu-komitetas"));
        budget.Body.Kind.ShouldBe("committee");
        budget.Members.Single(m => m.Mp.LastName == "Beržinytė").Role.ShouldBe("Komiteto pirmininkė");
        // Owner, 2026-12-04: the chair first, then the deputies, then the members by name.
        budget.Members.Where(m => m.Current).Select(m => Lt2.Parliament.Domain.BodyRoleRules.Rank(m.Role)).ShouldBeInOrder();
        budget.Members[0].Role.ShouldBe("Komiteto pirmininkė");
        budget.RecentVotes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Bills_come_latest_vote_first_and_search_by_title()
    {
        (await GetAsync<BillListResponse>(ParliamentRoutes.Bills)).Items.Select(b => b.Number).ShouldBe(["XVP-0618", "XVP-0412", "XVP-0533"]);
        (await GetAsync<BillListResponse>(ParliamentRoutes.Bills + "?q=pajamu")).Items.Single().Number.ShouldBe("XVP-0412");
    }

    /// <summary>
    /// The order is the database's: the latest vote first, bills with no vote last, ties by number as ordinal text ("-" before
    /// a digit, which a language collation would ignore), and a cursor cuts the same order.
    /// </summary>
    [Fact]
    public async Task Bills_without_a_vote_come_last_ties_go_by_number_and_the_cursor_pages_the_same_order()
    {
        const string Title = "Puslapiavimo bandymo įstatymo projektas";
        await RemovePagingBillsAsync();
        try
        {
            await Database.ExecuteAsync(
                """
                INSERT INTO parliament.bill (id, number, title)
                SELECT gen_random_uuid(), n, @title FROM unnest(ARRAY['XVP-99011', 'XVP-9901-2', 'XVP-99021', 'XVP-9902-2', 'XVP-9903']) AS n;
                INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
                SELECT v.id, (SELECT agenda_item_id FROM parliament.vote WHERE id = 99100101), (SELECT id FROM parliament.bill WHERE number = v.number),
                       v.held_at, 'Pritarti', NULL, 'StageResult', 'Presentation', false, true, 70, 30, 10, 110, 141
                FROM (VALUES (99401001, 'XVP-99021', timestamptz '2001-06-01 09:00:00+00'), (99401002, 'XVP-9902-2', timestamptz '2001-06-01 09:00:00+00'),
                             (99401003, 'XVP-9903', timestamptz '2001-05-01 09:00:00+00'), (99401004, 'XVP-9903', timestamptz '2001-06-02 09:00:00+00')) AS v(id, number, held_at);
                INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE bill_id IS NOT NULL ON CONFLICT DO NOTHING;
                """,
                ("title", Title));
            await Database.RefreshBillCardsAsync();

            var all = await GetAsync<BillListResponse>(ParliamentRoutes.Bills + "?q=puslapiavimo");
            all.Items.Select(b => (b.Number, b.LastVoteAt)).ShouldBe(
            [
                ("XVP-9903", new DateTimeOffset(2001, 6, 2, 9, 0, 0, TimeSpan.Zero)),
                ("XVP-9902-2", new DateTimeOffset(2001, 6, 1, 9, 0, 0, TimeSpan.Zero)),
                ("XVP-99021", new DateTimeOffset(2001, 6, 1, 9, 0, 0, TimeSpan.Zero)),
                ("XVP-9901-2", null),
                ("XVP-99011", null),
            ]);
            (all.Total, all.NextCursor).ShouldBe((5, null));

            var rest = await GetAsync<BillListResponse>(ParliamentRoutes.Bills + "?q=puslapiavimo&cursor=2");
            rest.Items.Select(b => b.Number).ShouldBe(["XVP-99021", "XVP-9901-2", "XVP-99011"]);
            (rest.Total, rest.NextCursor).ShouldBe((5, null));
            (await GetAsync<BillListResponse>(ParliamentRoutes.Bills + "?q=puslapiavimo&cursor=9")).Items.ShouldBeEmpty();
        }
        finally
        {
            await RemovePagingBillsAsync();
        }
    }

    private async Task RemovePagingBillsAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id BETWEEN 99401000 AND 99401999");
        await Database.DeleteBillsAsync("XVP-990%");
    }

    [Fact]
    public async Task A_bill_lists_its_votes_with_the_official_totals()
    {
        var bill = await GetAsync<BillResponse>(ParliamentRoutes.BillByNumber("XVP-0412"));

        bill.Title.ShouldBe("Gyventojų pajamų mokesčio įstatymo pataisa");
        bill.Votes.Select(v => (v.Vote.Kind, v.Vote.Stage, v.Totals.For, v.Totals.Against)).ShouldBe(
        [
            ("stage-result", "presentation", (int?)71, (int?)38),
            ("amendment", "consideration", 40, 60),
            ("stage-result", "consideration", 74, 44),
        ]);
    }

    [Fact]
    public async Task A_vote_has_its_totals_faction_positions_and_every_ballot()
    {
        var vote = await GetAsync<VoteResponse>(ParliamentRoutes.VoteById(99100002));

        vote.Summary.Totals.ShouldBe(new VoteTotalsResponse(71, 38, 14, 123, 141));
        vote.Factions.Select(f => (f.Label, f.Position)).ShouldBe([("RPF", "for"), ("PSF", "against"), ("RAF", "free")]);
        vote.Ballots.Count.ShouldBe(13);
        vote.Ballots.Single(b => b.Mp.Slug == "jonas-petraitis").ShouldBe(new BallotResponse(new MpLink("jonas-petraitis", "Jonas", "Petraitis"), "RPF", "against"));
        vote.AgendaItemTitle.ShouldBe("Gyventojų pajamų mokesčio įstatymo pataisa");
    }

    [Fact]
    public async Task A_consensus_vote_has_no_numbers_and_the_official_mismatch_note_comes_with_its_result()
    {
        var consensus = await GetAsync<VoteResponse>(ParliamentRoutes.VoteById(99100003));
        consensus.Summary.Vote.IsConsensus.ShouldBeTrue();
        consensus.Summary.Totals.ShouldBe(new VoteTotalsResponse(null, null, null, null, null));
        consensus.Ballots.ShouldBeEmpty();
        consensus.Factions.ShouldBeEmpty();

        (await GetAsync<VoteResponse>(ParliamentRoutes.VoteById(99100004))).Summary.OfficialNote.ShouldNotBeNull().ShouldContain("neatitinka protokole");
    }

    [Fact]
    public async Task The_imports_say_when_the_open_data_was_last_imported_and_that_it_is_invented()
    {
        // A fresh host: the answer is cached for a minute, and the shared one may have asked before the seed.
        await using var fresh = new Lt2Factory(Database);
        using var browser = fresh.NewBrowser();
        var imports = (await browser.Client.GetFromJsonAsync<ImportsResponse>(ParliamentRoutes.Imports))!;

        imports.ParliamentDataInvented.ShouldBeTrue();
        var seimas = imports.Sources.Single();
        seimas.Source.ShouldBe("seimas-open-data");
        seimas.LastSuccessAt.ShouldNotBeNull();
        seimas.LastRunStatus.ShouldBe("succeeded");
    }

    [Fact]
    public async Task The_import_log_lists_a_days_runs_with_what_each_brought_from_the_open_data()
    {
        var imports = await GetAsync<ImportsResponse>(ParliamentRoutes.Imports);
        var day = Lt2.Web.Client.Display.DayOf(imports.Sources.Single().LastRunAt!.Value);

        var log = await GetAsync<ImportLogResponse>(ParliamentRoutes.ImportLogOf(day));

        log.Day.ShouldBe(day);
        log.Runs.ShouldNotBeEmpty();
        log.Runs.Select(r => r.StartedAt).ShouldBeInOrder(SortDirection.Descending);
        var brought = log.Runs.SelectMany(r => r.Brought).ToList();
        brought.Where(c => c.Kind == "bill-added").SelectMany(c => c.Items).ShouldContain(i => i.Bill!.Number == "XVP-0412");
        var vote = brought.Where(c => c.Kind == "vote-added").SelectMany(c => c.Items).Single(i => i.Vote!.Id == 99100002).Vote!;
        vote.Bill!.Number.ShouldBe("XVP-0412");
        brought.Where(c => c.Kind == "agenda-added").SelectMany(c => c.Items).ShouldAllBe(i => i.Sitting != null && i.Count > 0);

        (await GetAsync<ImportLogResponse>(ParliamentRoutes.ImportLogOf(new DateOnly(2001, 1, 1)))).Runs.ShouldBeEmpty();

        // Design 7.2: a description a moderator wrote today is among today's entries, with its source and never who.
        using var moderator = await ModeratorAsync();
        using var member = NewBrowser();
        await Database.PrepareBillAsync(member, moderator.Browser, AppealSteps.ThirdBill, side: null);
        var today = await GetAsync<ImportLogResponse>(ParliamentRoutes.ImportLog);
        var written = today.Entries.Where(e => e.Bill?.Number == AppealSteps.ThirdBill).ToList();
        written.ShouldNotBeEmpty();
        written.ShouldAllBe(e => e.Kind == "description-written" || e.Kind == "description-changed");
        written.ShouldAllBe(e => e.Source != null);
        using var browser = NewBrowser();
        (await browser.Client.GetAsync(ParliamentRoutes.ImportLog + "?day=vakar")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Public_answers_carry_an_etag_and_a_matching_if_none_match_gets_304()
    {
        using var browser = NewBrowser();
        using var first = await browser.Client.GetAsync(ParliamentRoutes.MpBySlug("ona-jonaitiene"));
        var etag = first.Headers.ETag.ShouldNotBeNull();
        first.Headers.CacheControl!.Public.ShouldBeTrue();

        using var again = new HttpRequestMessage(HttpMethod.Get, ParliamentRoutes.MpBySlug("ona-jonaitiene"));
        again.Headers.IfNoneMatch.Add(etag);
        using var second = await browser.Client.SendAsync(again);

        second.StatusCode.ShouldBe(HttpStatusCode.NotModified);
    }

    [Fact]
    public async Task The_openapi_document_lists_every_parliament_operation()
    {
        using var browser = NewBrowser();
        var document = await browser.Client.GetStringAsync("/openapi/v1.json");

        foreach (var path in new[] { "/api/v1/terms/current", "/api/v1/mps", "/api/v1/mps/{slug}", "/api/v1/mps/{slug}/votes", "/api/v1/factions", "/api/v1/factions/{slug}",
            "/api/v1/committees", "/api/v1/committees/{slug}", "/api/v1/bills", "/api/v1/bills/{number}", "/api/v1/votes", "/api/v1/votes/{id}", "/api/v1/meta/imports", "/api/v1/meta/imports/log" })
        {
            document.ShouldContain($"\"{path}\"", customMessage: path);
        }
    }
}
