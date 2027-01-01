using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.29: "Kas pasakyta posėdyje" on a vote's page. The import keeps who spoke on the vote's agenda item (one card per
/// person); a card stands in "Už" or "Prieš" by the motive the moderator records from the stenogram, otherwise by an MP's
/// ballot, a presenter above both, otherwise in "Kiti kalbėtojai". A moderator (or an AI agent in a moderator's session) saves every speaker's
/// summary at once and removes them, audited without the text; the debates without summaries are "Kalbos be santraukų".
/// </summary>
public sealed class DebateTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    /// <summary>XVP-0412's stage-result vote of sitting 99001001; its item 99010002 has the synthetic speeches.</summary>
    private const long Vote = 99100002;

    private const long Item = 99010002;
    private const long Sitting = 99001001;
    private const string Expert = "name:Laura Žukienė";
    private const string Azuolaitis = "mp:99000002";
    private const string Pusinskiene = "mp:99000008";
    private const string Petraitis = "mp:99000001";
    private const string Stenogram = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/bandymas";

    public async ValueTask InitializeAsync() => await ForgetAsync();

    public async ValueTask DisposeAsync() => await ForgetAsync();

    [Fact]
    public async Task A_votes_page_lists_each_speaker_once_in_the_column_of_their_ballot_until_a_motive_is_recorded()
    {
        using var visitor = NewBrowser();
        var debate = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull();

        debate.Speakers.Select(s => (s.Key, s.Column, s.Basis, s.Choice, s.Speeches)).ShouldBe(
        [
            (Expert, "presenter", "role", null, 2),
            (Azuolaitis, "for", "ballot", "for", 2),
            (Pusinskiene, "other", "ballot", "abstain", 1),
            (Petraitis, "against", "ballot", "against", 1),
        ]);
        debate.Speakers[0].Role.ShouldBe("Finansų viceministrė");
        debate.Speakers[0].Mp.ShouldBeNull();
        debate.Speakers[1].Mp.ShouldNotBeNull().LastName.ShouldBe("Ąžuolaitis");
        debate.Speakers[1].FactionLabel.ShouldNotBeNull();
        debate.Source.ShouldBeNull();
        debate.Speakers.ShouldAllBe(s => s.Text == null && s.Motive == null);
        debate.From.ShouldBe(new DateTimeOffset(2026, 3, 17, 8, 30, 5, TimeSpan.Zero));
        debate.To.ShouldBe(new DateTimeOffset(2026, 3, 17, 8, 41, 0, TimeSpan.Zero));

        var page = await PageAsync(visitor, $"/seimas/balsavimai/{Vote}");
        page.ShouldContain("Kas pasakyta posėdyje");
        page.ShouldContain("kalbėjo 4");
        page.ShouldContain("id=\"debate-none\"");
        page.ShouldNotContain("id=\"debate-details\"", customMessage: "names alone are short and stay in view");
        page.ShouldContain("Kiti kalbėtojai");
        page.ShouldContain("Balsavo už");
        page.ShouldContain("Susilaikė");
        page.ShouldNotContain("id=\"debate-edit\"");
        Section(page, "debate-for").ShouldContain("Marius Ąžuolaitis");
        Section(page, "debate-against").ShouldContain("Jonas Petraitis");
        Section(page, "debate-other").ShouldContain("Asta Pušinskienė");

        // Owner, 2026-12-29: who presented the item goes first.
        Section(page, "debate-presenter").ShouldContain("Laura Žukienė");
        string[] order = ["id=\"debate-presenter\"", "id=\"debate-for\"", "id=\"debate-against\"", "id=\"debate-other\""];
        order.Select(m => page.IndexOf(m, StringComparison.Ordinal)).ShouldBeInOrder();

        // A vote whose item nobody spoke on has no part.
        (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(99100001))).Debate.ShouldBeNull();
        (await PageAsync(visitor, "/seimas/balsavimai/99100001")).ShouldNotContain("id=\"debate\"");
    }

    [Fact]
    public async Task An_agents_summaries_are_labelled_ai_a_moderators_correction_ai_draft_and_removing_them_clears_the_part()
    {
        using var moderator = await ModeratorAsync();
        using var visitor = NewBrowser();
        var since = await Database.ScalarAsync<DateTime>("SELECT clock_timestamp()");
        var route = ParliamentRoutes.VoteDebateOf(Vote);

        var state = await GetAsync<DebateModerationResponse>(moderator.Browser, route);
        state.SittingPageUrl.ShouldBe("https://www.lrs.lt/sip/portal.show?p_r=35727&p_k=1&p_a=sale_fakt_pos&p_fakt_pos_id=99001001");
        state.Debate.Speakers.Count.ShouldBe(4);

        var request = new DebateSaveRequest
        {
            StenogramUrl = "  " + Stenogram + " ",
            WrittenByAi = true,
            Speakers =
            [
                new DebateSpeakerSave { Key = Expert, Text = "  Pristatė pataisą: neapmokestinamas dydis didinamas. " },
                new DebateSpeakerSave { Key = Azuolaitis, Text = "Klausė, kiek tai kainuos biudžetui." },
                new DebateSpeakerSave { Key = Petraitis, Motive = DebateMotives.Against, Text = "Sakė, kad pataisa naudinga ne visiems." },
                new DebateSpeakerSave { Key = Pusinskiene, Motive = DebateMotives.For },
            ],
        };
        using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, route, request))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
        }

        var debate = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull();
        debate.Source.ShouldBe(DescriptionSources.Ai);
        debate.StenogramUrl.ShouldBe(Stenogram, "stored trimmed");
        debate.WrittenAt.ShouldNotBeNull();
        debate.Speakers.Select(s => (s.Key, s.Column, s.Basis, s.Motive, s.Text)).ShouldBe(
        [
            (Expert, "presenter", "role", null, "Pristatė pataisą: neapmokestinamas dydis didinamas."),
            (Azuolaitis, "for", "ballot", null, "Klausė, kiek tai kainuos biudžetui."),
            (Pusinskiene, "for", "motive", "for", null),
            (Petraitis, "against", "motive", "against", "Sakė, kad pataisa naudinga ne visiems."),
        ], "the motive moves an abstaining MP into its column");

        var page = await PageAsync(visitor, $"/seimas/balsavimai/{Vote}");
        page.ShouldContain("<details class=\"props\" id=\"debate-details\" data-opened-by-link>", customMessage: "on a phone the summaries are closed until asked for (owner, 2026-12-30)");
        page.ShouldContain("Sukurta DI · žmonių neperžiūrėta");
        page.ShouldContain($"href=\"{Stenogram}\"");
        page.ShouldContain("Motyvai prieš");
        page.ShouldContain("Motyvai už");
        page.ShouldContain("id=\"debate-report\"");
        page.ShouldNotContain("id=\"debate-none\"");
        Section(page, "debate-for").ShouldContain("Klausė, kiek tai kainuos biudžetui.");
        Section(page, "debate-for").ShouldContain("Asta Pušinskienė");

        // A person's save over the agent's text.
        using (var corrected = await moderator.Browser.SendAsync(HttpMethod.Put, route, request with
        {
            WrittenByAi = false,
            Speakers = [new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." }],
        }))
        {
            corrected.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        debate = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull();
        debate.Source.ShouldBe(DescriptionSources.AiDraft);
        debate.Speakers.Count(s => s.Text is not null).ShouldBe(1, "a save replaces every summary");
        debate.Speakers.Single(s => s.Key == Petraitis).Basis.ShouldBe("ballot", "the motive went with the summaries");
        (await PageAsync(visitor, $"/seimas/balsavimai/{Vote}")).ShouldContain("Sukurta DI · taisė žmonės");

        using (var removed = await moderator.Browser.SendAsync(HttpMethod.Delete, route))
        {
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        debate = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull("the speakers stay");
        debate.Source.ShouldBeNull();
        debate.Speakers.ShouldAllBe(s => s.Text == null && s.Motive == null);
        using (var again = await moderator.Browser.SendAsync(HttpMethod.Delete, route))
        {
            await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "debate.no-summaries");
        }

        var audited = await Database.ScalarAsync<string>(
            "SELECT string_agg(action || ' ' || (details->>'source') || ' ' || (details->>'agendaItem'), ' | ' ORDER BY occurred_at) FROM audit.event WHERE target = @t AND occurred_at >= @since",
            ("t", $"vote:{Vote}"), ("since", since));
        audited.ShouldBe($"debate.summary.written ai {Item} | debate.summary.written ai-draft {Item} | debate.summary.removed ai-draft {Item}");
        (await Database.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE target = @t AND occurred_at >= @since AND (details::text LIKE '%Pristatė%' OR details::text LIKE '%e-seimas%')",
            ("t", $"vote:{Vote}"), ("since", since))).ShouldBe(0, "the audit never carries a text");
    }

    [Fact]
    public async Task An_answer_stands_under_the_question_with_who_gave_it_and_the_answerers_card_says_so()
    {
        using var moderator = await ModeratorAsync();
        using var visitor = NewBrowser();
        var route = ParliamentRoutes.VoteDebateOf(Vote);
        var request = new DebateSaveRequest
        {
            WrittenByAi = true,
            Speakers =
            [
                new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." },
                new DebateSpeakerSave { Key = Azuolaitis, Text = "Klausė, kada pataisa įsigalios.", RepliedBy = Expert, Reply = " Atsakė, kad planuojama nuo sausio 1 d. " },
                new DebateSpeakerSave { Key = Petraitis, Text = "Klausė komiteto nuomonės.", RepliedBy = "name:R. Mockutė", Reply = "Atsakė, kad komitetas pritarė." },
            ],
        };
        using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, route, request))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
        }

        var debate = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull();
        debate.Speakers.Select(s => (s.Key, s.Reply)).ShouldBe(
        [
            (Expert, null),
            (Azuolaitis, new DebateReplyResponse(Expert, null, "Laura Žukienė", "Finansų viceministrė", null, "Atsakė, kad planuojama nuo sausio 1 d.")),
            (Pusinskiene, null),
            (Petraitis, new DebateReplyResponse("name:R. Mockutė", null, "R. Mockutė", null, null, "Atsakė, kad komitetas pritarė.")),
        ]);

        var page = await PageAsync(visitor, $"/seimas/balsavimai/{Vote}");
        var asker = Section(page, "debate-for");
        asker.IndexOf("Atsakė, kad planuojama nuo sausio 1 d.", StringComparison.Ordinal)
            .ShouldBeGreaterThan(asker.IndexOf("Klausė, kada pataisa įsigalios.", StringComparison.Ordinal), "the answer follows its question");
        asker.ShouldContain("Laura Žukienė");
        Section(page, "debate-against").ShouldContain("R. Mockutė");
        Section(page, "debate-presenter").ShouldContain("Atsakymai į klausimus rodomi po klausimais.");
        asker.ShouldNotContain("Atsakymai į klausimus rodomi po klausimais.");

        foreach (var (reply, why) in new[]
        {
            (request.Speakers[1] with { RepliedBy = "mp:99000099" }, "an MP who did not speak"),
            (request.Speakers[1] with { RepliedBy = Azuolaitis }, "the one who asked"),
        })
        {
            using var refused = await moderator.Browser.SendAsync(HttpMethod.Put, route, request with { Speakers = [reply] });
            await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "debate.reply-invalid");
        }

        using (var nobody = await moderator.Browser.SendAsync(HttpMethod.Put, route, request with { Speakers = [request.Speakers[1] with { RepliedBy = null }] }))
        {
            nobody.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await nobody.ProblemAsync()).GetProperty("errors").TryGetProperty("speakers", out _).ShouldBeTrue();
        }

        (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate!.Speakers.Count(s => s.Reply is not null).ShouldBe(2, "refusals write nothing");
    }

    [Fact]
    public async Task A_side_nobody_spoke_on_is_left_out_and_a_presenters_post_carries_no_sides_mark()
    {
        using var moderator = await ModeratorAsync();
        using var visitor = NewBrowser();
        using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(Vote), new DebateSaveRequest
        {
            Speakers =
            [
                new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." },
                new DebateSpeakerSave { Key = Petraitis, Motive = DebateMotives.For, Text = "Sakė, kad pataisa reikalinga." },
            ],
        }))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Owner, 2026-12-23: under an empty "Prieš" the presenter read as being against.
        var page = await PageAsync(visitor, $"/seimas/balsavimai/{Vote}");
        page.ShouldNotContain("id=\"debate-against\"");
        Section(page, "debate-for").ShouldContain("Jonas Petraitis");
        var presenter = Section(page, "debate-presenter");
        presenter.ShouldContain("Laura Žukienė");
        presenter.ShouldContain("Finansų viceministrė");
        presenter.ShouldNotContain("choice--remarks");
    }

    [Fact]
    public async Task An_mp_the_data_lists_by_name_as_a_presenter_has_the_profile_the_faction_and_the_post()
    {
        const string presenter = "name:Ona Jonaitienė";
        var membership = Guid.NewGuid();
        Task ListAsAsync(string name, string? role) => Database.ExecuteAsync(
            "UPDATE parliament.speech SET speaker_name = @n, speaker_role = @r WHERE id IN (99200001, 99200003)", ("n", name), ("r", (object?)role ?? DBNull.Value));
        using var moderator = await ModeratorAsync();
        using var visitor = NewBrowser();
        try
        {
            await ListAsAsync("Ona Jonaitienė", ", , Lietuvos Respublikos Seimas");
            await Database.ExecuteAsync(
                """
                INSERT INTO parliament.membership (id, person_id, body_id, role, "from", "to")
                SELECT @id, p.id, (SELECT id FROM parliament.body LIMIT 1), 'Seimo Pirmininko pavaduotoja', '2025-09-11', NULL
                FROM parliament.person p WHERE p.seimas_person_id = 99000005
                """,
                ("id", membership));
            using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(Vote), new DebateSaveRequest
            {
                Speakers =
                [
                    new DebateSpeakerSave { Key = presenter, Text = "Pristatė pataisą." },
                    new DebateSpeakerSave { Key = Azuolaitis, Text = "Klausė, kada pataisa įsigalios.", RepliedBy = presenter, Reply = "Atsakė, kad sausį." },
                    new DebateSpeakerSave { Key = Petraitis, Text = "Klausė komiteto nuomonės.", RepliedBy = "name:Eglė Beržinytė", Reply = "Atsakė, kad komitetas pritarė." },
                ],
            }))
            {
                saved.StatusCode.ShouldBe(HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync());
            }

            var vote = await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote));
            var speakers = vote.Debate.ShouldNotBeNull().Speakers;
            var faction = vote.Ballots.Single(b => b.Mp.LastName == "Jonaitienė").FactionLabel.ShouldNotBeNull();
            var card = speakers[0];
            (card.Key, card.Column, card.Basis, card.Choice, card.Role, card.FactionLabel, card.Mp?.LastName)
                .ShouldBe((presenter, "presenter", "role", null, "Seimo Pirmininko pavaduotoja", faction, "Jonaitienė"));
            var reply = speakers.Single(s => s.Key == Azuolaitis).Reply.ShouldNotBeNull();
            (reply.Role, reply.FactionLabel, reply.Mp).ShouldBe((card.Role, faction, card.Mp));
            var unlisted = speakers.Single(s => s.Key == Petraitis).Reply.ShouldNotBeNull("someone the data leaves out, named from the stenogram");
            (unlisted.Role, unlisted.Mp?.LastName).ShouldBe((null, "Beržinytė"));
            unlisted.FactionLabel.ShouldBe(vote.Ballots.Single(b => b.Mp.LastName == "Beržinytė").FactionLabel);

            var page = await PageAsync(visitor, $"/seimas/balsavimai/{Vote}");
            var section = Section(page, "debate-presenter");
            section.ShouldContain("Seimo Pirmininko pavaduotoja");
            section.ShouldContain($"href=\"/p/{card.Mp!.Slug}\"");
            section.ShouldContain(faction);
            Section(page, "debate-for").ShouldContain("Atsakė · Seimo Pirmininko pavaduotoja");

            // Someone who became an MP only later is not that day's MP.
            await ListAsAsync("Aurelija Kadagytė", null);
            var later = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull().Speakers[0];
            (later.Name, later.Mp, later.FactionLabel, later.Role).ShouldBe(("Aurelija Kadagytė", null, null, null));
        }
        finally
        {
            await ListAsAsync("Laura Žukienė", "Finansų viceministrė");
            await Database.ExecuteAsync("DELETE FROM parliament.membership WHERE id = @id", ("id", membership));
        }
    }

    [Fact]
    public async Task A_debate_stands_on_its_items_stage_result_and_the_items_other_votes_link_to_it()
    {
        const long dateVote = 99100092;
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result)
            SELECT @id, agenda_item_id, bill_id, held_at + interval '1 minute', 'Pritarta bendru sutarimu – pasiūlymui paskirti šio projekto svarstymo datą', 'x', 'Amendment', 'Presentation', true, false
            FROM parliament.vote WHERE id = @v
            """,
            ("id", dateVote), ("v", Vote));
        try
        {
            using var visitor = NewBrowser();
            var date = await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(dateVote));
            date.Debate.ShouldBeNull("what was said is not about the date");
            date.DebateVote.ShouldNotBeNull().Id.ShouldBe(Vote);
            var result = await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote));
            result.Debate.ShouldNotBeNull().Speakers.Count.ShouldBe(4);
            result.DebateVote.ShouldBeNull();

            var page = await PageAsync(visitor, $"/seimas/balsavimai/{dateVote}");
            page.ShouldContain("id=\"debate-elsewhere\"");
            page.ShouldContain($"href=\"/seimas/balsavimai/{Vote}#debate\"");
            page.ShouldContain("Pritarti projektui po pateikimo, 10:41");
            page.ShouldNotContain("id=\"debate\"");
            page.ShouldNotContain("Laura Žukienė");
            (await PageAsync(visitor, $"/seimas/balsavimai/{Vote}")).ShouldNotContain("id=\"debate-whole-item\"");

            // Without a stage result the latest vote carries it, and says what the speeches were about.
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @id", ("id", dateVote));
            await Database.ExecuteAsync("UPDATE parliament.vote SET kind = 'Amendment' WHERE id = @v", ("v", Vote));
            var only = (await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate.ShouldNotBeNull();
            only.Speakers.ShouldAllBe(s => (s.Column == "presenter" || s.Column == "other") && s.Choice == null, "a ballot on a proposal is no side on the item");
            (await PageAsync(visitor, $"/seimas/balsavimai/{Vote}")).ShouldContain("id=\"debate-whole-item\"");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @id", ("id", dateVote));
            await Database.ExecuteAsync("UPDATE parliament.vote SET kind = 'StageResult' WHERE id = @v", ("v", Vote));
        }
    }

    [Fact]
    public async Task A_save_names_only_the_debates_speakers_writes_at_least_one_summary_and_links_the_stenogram_on_lrs_lt()
    {
        using var moderator = await ModeratorAsync();
        var route = ParliamentRoutes.VoteDebateOf(Vote);
        var one = new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." };

        using (var stranger = await moderator.Browser.SendAsync(HttpMethod.Put, route, new DebateSaveRequest { Speakers = [one, new DebateSpeakerSave { Key = "mp:99000099", Text = "Nekalbėjo." }] }))
        {
            await stranger.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "debate.speaker-unknown");
        }

        using (var badUrl = await moderator.Browser.SendAsync(HttpMethod.Put, route, new DebateSaveRequest { StenogramUrl = "https://lrs.lt.evil.example/", Speakers = [one] }))
        {
            badUrl.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await badUrl.ProblemAsync()).GetProperty("errors").TryGetProperty("stenogramUrl", out _).ShouldBeTrue();
        }

        using (var empty = await moderator.Browser.SendAsync(HttpMethod.Put, route, new DebateSaveRequest { Speakers = [one with { Text = " " }] }))
        {
            empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await empty.ProblemAsync()).GetProperty("errors").TryGetProperty("speakers", out _).ShouldBeTrue();
        }

        using (var tooLong = await moderator.Browser.SendAsync(HttpMethod.Put, route, new DebateSaveRequest { Speakers = [one with { Text = new string('a', 601) }] }))
        {
            tooLong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var missing = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(99999999), new DebateSaveRequest { Speakers = [one] }))
        {
            await missing.ShouldBeProblemAsync(HttpStatusCode.NotFound, "vote.not-found");
        }

        using (var nobodySpoke = await moderator.Browser.Client.GetAsync(ParliamentRoutes.VoteDebateOf(99100001)))
        {
            await nobodySpoke.ShouldBeProblemAsync(HttpStatusCode.NotFound, "debate.none");
        }

        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0, "refusals write nothing");
    }

    [Fact]
    public async Task Only_a_moderator_reads_and_writes_the_summaries_and_sees_the_part_on_the_page()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var route = ParliamentRoutes.VoteDebateOf(Vote);
        var request = new DebateSaveRequest { Speakers = [new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." }] };

        foreach (var (who, browser) in new[] { ("member", member), ("visitor", NewBrowser()) })
        {
            using (browser == member ? null : browser)
            {
                using var read = await browser.Client.GetAsync(route);
                read.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
                using var put = await browser.SendAsync(HttpMethod.Put, route, request);
                put.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
                using var delete = await browser.SendAsync(HttpMethod.Delete, route);
                delete.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
                using var queue = await browser.Client.GetAsync(ParliamentRoutes.Debates);
                queue.StatusCode.ShouldBeOneOf([HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized], who);
            }
        }

        (await PageAsync(member, $"/seimas/balsavimai/{Vote}")).ShouldNotContain("id=\"debate-edit\"");
        using var moderator = await ModeratorAsync();
        var staffPage = await PageAsync(moderator.Browser, $"/seimas/balsavimai/{Vote}");
        staffPage.ShouldContain("id=\"debate-edit\"");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0);
    }

    [Fact]
    public async Task Kalbos_be_santrauku_lists_the_last_30_days_debates_without_summaries_and_the_tab_counts_them()
    {
        using var moderator = await ModeratorAsync();
        var original = await Database.ScalarAsync<DateTime>("SELECT starts_at FROM parliament.sitting WHERE id = @s", ("s", Sitting));
        try
        {
            (await GetAsync<DebateQueueResponse>(moderator.Browser, ParliamentRoutes.Debates)).Items.ShouldNotContain(i => i.VoteId == Vote, "the sitting is older than 30 days");

            await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '2 days' WHERE id = @s", ("s", Sitting));
            var queue = await GetAsync<DebateQueueResponse>(moderator.Browser, ParliamentRoutes.Debates);
            var row = queue.Items.Single(i => i.VoteId == Vote);
            row.Speakers.ShouldBe(4);
            row.BillNumber.ShouldBe("XVP-0412");
            var counted = (await moderator.Browser.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).Debates;
            counted.ShouldBe(queue.Items.Count);

            using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(Vote),
                new DebateSaveRequest { WrittenByAi = true, Speakers = [new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." }] }))
            {
                saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            (await GetAsync<DebateQueueResponse>(moderator.Browser, ParliamentRoutes.Debates)).Items.ShouldNotContain(i => i.VoteId == Vote, "it has summaries");
            (await moderator.Browser.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).Debates.ShouldBe(counted - 1);
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = @at WHERE id = @s", ("at", original), ("s", Sitting));
        }
    }

    /// <summary>
    /// Design 8.29.5 (owner, 2026-12-27): the bill's page says how much was said about it and has the debates themselves only at the
    /// address that asks for them, the latest first, each under the vote it stands on.
    /// </summary>
    [Fact]
    public async Task A_bills_page_says_how_much_was_said_and_brings_the_debates_only_when_asked()
    {
        const string bill = "XVP-0412";
        const long later = 99403201;
        using var visitor = NewBrowser();
        (await GetAsync<BillResponse>(visitor, ParliamentRoutes.BillByNumber(bill))).Debates.ShouldBeNull("nobody's words are summarised yet");
        (await GetAsync<BillDebatesResponse>(visitor, ParliamentRoutes.BillDebatesByNumber(bill))).Items.ShouldBeEmpty();
        (await PageAsync(visitor, $"/seimas/{bill}?kalbos=visos")).ShouldNotContain("id=\"debates\"");
        using (var unknown = await visitor.Client.GetAsync(ParliamentRoutes.BillDebatesByNumber("XVP-9869")))
        {
            unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using (var moderator = await ModeratorAsync())
        using (var saved = await moderator.Browser.SendAsync(HttpMethod.Put, ParliamentRoutes.VoteDebateOf(Vote), new DebateSaveRequest
        {
            StenogramUrl = Stenogram, WrittenByAi = true,
            Speakers = [new DebateSpeakerSave { Key = Expert, Text = "Pristatė pataisą." }, new DebateSpeakerSave { Key = Petraitis, Text = "Klausė, kiek tai kainuos." }],
        }))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // A later stage, with a vote on a date after its result: the debate stands on the result.
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT @id, sitting_id, bill_id, '9', title, 'Svarstymas', NULL, false FROM parliament.agenda_item WHERE id = @item;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
            SELECT @id, @id, bill_id, held_at + interval '9 days', 'Pritarta – dėl pritarimo po svarstymo', 'x', 'StageResult', 'Consideration', false, true, 71, 20, 10, 101, 141 FROM parliament.vote WHERE id = @v;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result)
            SELECT @id + 1, @id, bill_id, held_at + interval '1 minute', 'Pritarta bendru sutarimu – pasiūlymui paskirti datą', 'x', 'Amendment', 'Consideration', true, false FROM parliament.vote WHERE id = @id;
            INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE agenda_item_id = @id;
            INSERT INTO parliament.speech SELECT (jsonb_populate_record(s, jsonb_build_object('id', @id, 'agenda_item_id', @id))).*
            FROM parliament.speech s WHERE agenda_item_id = @item AND seimas_person_id = 99000001;
            INSERT INTO parliament.debate (agenda_item_id, stenogram_url, source, written_at) VALUES (@id, NULL, 'moderator', now());
            INSERT INTO parliament.debate_speaker (agenda_item_id, speaker_key, text, motive) VALUES (@id, @who, 'Sakė, kad pataisa naudinga ne visiems.', 'against');
            """,
            ("id", later), ("item", Item), ("v", Vote), ("who", Petraitis));
        try
        {
            var said = (await GetAsync<BillDebatesResponse>(visitor, ParliamentRoutes.BillDebatesByNumber(bill))).Items;
            said.Select(d => (d.Vote.Id, d.Vote.Stage, d.Name, d.Totals.For, d.Debate.Source, d.Debate.Speakers.Count)).ShouldBe(
            [
                (later, "consideration", "Pritarta – dėl pritarimo po svarstymo", 71, "moderator", 1),
                (Vote, "presentation", said[1].Vote.Wording, said[1].Totals.For, "ai", 4),
            ], "the latest first, each once");
            said[1].Debate.ShouldBeEquivalentTo((await GetAsync<VoteResponse>(visitor, ParliamentRoutes.VoteById(Vote))).Debate, "as on the vote's own page");
            var summary = (await GetAsync<BillResponse>(visitor, ParliamentRoutes.BillByNumber(bill))).Debates.ShouldNotBeNull();
            (summary.Debates, summary.Summaries, summary.LatestStage, summary.LatestAt).ShouldBe((2, 3, "consideration", said[0].Vote.HeldAt));

            var closed = await PageAsync(visitor, $"/seimas/{bill}");
            closed.ShouldContain("Balsavimai su kalbomis: 2 · kalbų santraukos: 3");
            closed.ShouldContain($"href=\"/seimas/{bill}?kalbos=visos#debates\"");
            closed.ShouldNotContain("Klausė, kiek tai kainuos.", Case.Sensitive, "not in the page until asked for");
            closed.ShouldNotContain("id=\"debates-details\"");

            var opened = await PageAsync(visitor, $"/seimas/{bill}?kalbos=visos");
            opened.ShouldContain("<details class=\"props\" id=\"debates-details\" open");
            opened.IndexOf("Sakė, kad pataisa naudinga ne visiems.", StringComparison.Ordinal).ShouldBeInRange(1, opened.IndexOf("Klausė, kiek tai kainuos.", StringComparison.Ordinal));
            opened.ShouldContain($"href=\"/seimas/balsavimai/{later}#debate\"");
            opened.ShouldNotContain("id=\"debates-show\"");
        }
        finally
        {
            await Database.ExecuteAsync(
                """
                DELETE FROM parliament.debate_speaker WHERE agenda_item_id = @id; DELETE FROM parliament.debate WHERE agenda_item_id = @id;
                DELETE FROM parliament.speech WHERE agenda_item_id = @id; DELETE FROM parliament.vote_bill WHERE vote_id IN (@id, @id + 1);
                DELETE FROM parliament.vote WHERE agenda_item_id = @id; DELETE FROM parliament.agenda_item WHERE id = @id;
                """, ("id", later));
        }
    }

    /// <summary>A column of the debate: from its element to the next column, the report link or the section's end.</summary>
    private static string Section(string page, string id)
    {
        var start = page.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, id);
        var next = new[] { "id=\"debate-presenter\"", "id=\"debate-for\"", "id=\"debate-against\"", "id=\"debate-other\"", "id=\"debate-report\"", "</section>" }
            .Select(m => page.IndexOf(m, start + id.Length + 5, StringComparison.Ordinal))
            .Where(i => i > 0)
            .DefaultIfEmpty(page.Length)
            .Min();
        return page[start..next];
    }

    private static async Task<T> GetAsync<T>(TestBrowser browser, string url)
    {
        using var response = await browser.Client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{url}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> PageAsync(TestBrowser browser, string path)
    {
        using var response = await browser.Client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>The debate as the import left it: speeches, no summaries.</summary>
    private Task ForgetAsync() => Database.ExecuteAsync(
        "DELETE FROM parliament.debate_speaker WHERE agenda_item_id = @i; DELETE FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item));
}
