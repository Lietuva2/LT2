using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.35, "Veikla": the news of what a member follows, only theirs and only what holds now; and what they did, which nobody else
/// sees and which keeps no history of a side. The bill, its proposals and its votes are the test's own.
/// </summary>
public sealed partial class ActivityTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string News = "/veikla";
    private const string Own = "/veikla/mano";
    private const string Bill = "XVP-9871";
    private const string Title = "Bandomoji pataisa, kurios naujienos rodomos";
    private const long Considered = 99199871;
    private const long Long = 99199872;

    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-00000000971{n}");

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, @title);
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-00000000971' || n)::uuid, (SELECT id FROM parliament.bill WHERE number = @bill),
                   @bill, @on::date, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/veikla' || n, false, NULL
            FROM generate_series(1, 2) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@a, 1, 'Jonas Petraitis', NULL), (@b, 1, 'Ona Jonaitienė', NULL);
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            VALUES (@a, 'Mažesnis tarifas parduodant šeimos verslą', 'Kas keistųsi.', 'ai', now(), now());
            """,
            ("bill", Bill), ("title", Title), ("a", Id(1)), ("b", Id(2)), ("on", VilniusTime.DateOf(_started).AddDays(-20)));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.RemoveVoteAsync(Considered);
        await Database.RemoveVoteAsync(Long);
        await Database.UnplanAsync(Bill);
        await Database.ForgetEventsAsync(Bill);
        await Database.UnfollowBillAsync(Bill);
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
        await Database.ExecuteAsync("DELETE FROM appeals.comment WHERE bill_number LIKE @others", ("others", Bill + "-%"));
    }

    private Task VoteAsync(long id, DateTimeOffset at, int votesFor) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result, "for", against, abstain)
        SELECT @v, v.agenda_item_id, b.id, @at, 'Dėl pritarimo po svarstymo', 'StageResult', 'Consideration', false, true, @f, 15, 25 FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
        INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
        """, ("b", Bill), ("v", id), ("at", at.UtcDateTime), ("f", votesFor));

    private Task ProposeAsync(Guid[] ids) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
        SELECT i, (SELECT id FROM parliament.bill WHERE number = @bill), @bill, @on::date, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/veikla-' || i, false, NULL FROM unnest(@ids) AS i;
        INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) SELECT i, 1, 'Jonas Petraitis', NULL FROM unnest(@ids) AS i;
        INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at) SELECT i, 'Pasiūlymas ' || i, 'Kas keistųsi.', 'ai', now(), now() FROM unnest(@ids) AS i;
        """,
        ("bill", Bill), ("on", VilniusTime.DateOf(_started).AddDays(-20)), ("ids", ids));

    private static async Task<string> PageAsync(TestBrowser browser, string path) =>
        WebUtility.HtmlDecode(await browser.Client.GetStringAsync(path, TestContext.Current.CancellationToken));

    /// <summary>The HTML of one thing in a bill's entry, to the next one or the end of the list.</summary>
    private static string Entry(string html, string id)
    {
        var from = html.IndexOf($"<li class=\"feed__event\" id=\"{id}\"", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0, id);
        var next = html.IndexOf("<li class=\"feed__", from + 1, StringComparison.Ordinal);
        return html[from..(next < 0 ? html.Length : next)];
    }

    /// <summary>The things on a page, in their order, whatever bill's entry they are in.</summary>
    private static List<string> Entries(string html, string prefix) =>
        EntryId().Matches(html).Select(m => m.Groups[1].Value).Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    [GeneratedRegex("<li class=\"feed__event\" id=\"([^\"]+)\"")]
    private static partial Regex EntryId();

    /// <summary>The codes of the news not seen yet, as the page's script reads them (design 8.35.4).</summary>
    private static List<Guid> Unseen(string html) => UnseenCodes().Matches(html).SelectMany(m => m.Groups[1].Value.Split(' ')).Select(Guid.Parse).ToList();

    [GeneratedRegex("data-news=\"([^\"]+)\"")]
    private static partial Regex UnseenCodes();

    private static async Task SeeAsync(TestBrowser browser, params IEnumerable<Guid> codes)
    {
        using var seen = await browser.PostAsync(ApiRoutes.Me.NewsSeen, new NewsSeenRequest { Codes = codes.ToList() });
        seen.StatusCode.ShouldBe(HttpStatusCode.NoContent, await seen.Content.ReadAsStringAsync());
    }

    private async Task FollowJobAsync(DateTimeOffset now)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Lt2.Notifications.IFollows>().RunAsync(now, TestContext.Current.CancellationToken);
    }

    /// <summary>Design 8.35.4: unseen news are marked once the person has seen some, and what they have seen is theirs alone.</summary>
    [Fact]
    public async Task News_are_marked_as_new_until_they_stood_on_the_members_own_screen()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        await member.FollowBillAsync(Bill);
        await other.FollowBillAsync(Bill);
        await VoteAsync(Considered, _started.AddDays(-2), 80);
        await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(14), "adoption");
        await Database.ExecuteAsync("UPDATE parliament.planned_item SET first_seen = now() - interval '1 day' WHERE bill_number = @b", ("b", Bill));

        var html = await PageAsync(member, News);
        Unseen(html).Count.ShouldBe(2);
        html.ShouldNotContain("tag--new", Case.Sensitive, "on the first visit everything would have it");
        await SeeAsync(member, Unseen(Entry(html, $"news-planned-{Bill}")));
        await SeeAsync(member, Unseen(Entry(html, $"news-planned-{Bill}")));

        html = await PageAsync(member, News);
        Unseen(html).Count.ShouldBe(1);
        Entry(html, $"news-voted-{Considered}").ShouldContain("tag--new\">Neskaityta</span>");
        Entry(html, $"news-planned-{Bill}").ShouldNotContain("tag--new");
        Unseen(await PageAsync(other, News)).Count.ShouldBe(2, "what one has seen says nothing to another");

        // The day moved: that is another piece of news.
        await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(21), "adoption");
        Unseen(await PageAsync(member, News)).Count.ShouldBe(2);

        using (var none = await member.PostAsync(ApiRoutes.Me.NewsSeen, new NewsSeenRequest()))
        {
            none.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var many = await member.PostAsync(ApiRoutes.Me.NewsSeen, new NewsSeenRequest { Codes = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList() }))
        {
            many.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Theirs to take along, and gone after 30 days and with the account.
        (await member.Client.GetStringAsync(ApiRoutes.Me.Export)).ShouldContain("newsSeen");
        var user = await Database.UserIdAsync(email);
        Task<long> KeptAsync() => Database.ScalarAsync<long>("SELECT count(*) FROM notify.news_seen WHERE user_id = @u", ("u", user));
        (await KeptAsync()).ShouldBe(1);
        await SeeAsync(member, Guid.NewGuid());
        await Database.ExecuteAsync("UPDATE notify.news_seen SET seen_at = now() - interval '31 days' WHERE user_id = @u AND code = (SELECT code FROM notify.news_seen WHERE user_id = @u LIMIT 1)", ("u", user));
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Lt2.Notifications.IFollows>().PurgeEventsAsync(DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);
        }

        (await KeptAsync()).ShouldBe(1);
        await member.DeleteAccountAsync();
        (await KeptAsync()).ShouldBe(0);
    }

    /// <summary>Design 8.35.1: under the person's own news, or in place of none, what happens on open bills that are not theirs; followed, a bill is among their own.</summary>
    [Fact]
    public async Task Active_bills_the_member_does_not_follow_stand_under_their_own_news()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (author, _) = await Factory.MemberAsync();
        using var _a = author;
        var moderator = (await ModeratorAsync()).Browser;
        await Database.PrepareBillAsync(author, moderator, Bill, "for");
        await Database.ExecuteAsync(
            "UPDATE appeals.bill_record SET broad_interest = true, broad_interest_reason = 'Svarbu daugeliui.', broad_interest_by = 'ai', description = 'Aprašymas.' WHERE bill_number = @b", ("b", Bill));
        await VoteAsync(Considered, DateTimeOffset.UtcNow.AddMinutes(-1), 80);

        async Task<(string Own, string Active)> ReadAsync(string path = News)
        {
            Factory.Services.GetRequiredService<IMemoryCache>().Remove(Lt2.Notifications.Follows.ActiveBills.CacheKey);
            var html = await PageAsync(member, path);
            var at = html.IndexOf("id=\"active-feed\"", StringComparison.Ordinal);
            return at < 0 ? (html, "") : (html[..at], html[at..]);
        }

        var (own, active) = await ReadAsync();
        own.ShouldContain("Kol kas nieko nesekate.");
        own.ShouldContain("Svarstomi projektai, kurių nesekate");
        Entries(active, "active-").ShouldContain($"active-voted-{Considered}");
        Entry(active, $"active-voted-{Considered}").ShouldContain("už 80 · prieš 15 · susilaikė 25");
        active.ShouldContain($"id=\"follow-{Bill}\"");
        active.ShouldContain($"id=\"home-for-active-bill-{Bill}\"");
        Unseen(own + active).ShouldBeEmpty("they are not the person's news, so neither seen nor unseen");

        // Of their own, it is there once; the filter of their own unread news has no others under it.
        await member.FollowBillAsync(Bill);
        (own, active) = await ReadAsync();
        Entries(own, "news-").ShouldBe([$"news-voted-{Considered}"]);
        active.ShouldNotContain(Bill);
        await SeeAsync(member, Unseen(own));
        (await ReadAsync(News + "?naujos=taip")).Active.ShouldBeEmpty();

        await Database.UnfollowBillAsync(Bill);
        (await ReadAsync()).Active.ShouldContain($"active-voted-{Considered}");

        // Design 8.35.5: what the member marked "Man neaktualu" among the similar ones does not come back here.
        async Task MarkAsync(HttpMethod method)
        {
            using var marked = await member.SendAsync(method, ApiRoutes.Me.SimilarHiddenOf(Bill));
            marked.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await MarkAsync(HttpMethod.Put);
        (await ReadAsync()).Active.ShouldNotContain(Bill);
        await MarkAsync(HttpMethod.Delete);
        (await ReadAsync()).Active.ShouldContain($"active-voted-{Considered}");

        // An end is the last thing of a bill: nothing is left to take part in.
        await Database.ExecuteAsync("UPDATE parliament.vote SET stage = 'Adoption' WHERE id = @v", ("v", Considered));
        (await ReadAsync()).Active.ShouldNotContain(Bill);
    }

    /// <summary>Design 8.35.4: "Rodyti tik neskaitytas" leaves what has the mark, all of it open. What was seen goes with the next press or refresh, and stays only under "Rodyti daugiau".</summary>
    [Fact]
    public async Task Only_the_new_news_can_be_shown()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(Bill);
        await VoteAsync(Considered, _started.AddDays(-2), 80);
        await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(14), "adoption");
        await Database.ExecuteAsync("UPDATE parliament.planned_item SET first_seen = now() - interval '1 day' WHERE bill_number = @b", ("b", Bill));

        (await PageAsync(member, News)).ShouldNotContain("id=\"only-new\"", Case.Sensitive, "nothing is marked on the first visit");
        (await PageAsync(member, News + "?naujos=taip")).ShouldContain($"id=\"news-voted-{Considered}\"");
        await SeeAsync(member, Unseen(Entry(await PageAsync(member, News), $"news-planned-{Bill}")));

        var html = await PageAsync(member, News);
        html.ShouldContain("aria-checked=\"false\"");
        html.ShouldNotContain("name=\"nuo\"", Case.Sensitive, "a press of the filter is a new visit");
        var visit = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        html = await PageAsync(member, News + "?naujos=taip");
        html.ShouldContain("aria-checked=\"true\"");
        Entries(html, "news-").ShouldBe([$"news-voted-{Considered}"]);

        await SeeAsync(member, Unseen(html));
        Entries(await PageAsync(member, News + FormattableString.Invariant($"?rodyti=30&naujos=taip&nuo={visit}")), "news-").ShouldBe([$"news-voted-{Considered}"], "\"Rodyti daugiau\" continues the visit");
        html = await PageAsync(member, News + "?naujos=taip");
        Entries(html, "news-").ShouldBeEmpty();
        html.ShouldContain("Neskaitytų naujienų nėra.");
        html.ShouldContain("id=\"only-new\"");
        html = await PageAsync(member, News + "?nuo=ne-laikas");
        html.ShouldContain("aria-checked=\"false\"", Case.Sensitive, "the filter can be put back when nothing is unread");
        html.ShouldNotContain("tag--new");
    }

    /// <summary>Design 8.35.4: one "Neskaityta" for the news and the bill's page, whether the person follows the bill or not.</summary>
    [Fact]
    public async Task What_is_seen_on_the_bills_page_is_not_new_in_the_news_and_the_other_way()
    {
        var (author, _, profileId) = await Factory.PublicMemberAsync("Sekama Autorė");
        using var _a = author;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowMemberAsync(profileId);
        using (var written = await author.WriteReasonAsync(Bill, "for", "Argumentas, kurį pamatys ir vienur, ir kitur."))
        {
            written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
        }

        async Task<BillSeenResponse> OpenAsync()
        {
            using var opened = await member.PostAsync(ApiRoutes.Me.BillSeenOf(Bill));
            return (await opened.ReadAsync<BillSeenResponse>())!;
        }

        // Not followed: nothing is marked on the bill's page, but what stands on the screen there is seen in the news too.
        var bill = await OpenAsync();
        bill.Following.ShouldBeFalse();
        Unseen(await PageAsync(member, News)).ShouldBe(bill.Watch.ShouldHaveSingleItem().Codes);
        await SeeAsync(member, bill.Watch[0].Codes);
        Unseen(await PageAsync(member, News)).ShouldBeEmpty();
        (await OpenAsync()).Watch.ShouldBeEmpty();

        // Followed: an answer seen in the news is new neither on the bill's page nor in the lists.
        await member.FollowBillAsync(Bill);
        using var mp = await Factory.MpAccountAsync(MpSteps.Klevinskas);
        try
        {
            await mp.Browser.RespondOkAsync(Bill, "against", "Pritariu tikslui, bet ne priemonei.");
            bill = await OpenAsync();
            bill.Responses.ShouldBe([bill.Watch.ShouldHaveSingleItem().Id]);
            var html = await PageAsync(member, News);
            Unseen(html).ShouldBe(bill.Watch[0].Codes);
            await SeeAsync(member, Unseen(html));
            (await OpenAsync()).Responses.ShouldBeEmpty();
            (await member.GetJsonAsync<MyBillsResponse>(ApiRoutes.Me.Bills + "?numbers=" + Bill)).Bills.Single().New.ShouldBeNull();
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }

    /// <summary>Design 8.35.4: every kind of news has one code on the page and in the emails.</summary>
    [Fact]
    public async Task An_email_leaves_out_what_the_member_has_seen_and_holds_the_rest()
    {
        var (member, memberEmail) = await Factory.MemberAsync();
        using var _m = member;
        var (other, otherEmail) = await Factory.MemberAsync();
        using var _o = other;
        var (representative, _) = await Factory.MemberAsync("Tomas Atstovas");
        using var _r = representative;
        using var mp = await Factory.MpAccountAsync(MpSteps.Klevinskas);
        var moderator = (await ModeratorAsync()).Browser;
        var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
        await Database.PrepareBillAsync(representative, moderator, Bill, "for");
        foreach (var (browser, email) in new[] { (member, memberEmail), (other, otherEmail) })
        {
            await browser.FollowBillAsync(Bill);
            (await browser.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(organisation.Slug))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            using var given = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Id(1)));
            given.StatusCode.ShouldBe(HttpStatusCode.OK, await given.Content.ReadAsStringAsync());
            await Database.AgeFollowsAsync(email, TimeSpan.FromDays(10));
        }

        await Database.ExecuteAsync("UPDATE appeals.proposal_support SET created_at = now() - interval '4 days' WHERE proposal_id = @p", ("p", Id(1)));
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET listed_at = @at, registered_on = @on::date WHERE id = @b", ("at", _started.AddDays(-1).UtcDateTime), ("on", VilniusTime.DateOf(_started).AddDays(-3)), ("b", Id(2)));
        await Database.ExecuteAsync("INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at) VALUES (@b, 'Kitos narės pasiūlymas', 'Kas keistųsi.', 'ai', now(), now())", ("b", Id(2)));
        await Database.PlanInCommitteeAsync(Bill, "biudzeto-ir-finansu-komitetas", VilniusTime.DateOf(_started).AddDays(6));
        try
        {
            await VoteAsync(Considered, _started.AddDays(-1), 80);
            await Database.ExecuteAsync("UPDATE parliament.vote SET kind = 'Amendment', wording = 'Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas' WHERE id = @v", ("v", Considered));
            await VoteAsync(Long, _started.AddHours(-20), 66);
            await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(14), "adoption");
            await representative.PublishStatementAsync(Bill, organisation.Slug, "for", "Asociacija pritaria pataisai, nes ji mažina naštą šeimoms.");
            await mp.Browser.RespondOkAsync(Bill, "against", "Pritariu tikslui, bet ne priemonei.");

            var html = await PageAsync(member, News);
            Entries(html, "news-").Select(e => e.Split('-')[1]).Order(StringComparer.Ordinal).ShouldBe(["committee", "planned", "proposal", "proposals", "response", "statement", "voted"]);
            await SeeAsync(member, Unseen(html));
            await FollowJobAsync(DateTimeOffset.UtcNow.AddMinutes(1));
            var gathered = (await Database.InboxAsync(otherEmail)).Single(m => m.Kind == Lt2.SharedKernel.MessageKinds.GatheredNoticesEmail).Payload;
            gathered.GetProperty("notices").EnumerateArray().Select(n => n.GetProperty("kind").GetString()).Distinct().Count().ShouldBe(7, "each of the seven kinds, to the one who has not seen them");
            (await Database.InboxAsync(memberEmail)).ShouldNotContain(m => m.Kind == Lt2.SharedKernel.MessageKinds.GatheredNoticesEmail || m.Kind.StartsWith("email.follow-", StringComparison.Ordinal));

            // The bill's end comes alone, and only to the one who has not seen it.
            await Database.ExecuteAsync(
                "UPDATE appeals.bill_record SET status = 'closed', closed_at = now(), closed_reason = 'rejected', closed_decided_on = @d::date, closed_source_url = 'https://www.lrs.lt/bandymas' WHERE bill_number = @b",
                ("d", VilniusTime.DateOf(_started)), ("b", Bill));
            await SeeAsync(member, Unseen(Entry(await PageAsync(member, News), $"news-closed-{Bill}")));
            await FollowJobAsync(DateTimeOffset.UtcNow.AddMinutes(2));
            (await Database.InboxAsync(otherEmail)).ShouldContain(m => m.Payload.GetRawText().Contains("https://www.lrs.lt/bandymas", StringComparison.Ordinal));
            (await Database.InboxAsync(memberEmail)).ShouldNotContain(m => m.Payload.GetRawText().Contains("https://www.lrs.lt/bandymas", StringComparison.Ordinal));
        }
        finally
        {
            await Database.ClearCommitteesAsync();
            await mp.Browser.DeleteAccountAsync();
        }
    }

    /// <summary>The bills' entries on a page, in their order.</summary>
    private static List<string> Bills(string html) => BillEntryId().Matches(html).Select(m => m.Groups[1].Value).ToList();

    [GeneratedRegex("<li class=\"feed__item\" id=\"(?:news|own)-bill-([^\"]+)\"")]
    private static partial Regex BillEntryId();

    [Fact]
    public async Task The_news_hold_what_happened_to_what_the_member_follows_the_newest_first_and_nobody_elses()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        var (written, _, profile) = await Factory.PublicMemberAsync("Eglė Beržinytė");
        using var _w = written;

        (await PageAsync(member, News)).ShouldContain("id=\"news-none\"");
        await member.FollowBillAsync(Bill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        await member.FollowMemberAsync(profile);
        (await PageAsync(member, News)).ShouldContain("nieko neįvyko");

        await VoteAsync(Considered, _started.AddDays(-2), 80);
        await VoteAsync(Long, _started.AddDays(-31), 66);
        await Database.AddBallotAsync(Considered, await PetraitisAsync(), "Against");
        await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(14), "adoption");
        await Database.ExecuteAsync("UPDATE parliament.planned_item SET first_seen = now() - interval '1 day' WHERE bill_number = @b", ("b", Bill));
        (await written.TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var wrote = await written.WriteReasonAsync(Bill, "for", AppealSteps.ForReason);
        wrote.StatusCode.ShouldBe(HttpStatusCode.Created);
        var argument = (await wrote.ReadAsync<ReasonCreatedResponse>()).Id;
        var moderator = (await ModeratorAsync()).Browser;
        (await moderator.PostAsync(AppealRoutes.With(AppealRoutes.PublishReason, argument), new ModerationRequest())).Dispose();

        // Followed the moment after it all happened: the news do not ask when the person began to follow.
        var html = await PageAsync(member, News);
        Entries(html, "news-").ShouldBe([$"news-argument-{argument:N}", $"news-planned-{Bill}", $"news-voted-{Considered}"]);
        html.ShouldContain("Šiandien");
        // Whatever the days, the bill is one entry, with its title, its numbers and its sides once (owner, 2027-01-01).
        Bills(html).ShouldBe([Bill]);
        html.Split(Title).Length.ShouldBe(2);
        html.Split("class=\"tl-block tl-block--members\"").Length.ShouldBe(2);
        html.ShouldContain($"id=\"home-for-news-bill-{Bill}\"");
        // The Seimas's result as in every list: the numbers and the bar (design 8.35).
        var voted = Entry(html, $"news-voted-{Considered}");
        voted.ShouldContain("už 80 · prieš 15 · susilaikė 25");
        voted.ShouldContain("class=\"tl-block tl-block--seimas\"");
        html.ShouldContain("Jonas Petraitis</a> <span class=\"choice choice--against\">Prieš</span>");
        html.ShouldContain($"/seimas/balsavimai/{Considered}");
        html.ShouldContain("Eglė Beržinytė");
        html.ShouldContain(AppealSteps.ForReason);
        html.ShouldContain($"/seimas/{Bill}?argumentas={argument:N}#reason-{argument:D}");

        // The switches of "Pranešimai" are about emails and phones, not this page.
        (await member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = false, Voted = false, Members = false })).Dispose();
        Entries(await PageAsync(member, News), "news-").Count.ShouldBe(3);

        // Another member follows nothing of it, and is shown nothing of it.
        Entries(await PageAsync(other, News), "news-").ShouldBeEmpty();

        // Hidden by a moderator or its author's profile switched off, it is gone from the news too.
        (await written.SavedProfileAsync(null, false)).ShouldNotBeNull();
        var after = await PageAsync(member, News);
        after.ShouldNotContain("Eglė Beržinytė");
        after.ShouldNotContain(AppealSteps.ForReason);
        Entries(after, "news-").Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_comment_under_the_members_argument_and_an_MPs_answer_are_news_until_they_are_hidden_or_withdrawn()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Rūta Mockutė");
        using var _a = author;
        var (commenter, _) = await Factory.MemberAsync("Tomas Atsakantis");
        using var _c = commenter;
        using var mp = await Factory.MpAccountAsync(MpSteps.Klevinskas);
        try
        {
            await Database.PrepareBillAsync(author, moderator, Bill, "against");
            var argument = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
            var comment = await commenter.CommentOkAsync("reason", argument, "O kaip bus su mažesniais miesteliais?");
            await author.CommentOkAsync("reason", argument, "Tai mano paties atsakymas.");
            await mp.Browser.RespondOkAsync(Bill, "against", "Pritariu tikslui, bet ne priemonei.");

            // Taking a side followed the bill. One's own comment is not news.
            var html = await PageAsync(author, News);
            Entries(html, "news-").Count(e => e.StartsWith("news-commented-", StringComparison.Ordinal)).ShouldBe(1);
            html.ShouldContain($"id=\"news-commented-{comment:N}\"");
            html.ShouldContain("Tomas Atsakantis");
            html.ShouldContain($"/seimas/{Bill}?komentaras={comment:N}#comment-{comment:N}");
            html.ShouldNotContain("Tai mano paties atsakymas.");
            html.ShouldContain("Seimo nario atsakymas");
            html.ShouldContain("Vytautas Klevinskas");
            html.ShouldContain("Pritariu tikslui, bet ne priemonei.");

            // The comment can be agreed with and answered in its row; the answer under the same argument is counted there (8.35.3).
            var row = Entry(html, $"news-commented-{comment:N}");
            Mark(row).ShouldBe(("button", "false", "Sutinku"));
            row.ShouldContain($"id=\"discussion-news-commented-{comment:N}-{argument:N}\"");
            row.ShouldContain("Komentarai</span> <span class=\"num\">(1)</span>", customMessage: "the others of its discussion");
            (await author.SendAsync(HttpMethod.Put, CommentRoutes.AgreementOf(comment), new AgreementRequest { NameShown = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            Mark(Entry(await PageAsync(author, News), $"news-commented-{comment:N}")).ShouldBe(("button", "true", "Sutinku · 1"));
            Entry(html, Entries(html, "news-response-").ShouldHaveSingleItem()).ShouldContain("class=\"discuss\"");

            // The answer's row leads to the answer itself.
            var answer = Entries(html, "news-response-").ShouldHaveSingleItem()["news-response-".Length..];
            html.ShouldContain($"/seimas/{Bill}?atsakymas={answer}#response-{Guid.ParseExact(answer, "N"):D}");

            // The commenter followed as well: one comment is still one piece of news.
            var pieces = Entries(html, "news-").Count;
            await author.FollowMemberAsync((await commenter.SavedProfileAsync(null, true)).ProfileId.ShouldNotBeNull());
            Entries(await PageAsync(author, News), "news-").Count(e => e.EndsWith($"{comment:N}", StringComparison.Ordinal)).ShouldBe(1);
            Entries(await PageAsync(author, News), "news-").Count.ShouldBe(pieces);

            // The MP follows the bill too, and is not told of their own answer.
            (await PageAsync(mp.Browser, News)).ShouldNotContain("Pritariu tikslui, bet ne priemonei.");

            await moderator.ActOnCommentAsync(CommentRoutes.Hide, comment);
            (await mp.Browser.WithdrawResponseAsync(Bill)).Dispose();
            var after = await PageAsync(author, News);
            after.ShouldNotContain("O kaip bus su mažesniais miesteliais?");
            after.ShouldNotContain("Pritariu tikslui, bet ne priemonei.");

            // The commenter alone still sees the hidden comment, among what they did.
            var own = await PageAsync(commenter, Own);
            own.ShouldContain("O kaip bus su mažesniais miesteliais?");
            own.ShouldContain("Paslėpė moderatorius");
            (await PageAsync(author, Own)).ShouldNotContain("O kaip bus su mažesniais miesteliais?");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }

    /// <summary>Design 8.35.1: what a person wrote is no news to them, also when it stands in an organisation's name.</summary>
    [Fact]
    public async Task An_organisations_argument_is_news_to_its_followers_and_not_to_who_wrote_it()
    {
        var (representative, _) = await Factory.MemberAsync("Tomas Atstovas");
        using var _r = representative;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
        foreach (var follower in new[] { representative, member })
        {
            (await follower.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(organisation.Slug))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var statement = await representative.PublishStatementAsync(Bill, organisation.Slug, "for", "Asociacija pritaria pataisai, nes ji mažina naštą šeimoms.");

        Entries(await PageAsync(member, News), "news-").ShouldBe([$"news-statement-{statement.Id:N}"]);
        Entries(await PageAsync(representative, News), "news-").ShouldNotContain($"news-statement-{statement.Id:N}");
    }

    [Fact]
    public async Task Proposals_committees_organisations_and_a_rejected_bill_are_news_and_a_supported_proposals_end_is_told_once()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (representative, _) = await Factory.MemberAsync("Tomas Atstovas");
        using var _r = representative;
        var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
        await member.FollowBillAsync(Bill);
        (await member.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(organisation.Slug))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var statement = await representative.PublishStatementAsync(Bill, organisation.Slug, "for", "Asociacija pritaria pataisai, nes ji mažina naštą šeimoms.");
        await Database.ExecuteAsync(
            "UPDATE parliament.bill_proposal SET listed_at = @at, registered_on = @on::date WHERE id IN (@a, @b)",
            ("at", _started.AddDays(-3).UtcDateTime), ("on", VilniusTime.DateOf(_started).AddDays(-5)), ("a", Id(1)), ("b", Id(2)));
        const string committee = "biudzeto-ir-finansu-komitetas";
        await Database.PlanInCommitteeAsync(Bill, committee, VilniusTime.DateOf(_started).AddDays(6));
        try
        {
            using (var given = await member.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Id(1))))
            {
                given.StatusCode.ShouldBe(HttpStatusCode.OK, await given.Content.ReadAsStringAsync());
            }

            await Database.ExecuteAsync("UPDATE appeals.proposal_support SET created_at = now() - interval '4 days' WHERE proposal_id = @p", ("p", Id(1)));
            await VoteAsync(Considered, _started.AddDays(-2), 80);
            await Database.ExecuteAsync("UPDATE parliament.vote SET kind = 'Amendment', wording = 'Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas' WHERE id = @v", ("v", Considered));

            var html = await PageAsync(member, News);
            Entries(html, "news-").ShouldBe([$"news-committee-{Bill}", $"news-statement-{statement.Id:N}", $"news-proposal-{Id(1):N}", $"news-proposals-{Bill}"], ignoreOrder: true);
            html.ShouldContain("Užregistruoti 2 pasiūlymai");
            html.ShouldContain("Mažesnis tarifas parduodant šeimos verslą", Case.Sensitive, "the registered proposals are named");
            html.ShouldContain("Seimas pasiūlymui nepritarė.");
            html.ShouldContain("Prašo balsuoti už");
            html.ShouldContain("Asociacija pritaria pataisai");
            html.ShouldContain("/komitetai/" + committee);
            html.ShouldNotContain("Head.", Case.Sensitive, "every text is written");

            // The Seimas rejects the bill: the follower of the bill reads it once, not again for the proposal.
            await Database.ExecuteAsync(
                "UPDATE appeals.bill_record SET status = 'closed', closed_at = now(), closed_reason = 'rejected', closed_decided_on = @d::date, closed_source_url = 'https://www.lrs.lt/bandymas' WHERE bill_number = @b",
                ("d", VilniusTime.DateOf(_started)), ("b", Bill));
            var ended = await PageAsync(member, News);
            Entries(ended, "news-").Count(e => e.StartsWith("news-closed-", StringComparison.Ordinal)).ShouldBe(1);
            Entries(ended, "news-proposal-").Count.ShouldBe(1);
            ended.ShouldContain("Seimas projektą atmetė");
        }
        finally
        {
            await Database.ClearCommitteesAsync();
        }
    }

    /// <summary>Design 8.35.1, "An MP's news": the same for the MP's own account and their office, and for nobody else.</summary>
    [Fact]
    public async Task An_MPs_news_hold_the_bills_they_initiated_their_proposals_and_what_is_written_to_them()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Rūta Mockutė");
        using var _a = author;
        var (representative, _) = await Factory.MemberAsync("Tomas Atstovas");
        using var _r = representative;
        using var mp = await Factory.MpAccountAsync(MpSteps.Klevinskas);
        var (office, key, _) = await Factory.OfficeMemberAsync(mp, "Eglė Padėjėja");
        using var _o = office;
        using var _k = key;
        try
        {
            (await PageAsync(mp.Browser, News)).ShouldContain("Jūsų inicijuotų projektų");
            await Database.PrepareBillAsync(author, moderator, Bill, "against");
            await VoteAsync(Considered, _started.AddDays(-2), 80);
            var person = ("p", (object)MpSteps.Klevinskas.SeimasPersonId);
            await Database.ExecuteAsync(
                "INSERT INTO parliament.bill_initiator (bill_id, position, person_id) SELECT b.id, 1, p.id FROM parliament.bill b, parliament.person p WHERE b.number = @b AND p.seimas_person_id = @p",
                ("b", Bill), person);

            // The bill they initiated, without following it, and every organisation's position on it.
            var organisation = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
            var statement = await representative.PublishStatementAsync(Bill, organisation.Slug, "for", "Asociacija pritaria pataisai, nes ji mažina naštą šeimoms.");
            var html = await PageAsync(mp.Browser, News);
            Entries(html, "news-").ShouldBe([$"news-statement-{statement.Id:N}", $"news-voted-{Considered}"]);
            html.ShouldContain("Jūsų inicijuotas");

            // What the MP writes there themselves in an organisation's name is no news to them.
            var another = await representative.RegisterOrganisationAsync(OrganisationSteps.NewName());
            var own = await representative.PublishStatementAsync(Bill, another.Slug, "for", "Draugija pritaria pataisai, nes ji aiškesnė.");
            Entries(await PageAsync(mp.Browser, News), "news-").ShouldContain($"news-statement-{own.Id:N}");
            await Database.ExecuteAsync("UPDATE appeals.organisation_statement SET written_by_user_id = @u WHERE id = @s", ("u", await Database.UserIdAsync(mp.Email)), ("s", own.Id));
            Entries(await PageAsync(mp.Browser, News), "news-").ShouldBe([$"news-statement-{statement.Id:N}", $"news-voted-{Considered}"]);
            await Database.ExecuteAsync("DELETE FROM appeals.organisation_statement WHERE id = @s", ("s", own.Id));

            // Their proposal: what became of it, and the texts that name it.
            await Database.ExecuteAsync(
                "UPDATE parliament.bill_proposal_author SET person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = @p) WHERE proposal_id = @a", ("a", Id(1)), person);
            await Database.ExecuteAsync("UPDATE parliament.vote SET kind = 'Amendment', wording = 'Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas' WHERE id = @v", ("v", Considered));
            await Database.ExecuteAsync("INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at) VALUES (@b, 'Kitos narės pasiūlymas', 'Kas keistųsi.', 'ai', now(), now())", ("b", Id(2)));
            var argument = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
            var named = await author.CommentOkAsync("reason", argument, "Šis pasiūlymas padėtų šeimoms.", Id(1), Id(2));
            html = await PageAsync(mp.Browser, News);
            Entries(html, "news-").ShouldBe([$"news-proposal-named-{named:N}", $"news-statement-{statement.Id:N}", $"news-own-proposal-{Id(1):N}"]);
            var naming = Entry(html, $"news-proposal-named-{named:N}");
            naming.ShouldContain("Rūta Mockutė");
            naming.ShouldContain("Šis pasiūlymas padėtų šeimoms.");
            naming.ShouldContain("„Mažesnis tarifas parduodant šeimos verslą“</a>");
            naming.Split($"/seimas/{Bill}?pasiulymas=").Length.ShouldBe(2, "another's proposal it names is not the MP's news");
            Entry(html, $"news-own-proposal-{Id(1):N}").ShouldContain("Seimas pasiūlymui nepritarė.");

            // All of a text's proposals that are the MP's are named, and of the day's registered ones the first three with "more".
            var five = Enumerable.Range(3, 5).Select(n => Id(n)).ToArray();
            await ProposeAsync(five);
            await Database.ExecuteAsync(
                "UPDATE parliament.bill_proposal_author SET person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = @p) WHERE proposal_id = ANY(@ids)", ("ids", five), person);
            var namedFive = await author.CommentOkAsync("reason", argument, "Visi penki papildo vienas kitą.", five);
            var all = Entry(await PageAsync(mp.Browser, News), $"news-proposal-named-{namedFive:N}");
            five.ShouldAllBe(id => all.Contains($"pasiulymas={id:N}", StringComparison.Ordinal) || all.Contains($"pasiulymas={id}", StringComparison.Ordinal));

            // A comment under their answer; the MP's own and their office's as the MP are not news to either.
            await mp.Browser.RespondOkAsync(Bill, "against", "Pritariu tikslui, bet ne priemonei.");
            var answer = Guid.ParseExact(Entries(await PageAsync(author, News), "news-response-").ShouldHaveSingleItem()["news-response-".Length..], "N");
            var under = await author.CommentOkAsync("response", answer, "Kokią priemonę siūlytumėte?");
            html = await PageAsync(mp.Browser, News);
            Entries(html, "news-")[0].ShouldBe($"news-answer-commented-{under:N}");
            Entry(html, $"news-answer-commented-{under:N}").ShouldContain("Kokią priemonę siūlytumėte?");
            var underFive = await author.CommentOkAsync("response", answer, "O šie penki?", five);
            Entry(await PageAsync(mp.Browser, News), $"news-answer-commented-{underFive:N}").Split($"/seimas/{Bill}?pasiulymas=").Length.ShouldBe(6, "one comment, all five");
            await moderator.ActOnCommentAsync(CommentRoutes.Hide, underFive);
            html.ShouldNotContain("Pritariu tikslui, bet ne priemonei.");
            html.ShouldNotContain("Head.", Case.Sensitive, "every text is written");

            Entries(await PageAsync(office, News), "news-").ShouldBe(Entries(html, "news-"));
            var others = await PageAsync(representative, News);
            others.ShouldNotContain("Jūsų inicijuotas");
            Entries(others, "news-answer-commented-").Concat(Entries(others, "news-own-proposal-")).Concat(Entries(others, "news-proposal-named-")).ShouldBeEmpty();

            // A mention of the MP is told once, with the proposal the text names; the office member's own is news to the MP alone.
            async Task<Guid> MentionAsync(TestBrowser writer, string text, params Guid[] proposals)
            {
                using var response = await writer.PostAsync(CommentRoutes.ThreadOf("reason", argument), new CommentRequest { Text = text, ProposalIds = proposals, MpSlugs = [mp.Slug] });
                response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
                return (await response.ReadAsync<CommentCreatedResponse>()).Id;
            }

            var mention = await MentionAsync(author, "Ar Vytautas Klevinskas jį dar tobulins?", Id(1));
            var ownMention = await MentionAsync(office, "Dirbu su Seimo nariu.");
            html = await PageAsync(mp.Browser, News);
            Entries(html, "news-").Count(e => e.EndsWith($"{mention:N}", StringComparison.Ordinal)).ShouldBe(1);
            var mentioned = Entry(html, $"news-mp-mentioned-{mention:N}");
            mentioned.ShouldContain("Jus paminėjo");
            mentioned.ShouldContain("„Mažesnis tarifas parduodant šeimos verslą“</a>");
            Entries(html, "news-").ShouldContain($"news-mp-mentioned-{ownMention:N}");
            Entries(await PageAsync(office, News), "news-").ShouldNotContain($"news-mp-mentioned-{ownMention:N}");

            await moderator.ActOnCommentAsync(CommentRoutes.Hide, named);
            (await PageAsync(mp.Browser, News)).ShouldNotContain("Šis pasiūlymas padėtų šeimoms.");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }

    [Fact]
    public async Task Own_activity_is_what_stands_now_only_the_members_own_and_a_changed_side_leaves_no_trace()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        (await PageAsync(member, Own)).ShouldContain("id=\"own-none\"");

        await Database.PrepareBillAsync(member, moderator, Bill, "against");
        var argument = (await member.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
        using (var given = await member.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Id(1))))
        {
            given.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var comment = await member.CommentOkAsync("reason", argument, "Papildau savo argumentą.");
        var html = await PageAsync(member, Own);
        Bills(html).ShouldBe([Bill]);
        html.ShouldContain("Dar 1 įrašas");
        html.ShouldNotContain("home-for-", Case.Sensitive, "the sides are taken in the news and on the bill's page");
        Entries(html, "own-").Order(StringComparer.Ordinal).ShouldBe(new[] { $"own-argument-{argument:N}", $"own-comment-{comment:N}", $"own-proposal-{Id(1):N}", $"own-side-{Bill}" });
        html.ShouldContain("Prašote balsuoti prieš");
        html.ShouldContain("Mažesnis tarifas parduodant šeimos verslą");
        html.ShouldContain("Pasiūlymų pavadinimus sukūrė DI");
        var argued = Entry(html, $"own-argument-{argument:N}");
        argued.ShouldContain("Komentarai</span> <span class=\"num\">(1)</span>");
        argued.ShouldNotContain("-mark\"", Case.Sensitive, "one's own argument takes no mark from oneself, and nobody else marked it");
        argued.ShouldContain($"/seimas/{Bill}?argumentas={argument:N}#reason-{argument:D}");
        Entries(await PageAsync(other, Own), "own-").ShouldBeEmpty();

        (await member.TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var changed = await PageAsync(member, Own);
        changed.ShouldContain("Prašote balsuoti už");
        changed.ShouldNotContain("Prašote balsuoti prieš");
        Entries(changed, "own-side-").Count.ShouldBe(1);

        // "Ką seku" names the followed bill by its readable title alone, as every list does (design 8.11.2; owner, 2027-01-01).
        const string plain = "Trumpas bandomosios pataisos pavadinimas";
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET plain_title = @t WHERE bill_number = @b", ("t", plain), ("b", Bill));
        var follows = await PageAsync(member, "/veikla/sekimas");
        follows.ShouldContain(plain);
        follows.ShouldNotContain(Title);
    }

    [Fact]
    public async Task A_followed_members_argument_is_marked_in_the_news_and_the_page_says_whether_the_mark_counts()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (other, _) = await Factory.MemberAsync();
        using var _o = other;
        var (written, _, profile) = await Factory.PublicMemberAsync("Eglė Beržinytė");
        using var _w = written;
        await Database.PrepareBillAsync(written, moderator, Bill, "for");
        var argument = (await written.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
        await member.FollowMemberAsync(profile);
        await other.FollowMemberAsync(profile);
        async Task<(string, string, string)> MarkAsync(TestBrowser browser) => Mark(Entry(await PageAsync(browser, News), $"news-argument-{argument:N}"));

        (await MarkAsync(member)).ShouldBe(("button", "false", "Man svarbu · 0"));
        (await member.TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await member.SendAsync(HttpMethod.Put, AppealRoutes.EndorsementOf(argument))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await MarkAsync(member)).ShouldBe(("button", "true", "Man svarbu · 1"));
        (await MarkAsync(other)).ShouldBe(("button", "false", "Man svarbu · 1"), "nobody is shown another's mark as their own");

        // With the other side the mark stays and does not count, as on the bill's page.
        (await member.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await MarkAsync(member)).ShouldBe(("button", "true", "Man svarbu · 0"));
        (await PageAsync(member, News)).ShouldContain("Jūsų palaikymas neskaičiuojamas: prašote balsuoti prieš.");

        // An MP's own account takes no part (design 8.5.4): the numbers alone, and no sides in the bill's entry.
        using var mp = await Factory.MpAccountAsync(MpSteps.Klevinskas);
        try
        {
            await mp.Browser.FollowMemberAsync(profile);
            await mp.Browser.FollowBillAsync(Bill);
            await Database.PlanAsync(Bill, VilniusTime.DateOf(_started).AddDays(14), "adoption");
            var (element, _, words) = await MarkAsync(other);
            (element, words).ShouldBe(("button", "Man svarbu · 0"));
            var page = await PageAsync(mp.Browser, News);
            Entry(page, $"news-argument-{argument:N}").ShouldNotContain("aria-pressed");
            page.ShouldContain($"id=\"home-counts-news-bill-{Bill}\"");
            page.ShouldNotContain("home-for-");

            // A member's side is in the page as served, which is theirs alone.
            await member.FollowBillAsync(Bill);
            (await PageAsync(member, News)).ShouldContain($"id=\"home-against-news-bill-{Bill}\" aria-pressed=\"true\"");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }

        // Nothing is marked on a closed bill.
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'closed', closed_at = now() WHERE bill_number = @b", ("b", Bill));
        var closed = await PageAsync(member, News);
        closed.ShouldContain($"id=\"news-argument-{argument:N}\"");
        closed.ShouldNotContain("aria-pressed", Case.Sensitive, "nor are its sides taken");
    }

    /// <summary>A row's mark: what element it is, whether it is pressed, and its words.</summary>
    private static (string Element, string Pressed, string Words) Mark(string entry)
    {
        var mark = MarkButton().Match(entry);
        mark.Success.ShouldBeTrue(entry);
        return (mark.Groups[1].Value, mark.Groups[2].Value, WebUtility.HtmlDecode(mark.Groups[3].Value).Trim());
    }

    [GeneratedRegex("<(button|span) class=\"mark act__item num\"[^>]*?(?:aria-pressed=\"(true|false)\"[^>]*)?>.*?</svg><span>([^<]*)</span>", RegexOptions.Singleline)]
    private static partial Regex MarkButton();

    /// <summary>The newest three stand open, the rest are folded, and a page holds ten bills (design 8.35).</summary>
    [Fact]
    public async Task Older_things_of_a_bill_are_folded_and_more_bills_are_a_press_away()
    {
        var moderator = (await ModeratorAsync()).Browser;
        var (author, _) = await Factory.MemberAsync("Rūta Mockutė");
        using var _a = author;
        await Database.PrepareBillAsync(author, moderator, Bill, "against");
        var argument = (await author.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
        var (commenter, _) = await Factory.MemberAsync("Tomas Atsakantis");
        using var _c = commenter;
        var first = await commenter.CommentOkAsync("reason", argument, "Pirmas komentaras.");
        Task CopyAsync(int copies, string number) => Database.ExecuteAsync(
            $"INSERT INTO appeals.comment SELECT (jsonb_populate_record(c, jsonb_build_object('id', gen_random_uuid(), 'bill_number', {number}, 'created_at', c.created_at - n * interval '1 millisecond'))).* FROM appeals.comment c, generate_series(1, @copies) n WHERE c.id = @id",
            ("id", first), ("copies", copies));

        // The commenter is followed too: each comment is counted once.
        await author.FollowMemberAsync((await commenter.SavedProfileAsync(null, true)).ProfileId.ShouldNotBeNull());
        await CopyAsync(20, "c.bill_number");
        var html = await PageAsync(author, News);
        Entries(html, "news-").Count.ShouldBe(21);
        html.ShouldContain("Dar 18 įvykių");
        html.ShouldContain("data-older-few=\"Dar {0} įvykiai\"", Case.Sensitive, "js/lt2-fold.js counts again with these");
        Entries(html[..html.IndexOf($"id=\"news-bill-{Bill}-older\"", StringComparison.Ordinal)], "news-").Count.ShouldBe(3);
        html.ShouldNotContain("Ankstesni");
        html.ShouldNotContain("id=\"news-more\"");

        // No more than fifty of one bill: the rest are on its page.
        await CopyAsync(40, "c.bill_number");
        foreach (var (page, prefix) in new[] { (await PageAsync(author, News), "news-"), (await PageAsync(commenter, Own), "own-") })
        {
            Entries(page, prefix).Count.ShouldBe(50);
            page.ShouldContain($"<a href=\"/seimas/{Bill}\">Ankstesni – projekto puslapyje →</a>");
        }

        // Ten bills more, each with one comment, in the news of someone who follows the commenter.
        await CopyAsync(10, "c.bill_number || '-' || n");
        var (reader, _) = await Factory.MemberAsync();
        using var _r = reader;
        await reader.FollowMemberAsync((await commenter.SavedProfileAsync(null, true)).ProfileId.ShouldNotBeNull());
        html = await PageAsync(reader, News);
        Bills(html).Count.ShouldBe(10);
        Bills(html)[0].ShouldBe(Bill, "the newest thing puts a bill first");
        html.ShouldMatch("href=\"/veikla\\?rodyti=30&nuo=[0-9]+\" id=\"news-more\"");
        var all = await PageAsync(reader, News + "?rodyti=30");
        Bills(all).Count.ShouldBe(11);
        all.ShouldNotContain("id=\"news-more\"");
        var own = await PageAsync(commenter, Own);
        Bills(own).Count.ShouldBe(10);
        own.ShouldContain("href=\"/veikla/mano?rodyti=30\" id=\"own-more\"");
    }

    /// <summary>Design 8.11.2: a followed MP without a ballot did not take part, also when none of the followed has one.</summary>
    [Fact]
    public async Task A_vote_names_the_followed_MPs_also_when_none_of_them_has_a_ballot()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(Bill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        await VoteAsync(Considered, _started.AddDays(-2), 80);
        await VoteAsync(Long, _started.AddDays(-3), 66);
        async Task<string> VotedAsync(long id) => Entry(await PageAsync(member, News), $"news-voted-{id}");

        (await VotedAsync(Considered)).ShouldContain("Jonas Petraitis</a> <span class=\"choice choice--absent\">Nebalsavo</span>");
        await Database.AddBallotAsync(Long, await PetraitisAsync(), "Against");
        (await VotedAsync(Considered)).ShouldContain("Nebalsavo");
        (await VotedAsync(Long)).ShouldContain("<span class=\"choice choice--against\">Prieš</span>");

        await Database.ExecuteAsync("UPDATE parliament.vote SET is_consensus = true WHERE id = @v", ("v", Considered));
        (await VotedAsync(Considered)).ShouldNotContain("Jonas Petraitis");
        await Database.ExecuteAsync("UPDATE parliament.vote SET is_consensus = false, has_result = false WHERE id = @v", ("v", Considered));
        (await VotedAsync(Considered)).ShouldNotContain("Jonas Petraitis");
    }

    private Task<long> PetraitisAsync() =>
        Database.ScalarAsync<long>("SELECT seimas_person_id FROM parliament.person WHERE slug = @s", ("s", ReasonsToComeSteps.Petraitis));
}
