using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.33 (owner, 2026-12-22, 2026-12-23) over HTTP: members support proposals to bills, whatever they ask for the whole bill;
/// only counts are public, and how many of one side support a proposal only from <c>Proposals:SideMinimum</c>; the support goes
/// with the consent and the account; moderators write the descriptions; the list of every bill's proposals; and the lines in the
/// summaries to MPs. Each test invents a bill with three described proposals and one without a description.
/// </summary>
public sealed class ProposalSupportTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9871";
    private const string Other = "XVP-9872";
    private const string Family = "Mažesnis tarifas parduodant šeimos verslą";
    private const string Later = "Pataisa įsigaliotų metais vėliau";

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-00000000960{n}");

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), @bill, 'Bandomoji pataisa su palaikomais pasiūlymais'), (gen_random_uuid(), @other, 'Kita bandomoji pataisa');
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-00000000960' || n)::uuid, (SELECT id FROM parliament.bill WHERE number = CASE WHEN n = 5 THEN @other ELSE @bill END),
                   @bill, date '2026-11-01' + n, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/palaikomas' || n, false, 'Pavyzdinė asociacija'
            FROM generate_series(1, 5) AS n;
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            SELECT ('00000000-0000-4000-8000-00000000960' || n)::uuid, (ARRAY[@family, @later, 'Didesnė riba', NULL, 'Kitas tarifas'])[n], 'Kas keistųsi ' || n || '.', 'ai', now(), now()
            FROM unnest(ARRAY[1, 2, 3, 5]) AS n;
            """,
            ("bill", Bill), ("other", Other), ("family", Family), ("later", Later));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.FreeBillAsync(Bill);
        await Database.FreeBillAsync(Other);
        await Database.DeleteBillsAsync("XVP-987%");
    }

    private static Task<HttpResponseMessage> SupportAsync(TestBrowser browser, int n, string bill = Bill) =>
        browser.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(bill, Id(n)));

    private static Task<HttpResponseMessage> WithdrawAsync(TestBrowser browser, int n) =>
        browser.SendAsync(HttpMethod.Delete, ParliamentRoutes.ProposalSupportOf(Bill, Id(n)));

    private static async Task<ProposalSupportResponse> CountsAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProposalSupportResponse>();
    }

    private static Task<BillProposalsResponse> OfBillAsync(TestBrowser browser) => browser.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Bill));

    [Fact]
    public async Task A_member_supports_any_number_of_proposals_whatever_their_side_and_takes_it_back()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();

        (await CountsAsync(SupportAsync(member, 1))).ShouldBe(new ProposalSupportResponse(1, null));
        (await CountsAsync(SupportAsync(member, 1))).Supporters.ShouldBe(1, "again changes nothing");
        (await CountsAsync(SupportAsync(member, 2))).Supporters.ShouldBe(1);

        var mine = await member.MineAsync(Bill);
        mine.SupportedProposals.ShouldBe([Id(1), Id(2)], ignoreOrder: true);
        mine.Side.ShouldBeNull("supporting a proposal takes no side");
        var record = await visitor.RecordAsync(Bill);
        (record.Counts.For, record.Counts.Against).ShouldBe((0, 0), "and is no participation");
        var page = await OfBillAsync(visitor);
        (page.Total, page.Support).ShouldBe((4, 2));
        page.Items.Select(p => p.Id).ShouldBe([Id(2), Id(1), Id(4), Id(3)], "the most supported first, then the newest");
        (await member.GetJsonAsync<MyProposalsResponse>(ParliamentRoutes.MyProposals)).Supported.ShouldBe([Id(1), Id(2)], ignoreOrder: true);

        (await CountsAsync(WithdrawAsync(member, 1))).Supporters.ShouldBe(0);
        (await CountsAsync(WithdrawAsync(member, 1))).Supporters.ShouldBe(0, "taking back what is not given changes nothing");
        (await member.MineAsync(Bill)).SupportedProposals.ShouldBe([Id(2)]);
    }

    [Fact]
    public async Task Who_may_not_support_and_what_may_not_be_supported_is_refused()
    {
        using (var visitor = NewBrowser())
        {
            using var refused = await SupportAsync(visitor, 1);
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await visitor.Client.GetAsync(ParliamentRoutes.MyProposals)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var (without, _) = await Factory.MemberAsync(consent: false);
        using var _w = without;
        await (await SupportAsync(without, 1)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "consent.required");
        (await without.GetJsonAsync<MyProposalsResponse>(ParliamentRoutes.MyProposals)).HasPositionConsent.ShouldBeFalse();

        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await (await SupportAsync(member, 4)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal.not-described");
        await (await SupportAsync(member, 9)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");
        await (await SupportAsync(member, 5)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");

        (await CountsAsync(SupportAsync(member, 1))).Supporters.ShouldBe(1);
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET withdrawn = true WHERE id = @id", ("id", Id(1)));
        await (await SupportAsync(member, 1)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal.closed");
        await (await WithdrawAsync(member, 1)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal.closed");
        using var stranger = NewBrowser();
        (await OfBillAsync(stranger)).Decided.ShouldHaveSingleItem().Supporters.ShouldBe(1, "the count stays");
    }

    [Fact]
    public async Task An_mps_own_account_supports_nothing()
    {
        using var mp = await Factory.MpAccountAsync(MpSteps.Kadagyte);
        try
        {
            await (await SupportAsync(mp.Browser, 1)).ShouldBeProblemAsync(HttpStatusCode.Forbidden, "mp.takes-no-part");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }

    /// <summary>
    /// Owner, 2026-12-23: beside a side's number stands the proposal most of that side support, from the setting's number of
    /// people on; under it nothing says there are any.
    /// </summary>
    [Fact]
    public async Task How_many_of_a_side_support_a_proposal_is_said_only_from_the_settings_minimum_and_beside_the_sides_number()
    {
        var admin = (await AdministratorAsync()).Browser;
        await using var _s = await admin.WithSettingAsync("Proposals:SideMinimum", 2);
        var members = new List<TestBrowser>();
        for (var i = 0; i < 5; i++)
        {
            members.Add((await Factory.MemberAsync()).Browser);
        }

        using var visitor = NewBrowser();
        try
        {
            // Two against, both for "Family"; three for, all for "Later", one of them for "Family" too.
            for (var i = 0; i < 5; i++)
            {
                (await members[i].TakeSideAsync(Bill, i < 2 ? "against" : "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            (await CountsAsync(SupportAsync(members[0], 1))).ShouldBe(new ProposalSupportResponse(1, null));
            var page = await OfBillAsync(visitor);
            (page.For, page.Against).ShouldBe((null, null));

            (await CountsAsync(SupportAsync(members[1], 1))).ShouldBe(new ProposalSupportResponse(2, 2));
            (await CountsAsync(SupportAsync(members[2], 1))).ShouldBe(new ProposalSupportResponse(3, 2));
            foreach (var i in new[] { 2, 3, 4 })
            {
                (await CountsAsync(SupportAsync(members[i], 2))).Against.ShouldBeNull();
            }

            page = await OfBillAsync(visitor);
            page.For.ShouldBe(new SideProposalResponse(Id(2), Later, true, 3));
            page.Against.ShouldBe(new SideProposalResponse(Id(1), Family, true, 2));
            page.Items.Single(p => p.Id == Id(1)).Against.ShouldBe(2);

            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill));
            LineOf(html, "proposal-for").ShouldBe($"Už: iš jų 3 palaiko pasiūlymą „{Later}“");
            LineOf(html, "proposal-against").ShouldBe($"Prieš: iš jų 2 palaiko pasiūlymą „{Family}“");
            html.ShouldContain("3 palaiko, iš jų 2 prašo balsuoti prieš projektą");
            html.ShouldNotContain("1 prašo balsuoti");

            // A side that changes changes the lines: counted by the sides held now.
            (await members[1].TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await OfBillAsync(visitor)).Against.ShouldBeNull("one is too few to say");
        }
        finally
        {
            members.ForEach(m => m.Dispose());
        }
    }

    private static string LineOf(string html, string id)
    {
        var start = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, id);
        var inner = html[(html.IndexOf('>', start) + 1)..html.IndexOf("</span>", start, StringComparison.Ordinal)];
        return System.Text.RegularExpressions.Regex.Replace(inner, "<[^>]+>", "").Trim();
    }

    [Fact]
    public async Task The_support_is_in_the_export_and_goes_with_the_consent_and_with_the_account()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await CountsAsync(SupportAsync(member, 1));
        using (var export = JsonDocument.Parse(await member.Client.GetStringAsync(ApiRoutes.Me.Export)))
        {
            var given = export.RootElement.GetProperty("appeals").GetProperty("supportedProposals").EnumerateArray().ShouldHaveSingleItem();
            (given.GetProperty("proposal").GetGuid(), given.GetProperty("bill").GetString()).ShouldBe((Id(1), Bill));
        }

        var user = await Database.UserIdAsync(email);
        Task<long> RowsAsync() => Database.ScalarAsync<long>("SELECT count(*) FROM appeals.proposal_support WHERE user_id = @u", ("u", user));
        (await RowsAsync()).ShouldBe(1);
        (await member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.PositionConsent)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RowsAsync()).ShouldBe(0, "withdrawing the consent deletes it");

        (await member.SendAsync(HttpMethod.Put, ApiRoutes.Me.PositionConsent, new PositionConsentRequest { TextVersion = PositionConsentText.Version }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await CountsAsync(SupportAsync(member, 1));
        await member.DeleteAccountAsync();
        (await RowsAsync()).ShouldBe(0, "and so does deleting the account");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE target LIKE '%' || @p || '%' OR details::text LIKE '%' || @p || '%'", ("p", Id(1).ToString())))
            .ShouldBe(0, "nothing records who supported what");
    }

    [Fact]
    public async Task A_moderator_writes_corrects_and_removes_a_description_and_the_audit_holds_no_text()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        var request = new ProposalDescriptionRequest { Title = " Lengvata daugiavaikėms šeimoms ", Text = "Daugiavaikėms šeimoms būtų taikoma lengvata." };
        var path = ParliamentRoutes.ProposalDescriptionOf(Id(4));

        (await member.SendAsync(HttpMethod.Put, path, request)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await moderator.SendAsync(HttpMethod.Put, path, request with { Title = "" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await moderator.SendAsync(HttpMethod.Put, path, request with { Text = new string('a', 401) })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await moderator.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalDescriptionOf(Id(9)), request)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await moderator.SendAsync(HttpMethod.Put, path, request)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var written = (await OfBillAsync(visitor)).Items.Single(p => p.Id == Id(4));
        (written.Title, written.Source).ShouldBe(("Lengvata daugiavaikėms šeimoms", "moderator"));
        (await CountsAsync(SupportAsync(member, 4))).Supporters.ShouldBe(1);
        (await Database.ScalarAsync<string>("SELECT string_agg(action || ' ' || details::text, ';') FROM audit.event WHERE target = @t", ("t", "proposal:" + Id(4))))
            .ShouldBe($"moderation.proposal.describe {{\"bill\": \"{Bill}\", \"before\": null}}");

        (await moderator.SendAsync(HttpMethod.Delete, path)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var removed = (await OfBillAsync(visitor)).Items.Single(p => p.Id == Id(4));
        (removed.Title, removed.Supporters).ShouldBe(((string?)null, 1), "the support stays");
        (await Database.ScalarAsync<bool>("SELECT outcome = 'moderator' AND next_at IS NULL FROM parliament.proposal_attempt WHERE proposal_id = @id", ("id", Id(4))))
            .ShouldBeTrue("the AI does not write it again");
    }

    [Fact]
    public async Task The_list_of_all_proposals_has_every_open_bill_with_described_ones_in_three_orders()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        await CountsAsync(SupportAsync(member, 1));
        await CountsAsync(SupportAsync(member, 5, Other));
        await Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, (now() + interval '3 days')::date, 'adoption', 'entry', now(), now())", ("b", Bill));
        try
        {
            async Task<List<string>> NumbersAsync(string sort) =>
                (await visitor.GetJsonAsync<ProposalBillsResponse>($"{ParliamentRoutes.Proposals}?sort={sort}&limit=200")).Items.Select(i => i.Bill.Number).Where(n => n is Bill or Other).ToList();

            (await NumbersAsync("planned")).ShouldBe([Bill, Other], "the soonest planned first");
            (await NumbersAsync("newest")).ShouldBe([Other, Bill]);
            (await NumbersAsync("supported")).ShouldBe([Other, Bill], "of equals the one with the newest proposal");
            var item = (await visitor.GetJsonAsync<ProposalBillsResponse>(ParliamentRoutes.Proposals + "?limit=200")).Items.Single(i => i.Bill.Number == Bill);
            (item.Proposals.Count, item.Open).ShouldBe((3, 4), "the three described ones of the four considered");
            item.Proposals[0].Id.ShouldBe(Id(1));

            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai/pasiulymai?rodyti=200"));
            page.ShouldContain("Pasiūlymų pavadinimus ir aprašymus sukūrė DI. Šaltinis: ");
            page.ShouldContain($"id=\"bill-{Bill}\"");
            page.ShouldContain(Family);
            page.ShouldContain("Visi projekto pasiūlymai: 4");
            page.ShouldContain($"href=\"/seimas/{Bill}?pasiulymai=5#proposals-list\"");
            page.ShouldContain("id=\"tab-proposals\"");
            page.ShouldNotContain("id=\"sort-data\" href");

            // The search: every word in the bill or in one proposal, whatever the letters' marks; only what it finds is shown.
            async Task<List<(string Bill, int Proposals)>> FoundAsync(string query) =>
                (await visitor.GetJsonAsync<ProposalBillsResponse>($"{ParliamentRoutes.Proposals}?limit=200&q={Uri.EscapeDataString(query)}")).Items.Select(i => (i.Bill.Number, i.Proposals.Count)).ToList();
            (await FoundAsync("SEIMOS versla")).ShouldBe([(Bill, 1)]);
            (await FoundAsync("pavyzdinė 9871")).ShouldBe([(Bill, 3)], "who made it, and the bill's number");
            (await FoundAsync("kita bandomoji")).ShouldBe([(Other, 1)], "the bill's title");
            (await FoundAsync("šeimos metais")).ShouldBeEmpty("in two proposals, not in one");
            var searched = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai/pasiulymai?q=versl%C4%85&rikiuoti=naujausi"));
            searched.ShouldContain(Family);
            searched.ShouldNotContain($"id=\"bill-{Other}\"");
            searched.ShouldContain("value=\"verslą\"");
            searched.ShouldContain("href=\"/projektai/pasiulymai?q=versl%C4%85&rikiuoti=palaikymas\"", Case.Sensitive, "an order keeps the search");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai/pasiulymai?q=niekotokio")).ShouldContain("Tokių pasiūlymų nerasta.");

            // A closed record has nothing left to support.
            await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'closed' WHERE bill_number = @b", ("b", Other));
            (await NumbersAsync("planned")).ShouldBe([Bill]);
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 8.33.4 (owner, 2026-12-29): "Mano" and "Komitetas" on the list of proposals, as on the lists of bills. "Mano" is the
    /// member's own answer, never kept, and refused to a visitor, whose <c>mano=taip</c> the page ignores.
    /// </summary>
    [Fact]
    public async Task The_list_of_all_proposals_narrows_to_the_members_bills_and_to_a_committees()
    {
        const string committee = "biudzeto-ir-finansu-komitetas";
        var ct = TestContext.Current.CancellationToken;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        await member.FollowBillAsync(Other);
        await Database.ExecuteAsync(
            """
            UPDATE parliament.bill SET lead_committee_id = (
                SELECT b.id FROM parliament.body b WHERE b.slug = @s AND b.term_id = (
                    SELECT t.id FROM parliament.term t WHERE EXISTS (SELECT 1 FROM parliament.mandate m WHERE m.term_id = t.id)
                    ORDER BY (t."to" IS NULL) DESC, t.id DESC LIMIT 1))
            WHERE number = @b
            """,
            ("s", committee), ("b", Bill));

        static List<string> Of(ProposalBillsResponse page) => page.Items.Select(i => i.Bill.Number).ToList();
        using (var answer = await member.Client.GetAsync(ParliamentRoutes.Proposals + "?mine=true", ct))
        {
            answer.Headers.CacheControl!.NoStore.ShouldBeTrue("the member's own answer is never kept");
            answer.Headers.ETag.ShouldBeNull();
        }

        var mine = await member.GetJsonAsync<ProposalBillsResponse>(ParliamentRoutes.Proposals + "?mine=true&limit=200");
        (string.Join(',', Of(mine)), mine.Total).ShouldBe((Other, 1));
        using (var refused = await visitor.Client.GetAsync(ParliamentRoutes.Proposals + "?mine=true", ct))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var led = Of(await visitor.GetJsonAsync<ProposalBillsResponse>($"{ParliamentRoutes.Proposals}?committee={committee}&limit=200"));
        led.ShouldContain(Bill);
        led.ShouldNotContain(Other);
        Of(await member.GetJsonAsync<ProposalBillsResponse>($"{ParliamentRoutes.Proposals}?committee={committee}&mine=true")).ShouldBeEmpty("both together");

        async Task<string> PageAsync(TestBrowser browser, string query) => WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/projektai/pasiulymai?" + query, ct));
        var own = await PageAsync(member, "mano=taip");
        own.ShouldContain($"id=\"bill-{Other}\"");
        own.ShouldNotContain($"id=\"bill-{Bill}\"");
        own.ShouldContain("<b aria-current=\"page\" id=\"interest-mine\">Mano <span class=\"num\">1</span></b>");
        own.ShouldContain("<input type=\"hidden\" name=\"mano\" value=\"taip\"", customMessage: "a search stays in \"Mano\"");
        own.ShouldContain("href=\"/projektai/pasiulymai?rikiuoti=naujausi&mano=taip\" id=\"sort-naujausi\"", customMessage: "an order keeps it");
        own.ShouldContain("<a href=\"/projektai/pasiulymai\" id=\"to-all\">Visi svarstomi projektai su pasiūlymais: ");
        own.ShouldNotContain("id=\"proposal-clear\"", customMessage: "it is no filter to clear");

        (await PageAsync(member, $"mano=taip&komitetas={committee}")).ShouldContain("id=\"to-all\">Rasti svarstomi projektai su pasiūlymais: ", customMessage: "the number is of the committee's bills only");

        // Owner, 2026-12-30: its number stays when another part is shown, of what the same search and filters find.
        (await PageAsync(member, "aktualus=visi")).ShouldContain("id=\"interest-mine\">Mano <span class=\"num\">1</span></a>");
        (await PageAsync(member, $"komitetas={committee}")).ShouldContain("id=\"interest-mine\">Mano <span class=\"num\">0</span></a>");

        var ofCommittee = await PageAsync(visitor, $"rodyti=200&komitetas={committee}");
        ofCommittee.ShouldContain($"id=\"bill-{Bill}\"");
        ofCommittee.ShouldNotContain($"id=\"bill-{Other}\"");
        ofCommittee.ShouldContain("Filtrai (1)");
        ofCommittee.ShouldContain($"href=\"/projektai/pasiulymai?rikiuoti=naujausi&komitetas={committee}\" id=\"sort-naujausi\"");
        ofCommittee.ShouldContain("href=\"/projektai/pasiulymai\" id=\"proposal-clear\"");

        var both = await PageAsync(member, $"mano=taip&komitetas={committee}");
        both.ShouldContain("Tokių pasiūlymų nerasta.");
        both.ShouldContain("href=\"/projektai/pasiulymai?mano=taip\" id=\"proposal-clear\"", customMessage: "clearing stays in \"Mano\"");

        var theirs = await PageAsync(visitor, "mano=taip&rodyti=200");
        theirs.ShouldNotContain("id=\"interest-mine\"");
        theirs.ShouldContain($"id=\"bill-{Bill}\"", customMessage: "a visitor's mano=taip is ignored");
        (await PageAsync(visitor, "komitetas=nera-tokio&rodyti=200")).ShouldContain($"id=\"bill-{Other}\"", customMessage: "an unknown committee is none");
    }

    /// <summary>
    /// Design 8.33.5: a summary names the proposals with enough supporters, and beside each side's number the one it supports
    /// most, in its public copy as in the email; frozen as it went.
    /// </summary>
    [Fact]
    public async Task A_summary_names_the_supported_proposals_and_keeps_them_as_they_were()
    {
        var (moderator, admin) = ((await ModeratorAsync()).Browser, (await AdministratorAsync()).Browser);
        var monday = ReasonsToComeSteps.MondayInWeeks(70); // no other test makes summaries there
        await using var _t = await admin.WithSettingAsync("Digest:ThresholdMinimum", 1);
        await using var _d = await admin.WithSettingAsync("Digest:ProposalMinimum", 1);
        await using var _s = await admin.WithSettingAsync("Proposals:SideMinimum", 1);
        await Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'entry', now(), now())",
            ("b", Bill), ("d", monday.AddDays(3)));
        try
        {
            var (member, _) = await Factory.MemberAsync();
            using var _m = member;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            await CountsAsync(SupportAsync(member, 1));

            var local = monday.ToDateTime(new TimeOnly(7, 5));
            await using var scope = Factory.Services.CreateAsyncScope();
            var runs = await scope.ServiceProvider.GetRequiredService<IDigests>()
                .RunDueAsync(new DateTimeOffset(local, Lt2.SharedKernel.VilniusTime.Zone.GetUtcOffset(local)), CancellationToken.None);
            runs.SelectMany(r => r.Items).ShouldContain(i => i.BillNumber == Bill);

            using var visitor = NewBrowser();
            var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
            var proposals = item.Proposals.ShouldNotBeNull();
            proposals.Open.ShouldBe(4);
            var named = proposals.Named.ShouldHaveSingleItem();
            (named.Title, named.Institution, named.Supporters, named.Against).ShouldBe((Family, "Pavyzdinė asociacija", 1, 1));
            proposals.Against.ShouldNotBeNull().Title.ShouldBe(Family);
            proposals.For.ShouldBeNull();

            await CountsAsync(WithdrawAsync(member, 1));
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            html.ShouldContain("Labiausiai palaikomi pasiūlymai, kaip keisti projektą (svarstomų iš viso: 4):");
            html.ShouldContain($"„{Family}“</a>", customMessage: "beside the number of those against");
            html.ShouldContain("Pasiūlymų pavadinimus sukūrė DI");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 8.33.5: beside a side's number stands the proposal it supports most of all that have enough supporters, so it may
    /// be one the list of three leaves out; the methodology says so.
    /// </summary>
    [Fact]
    public async Task The_proposal_beside_a_sides_number_may_be_one_the_list_of_three_leaves_out()
    {
        const string Fourth = "Ketvirta pagal palaikymą";
        var (moderator, admin) = ((await ModeratorAsync()).Browser, (await AdministratorAsync()).Browser);
        var monday = ReasonsToComeSteps.MondayInWeeks(85); // no other test makes summaries there
        await using var _t = await admin.WithSettingAsync("Digest:ThresholdMinimum", 1);
        await using var _d = await admin.WithSettingAsync("Digest:ProposalMinimum", 1);
        await using var _s = await admin.WithSettingAsync("Proposals:SideMinimum", 1);
        await Database.ExecuteAsync(
            "INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at) VALUES (@p, @t, 'Kas keistųsi.', 'ai', now(), now())",
            ("p", Id(4)), ("t", Fourth));
        await Database.PlanAsync(Bill, monday.AddDays(3));
        var members = new List<TestBrowser>();
        try
        {
            for (var i = 0; i < 5; i++)
            {
                members.Add((await Factory.MemberAsync()).Browser);
            }

            // One asks to vote for the bill and supports the fourth; the other proposals have more supporters, who took no side.
            await Database.PrepareBillAsync(members[0], moderator, Bill, "for", threshold: 1);
            await CountsAsync(SupportAsync(members[0], 4));
            foreach (var (proposal, supporters) in new[] { (1, 4), (2, 3), (3, 2) })
            {
                foreach (var member in members.Skip(1).Take(supporters))
                {
                    await CountsAsync(SupportAsync(member, proposal));
                }
            }

            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).SelectMany(r => r.Items).ShouldContain(i => i.BillNumber == Bill);
            using var visitor = NewBrowser();
            var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
            var proposals = item.Proposals.ShouldNotBeNull();
            proposals.Named.Select(p => p.Id).ShouldBe([Id(1), Id(2), Id(3)]);
            proposals.For.ShouldNotBeNull().Id.ShouldBe(Id(4));
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                .ShouldContain($"„{Fourth}“</a>", customMessage: "beside the number of those for");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/metodika")).ShouldContain("vienam projektui – ne daugiau kaip 3. ");
        }
        finally
        {
            members.ForEach(m => m.Dispose());
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 8.33.5 (owner, 2026-12-23): a well supported proposal brings its bill into the summary before its committee's
    /// sitting although the bill is below its threshold; one with fewer supporters does not. The bill's threshold stays unreached,
    /// and a bill the committee takes off that day does not go.
    /// </summary>
    [Fact]
    public async Task A_well_supported_proposal_brings_its_bill_into_the_summary_before_its_committees_sitting()
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        var admin = (await AdministratorAsync()).Browser;
        await using var _d = await admin.WithSettingAsync("Digest:ProposalMinimum", 1);
        await using var _b = await admin.WithSettingAsync("Digest:ProposalBringsBill", 2);
        var sitting = ReasonsToComeSteps.MondayInWeeks(72).AddDays(2); // no other test makes summaries there
        async Task<IReadOnlyList<DigestRunInfo>> DueAsync(DateOnly day, int hour)
        {
            var local = day.ToDateTime(new TimeOnly(hour, 5));
            await using var scope = Factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IDigests>()
                .RunDueAsync(new DateTimeOffset(local, Lt2.SharedKernel.VilniusTime.Zone.GetUtcOffset(local)), CancellationToken.None);
        }

        try
        {
            foreach (var bill in new[] { Bill, Other })
            {
                await Database.PlanInCommitteeAsync(bill, budget, sitting);
                await Database.PlanInCommitteeAsync(bill, budget, sitting.AddDays(7));
            }

            var (first, _) = await Factory.MemberAsync();
            var (second, _) = await Factory.MemberAsync();
            using var _1 = first;
            using var _2 = second;
            await CountsAsync(SupportAsync(first, 1));
            await CountsAsync(SupportAsync(second, 1));
            await CountsAsync(SupportAsync(first, 5, Other));

            var prepared = (await DueAsync(sitting.AddDays(-2), 12)).ShouldHaveSingleItem();
            (prepared.Kind, prepared.Status, prepared.RunDate, prepared.SittingDate).ShouldBe(("before-committee", "prepared", sitting.AddDays(-1), sitting));
            var gone = (await DueAsync(sitting.AddDays(-1), 12)).ShouldHaveSingleItem();
            gone.Status.ShouldBe("dry-run");
            var item = gone.Items.ShouldHaveSingleItem();
            (item.BillNumber, item.For, item.Against).ShouldBe((Bill, 0, 0));
            item.Proposals.ShouldNotBeNull().Named.ShouldHaveSingleItem().Supporters.ShouldBe(2);
            var committee = item.Committee.ShouldNotBeNull();
            (committee.Committee, committee.Day, committee.Only).ShouldBe((budget, sitting, true));
            var members = await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r", ("r", gone.Id));
            members.ShouldBe(gone.MpCount);
            members.ShouldBeInRange(1, 40, "only the committee's members");

            using var visitor = NewBrowser();
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + sitting.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            html.ShouldContain("Suvestinė prieš komiteto posėdį");

            // A week later it is prepared again, and the committee takes the bill off the day before the summary's time.
            (await DueAsync(sitting.AddDays(5), 12)).ShouldHaveSingleItem().Status.ShouldBe("prepared");
            await Database.ClearCommitteesAsync();
            (await DueAsync(sitting.AddDays(6), 12)).ShouldHaveSingleItem().Status.ShouldBe("dropped");

            // A number under the one to be named brings nothing more in: two named, one enough to bring, and the other bill's has one.
            await using var _n = await admin.WithSettingAsync("Digest:ProposalMinimum", 2);
            await using var _o = await admin.WithSettingAsync("Digest:ProposalBringsBill", 1);
            await Database.PlanInCommitteeAsync(Bill, budget, sitting.AddDays(14));
            await Database.PlanInCommitteeAsync(Other, budget, sitting.AddDays(14));
            (await DueAsync(sitting.AddDays(12), 12)).ShouldHaveSingleItem().Items.ShouldHaveSingleItem().BillNumber.ShouldBe(Bill);
        }
        finally
        {
            await Database.ClearCommitteesAsync();
        }
    }

    /// <summary>
    /// Design 7.2, 8.33.2: while the source leaves a proposal out it is shown nowhere and nobody can support it, but whoever did can
    /// take it back; when it returns the rest of its support is there. Support given to a proposal stays with it when the source
    /// makes its row another bill's.
    /// </summary>
    [Fact]
    public async Task Support_of_a_proposal_the_source_left_out_can_be_taken_back_and_never_moves_to_another()
    {
        var (first, email) = await Factory.MemberAsync();
        var (second, _) = await Factory.MemberAsync();
        using var _1 = first;
        using var _2 = second;
        using var visitor = NewBrowser();
        await CountsAsync(SupportAsync(first, 1));
        await CountsAsync(SupportAsync(second, 1));
        await Database.ExecuteAsync(
            """
            UPDATE parliament.bill_proposal SET gone_at = now() WHERE id = @id;
            INSERT INTO parliament.bill_proposal (id, source_id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT '00000000-0000-4000-8000-000000009609', @id, id, @other, date '2026-11-02', 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/kitas', false, 'Pavyzdinė asociacija'
            FROM parliament.bill WHERE number = @other;
            """, ("id", Id(1)), ("other", Other));

        (await OfBillAsync(visitor)).Items.ShouldNotContain(p => p.Id == Id(1));
        var moved = (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Other))).Items.Single(p => p.Id == Id(9));
        (moved.Title, moved.Supporters).ShouldBe(((string?)null, 0));
        await (await SupportAsync(second, 1)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");

        await CountsAsync(WithdrawAsync(first, 1));
        (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.proposal_support WHERE user_id = @u", ("u", await Database.UserIdAsync(email)))).ShouldBe(0);
        await (await WithdrawAsync(first, 1)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "proposal.not-found");

        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET gone_at = NULL WHERE id = @id", ("id", Id(1)));
        (await OfBillAsync(visitor)).Items.Single(p => p.Id == Id(1)).Supporters.ShouldBe(1);
    }

    /// <summary>
    /// Design 8.33.2, 8.1 step 6: a rejection with a later vote on the bill ends nothing, one that holds closes its proposals, and a
    /// moderator who reopens the bill's record opens them again.
    /// </summary>
    [Fact]
    public async Task Proposals_are_open_and_closed_as_the_rest_of_the_site_reads_a_rejection()
    {
        const long later = 99199881;
        var moderator = (await ModeratorAsync()).Browser;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        async Task<(int, int)> OpenAndDecidedAsync()
        {
            var page = await OfBillAsync(visitor);
            return (page.Total, page.DecidedTotal);
        }

        Task RejectedOnAsync(DateOnly day) => Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_outcome (bill_id, outcome, decided_on, attempts) SELECT id, 'rejected', @d, 0 FROM parliament.bill WHERE number = @b
            ON CONFLICT (bill_id) DO UPDATE SET decided_on = excluded.decided_on
            """, ("b", Bill), ("d", day));
        try
        {
            var record = await Database.PrepareBillAsync(member, moderator, Bill, "against");
            await Database.ExecuteAsync(
                """
                UPDATE parliament.bill SET e_seimas_url = 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000aaaa11f1aaaa000000009871' WHERE number = @b;
                INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result)
                SELECT @v, v.agenda_item_id, b.id, timestamptz '2026-10-20 12:00Z', 'Pritarta – dėl pritarimo po pateikimo', 'StageResult', 'Presentation', false, false
                FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
                INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
                """, ("b", Bill), ("v", later));

            await RejectedOnAsync(new DateOnly(2026, 10, 10));
            (await OpenAndDecidedAsync()).ShouldBe((4, 0), "the bill was voted on after that rejection");
            await CountsAsync(SupportAsync(member, 1));

            await RejectedOnAsync(new DateOnly(2026, 11, 20));
            (await OpenAndDecidedAsync()).ShouldBe((0, 4));
            await (await SupportAsync(member, 2)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal.closed");

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<Lt2.Appeals.IAppealsMaintenance>().CloseFinishedAsync(CancellationToken.None);
            }

            (await OpenAndDecidedAsync()).ShouldBe((0, 4), "closed on it");
            using (var reopened = await moderator.PostAsync(AppealRoutes.With(AppealRoutes.ReopenRecord, record.Id), new StatementRequest { Statement = "Uždaryta per klaidą." }))
            {
                reopened.IsSuccessStatusCode.ShouldBeTrue(await reopened.Content.ReadAsStringAsync());
            }

            (await OpenAndDecidedAsync()).ShouldBe((4, 0));
            await CountsAsync(SupportAsync(member, 2));

            await RejectedOnAsync(new DateOnly(2026, 11, 25));
            (await OpenAndDecidedAsync()).ShouldBe((0, 4), "a rejection after the one it was reopened from");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @v", ("v", later));
        }
    }

    /// <summary>
    /// Design 8.33.2 (owner, 2026-12-23): after Svarstymas only a proposal taken into the bill whole is settled; one the Seimas refused,
    /// or accepted a part of, says so and stays open until the bill's final vote, as does one the votes do not tell of.
    /// </summary>
    [Fact]
    public async Task After_the_consideration_only_an_accepted_proposal_is_settled_and_a_refused_one_stays_open_until_the_final_vote()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using var visitor = NewBrowser();
        Task VoteAsync(long id, string wording, string kind, string stage, string at) => Database.ExecuteAsync(
            """
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result)
            SELECT @v, v.agenda_item_id, b.id, @at::timestamptz, @w, @k, @s, false, false FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
            INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
            """, ("b", Bill), ("v", id), ("w", wording), ("k", kind), ("s", stage), ("at", at));
        try
        {
            await Database.ExecuteAsync(
                """
                UPDATE parliament.bill_proposal SET institution = NULL WHERE id IN (@a, @b);
                INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@a, 1, 'Jonas Petraitis', NULL), (@b, 1, 'Ona Jonaitienė', NULL), (@b, 2, 'Jonas Petraitis', NULL), (@c, 1, 'Marius Ąžuolaitis', NULL);
                UPDATE parliament.bill_proposal SET institution = NULL WHERE id = @c;
                """, ("a", Id(1)), ("b", Id(2)), ("c", Id(4)));
            await VoteAsync(99199882, "Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas", "Amendment", "Consideration", "2026-11-20 10:00Z");
            await VoteAsync(99199883, "Pritarta – dėl 3 straipsnio O. Jonaitienės ir J. Petraičio pataisos, kuriai pritarė pagrindinis komitetas", "Amendment", "Consideration", "2026-11-20 10:05Z");
            await VoteAsync(99199886, "Pritarta – dėl M. Ąžuolaičio pasiūlymo, kuriam pritarė pagrindinis komitetas", "Amendment", "Consideration", "2026-11-20 10:06Z");
            await VoteAsync(99199884, "Pritarta – dėl pritarimo po svarstymo", "StageResult", "Consideration", "2026-11-20 10:10Z");

            var page = await OfBillAsync(visitor);
            var considered = new DateOnly(2026, 11, 20);
            page.Items.Select(p => (p.Id, p.ConsideredOn, p.Decisions.SingleOrDefault())).ShouldBe(
                [(Id(3), considered, null), (Id(2), null, new ProposalDecisionResponse("accepted", "3 straipsnis", considered, 99199883)),
                 (Id(1), null, new ProposalDecisionResponse("rejected", null, considered, 99199882))]);
            page.Decided.ShouldHaveSingleItem().ShouldSatisfyAllConditions(p => p.Id.ShouldBe(Id(4)), p => p.Decisions.Single().Outcome.ShouldBe("accepted"));
            await CountsAsync(SupportAsync(member, 3));
            (await CountsAsync(SupportAsync(member, 1))).Supporters.ShouldBe(1, "a fifth of the MPs can still have it voted on");
            await (await SupportAsync(member, 4)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "proposal.closed");
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill));
            html.ShouldContain(">Seimas nepritarė</a>");
            html.ShouldContain("Pasiūlymą dar galima pateikti iš naujo");
            html.ShouldContain(">Seimas pritarė: 3 straipsnis</a>");
            html.ShouldContain(">įtrauktas</a>");
            html.ShouldContain(">Projektas svarstytas 2026-11-20</span>");

            // Design 8.18: the page of each of those votes names the proposal in place of the bill's description.
            Task<VoteResponse> VoteOfAsync(long id) => visitor.GetJsonAsync<VoteResponse>(ParliamentRoutes.VoteById(id));
            async Task<string> VotePageAsync(long id) => WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/balsavimai/{id}"));
            (await VoteOfAsync(99199883)).Proposal.ShouldNotBeNull().ShouldSatisfyAllConditions(
                p => (p.Id, p.BillNumber, p.Part).ShouldBe((Id(2), Bill, "3 straipsnis")),
                p => p.Authors.Select(a => a.Name).ShouldBe(["Ona Jonaitienė", "Jonas Petraitis"]),
                p => p.Title.ShouldBe(page.Items.Single(i => i.Id == Id(2)).Title));
            (await VoteOfAsync(99199884)).Proposal.ShouldBeNull("a stage's result is on the bill");
            var votePage = await VotePageAsync(99199883);
            votePage.ShouldContain("Pasiūlymas, dėl kurio balsuota");
            votePage.ShouldContain($"id=\"vote-proposal-title\">{page.Items.Single(i => i.Id == Id(2)).Title}</p>");
            votePage.ShouldContain("Balsuota tik dėl šios pasiūlymo dalies: 3 straipsnis.");
            votePage.ShouldContain($"href=\"/seimas/{Bill}?pasiulymai=5#proposals-list\"");
            votePage.ShouldNotContain("id=\"vote-bill-about\"");
            (await VotePageAsync(99199884)).ShouldNotContain("id=\"vote-proposal\"");
            await Database.ExecuteAsync("UPDATE parliament.bill_proposal_author SET name = 'Jonas Petraitis' WHERE proposal_id = @c", ("c", Id(4)));
            (await VoteOfAsync(99199882)).Proposal.ShouldBeNull("it may have been on either of two");
            (await VotePageAsync(99199882)).ShouldSatisfyAllConditions(p => p.ShouldNotContain("id=\"vote-proposal\""), p => p.ShouldNotContain("id=\"vote-bill-about\""));
            await Database.ExecuteAsync("UPDATE parliament.bill_proposal_author SET name = 'Marius Ąžuolaitis' WHERE proposal_id = @c", ("c", Id(4)));

            // A part refused at Priėmimas, before the vote on the bill: the rest stays open, but nothing says that part can come back.
            await Database.ExecuteAsync(
                """
                UPDATE parliament.bill_proposal SET institution = NULL, registered_on = date '2026-11-24' WHERE id = @c;
                INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@c, 1, 'Laima Uosytė', NULL);
                """, ("c", Id(3)));
            await VoteAsync(99199887, "Nepritarta – dėl 3 straipsnio L. Uosytės pataisos, kuriai nepritarė pagrindinis komitetas", "Amendment", "Adoption", "2026-11-27 09:50Z");
            page = await OfBillAsync(visitor);
            page.Items.Single(p => p.Id == Id(3)).Decisions.ShouldBe([new ProposalDecisionResponse("rejected", "3 straipsnis", new DateOnly(2026, 11, 27), 99199887, true)]);
            html = await visitor.Client.GetStringAsync("/seimas/" + Bill);
            html.ShouldSatisfyAllConditions(h => h.ShouldContain($"id=\"proposal-again-{Id(1)}\""), h => h.ShouldNotContain($"id=\"proposal-again-{Id(3)}\""));
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = 99199887");

            await VoteAsync(99199885, "Pritarta – dėl šio įstatymo priėmimo", "StageResult", "Adoption", "2026-11-27 10:00Z");
            page = await OfBillAsync(visitor);
            (page.Total, page.DecidedTotal).ShouldBe((0, 4), "the final vote ends them all");
            page.Decided.Single(p => p.Id == Id(3)).Decisions.ShouldBeEmpty("and its outcome is still not known");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill)).ShouldContain(">atmestas</a>", customMessage: "it was refused and can come back no more");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id BETWEEN 99199882 AND 99199887");
        }
    }

    /// <summary>
    /// Design 8.4, 8.19.2: a prepared summary names proposals by the numbers set when it was prepared, and the moderators' screen
    /// decides as its sending does: a bill whose supported proposal lost its support, or its committee's day, is marked so and has
    /// nobody to go to.
    /// </summary>
    [Fact]
    public async Task A_prepared_summary_keeps_its_numbers_and_the_moderators_see_what_would_leave_it()
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        var (moderator, admin) = ((await ModeratorAsync()).Browser, (await AdministratorAsync()).Browser);
        await Database.ForgetPreparedAsync();
        var sitting = ReasonsToComeSteps.MondayInWeeks(77).AddDays(2); // no other test makes summaries there
        var (first, _) = await Factory.MemberAsync();
        var (second, _) = await Factory.MemberAsync();
        using var _1 = first;
        using var _2 = second;
        async Task<DigestReviewRunResponse> ScreenAsync() =>
            (await moderator.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation)).Runs.Single(r => r.Status == "prepared");
        try
        {
            await Database.PlanInCommitteeAsync(Bill, budget, sitting);
            await CountsAsync(SupportAsync(first, 1));
            await CountsAsync(SupportAsync(second, 1));
            await CountsAsync(SupportAsync(first, 2));
            await using (await admin.WithSettingAsync("Digest:ProposalBringsBill", 2))
            await using (await admin.WithSettingAsync("Digest:ProposalMinimum", 2))
            {
                (await Factory.RunDueAsync(MpSendingSteps.At(sitting.AddDays(-2), 12, 5))).ShouldHaveSingleItem().Status.ShouldBe("prepared");
            }

            foreach (var minimum in new[] { 1, 40 })
            {
                await using var _m = await admin.WithSettingAsync("Digest:ProposalMinimum", minimum);
                var run = await ScreenAsync();
                run.MpCount.ShouldBeGreaterThan(0);
                var item = run.Items.ShouldHaveSingleItem();
                item.Leaves.ShouldBeNull();
                item.Proposals.ShouldNotBeNull().Named.ShouldHaveSingleItem($"two supporters as when it was prepared, whatever the setting now: {minimum}").Id.ShouldBe(Id(1));
            }

            await Database.ClearCommitteesAsync();
            var moved = await ScreenAsync();
            (moved.MpCount, moved.Items.ShouldHaveSingleItem().Leaves).ShouldBe((0, "moved"));

            await Database.PlanInCommitteeAsync(Bill, budget, sitting);
            (await ScreenAsync()).Items.ShouldHaveSingleItem().Leaves.ShouldBeNull();
            await CountsAsync(WithdrawAsync(second, 1));
            var unsupported = await ScreenAsync();
            (unsupported.MpCount, unsupported.Items.ShouldHaveSingleItem().Leaves).ShouldBe((0, "support"));
            (await Factory.RunDueAsync(MpSendingSteps.At(sitting.AddDays(-1), 12, 5))).ShouldHaveSingleItem().Status.ShouldBe("dropped");
        }
        finally
        {
            await Database.ForgetPreparedAsync();
            await Database.ClearCommitteesAsync();
        }
    }

    /// <summary>Design 8.33.4, 8.12.5: after two hundred bills the list goes on at another address, and that page grows from where it starts.</summary>
    [Fact]
    public async Task The_list_goes_on_past_two_hundred_bills_without_javascript()
    {
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) SELECT gen_random_uuid(), 'XVP-987' || lpad(n::text, 3, '0'), 'Bandomoji pataisa ' || n FROM generate_series(1, 251) AS n;
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn)
            SELECT gen_random_uuid(), id, number, date '2026-12-01', 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/daug' || number, false FROM parliament.bill WHERE number LIKE 'XVP-987___';
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            SELECT p.id, 'Pataisa', 'Kas keistųsi.', 'ai', now(), now() FROM parliament.bill_proposal p JOIN parliament.bill b ON b.id = p.bill_id WHERE b.number LIKE 'XVP-987___';
            """);
        using var visitor = NewBrowser();
        async Task<(List<string> Bills, string? More, string? Further)> PageAsync(string address)
        {
            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync(address));
            string? Href(string id) =>
                System.Text.RegularExpressions.Regex.Match(html, $"<a [^>]*id=\"{id}\"[^>]*>") is { Success: true } a
                    ? System.Text.RegularExpressions.Regex.Match(a.Value, "href=\"([^\"]+)\"").Groups[1].Value : null;
            return (System.Text.RegularExpressions.Regex.Matches(html, "id=\"bill-(XV?I?P-[0-9]+)\"").Select(m => m.Groups[1].Value).ToList(), Href("more"), Href("further"));
        }

        var seen = new List<string>();
        for (var address = "/projektai/pasiulymai?rikiuoti=naujausi&aktualus=visi&rodyti=200"; address is not null;)
        {
            var page = await PageAsync(address);
            while (page.More is { } more)
            {
                more.ShouldContain("rikiuoti=naujausi");
                page = await PageAsync(more);
            }

            seen.AddRange(page.Bills);
            address = page.Further;
        }

        seen.ShouldBeUnique();
        seen.Count(b => b.StartsWith("XVP-987", StringComparison.Ordinal) && b.Length == 10).ShouldBe(251);
    }
}
