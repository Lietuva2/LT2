using System.Net;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications.Follows;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.35.4 over HTTP: what stood on a member's screen is kept by what it said then, within a limit that new things always fit in, and never for an
/// account that is gone; and 8.35.1: a text in an MP's name is no news to those who speak for them, however it reaches them.
/// </summary>
public sealed partial class NewsSeenTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9874";
    private const string News = "/veikla";

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa, kurios tekstai taisomi')", ("bill", Bill));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.ForgetEventsAsync(Bill);
        await Database.UnfollowBillAsync(Bill);
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
    }

    private static async Task<string> PageAsync(TestBrowser browser) =>
        WebUtility.HtmlDecode(await browser.Client.GetStringAsync(News, TestContext.Current.CancellationToken));

    private static List<Guid> Unseen(string html) => UnseenCodes().Matches(html).SelectMany(m => m.Groups[1].Value.Split(' ')).Select(Guid.Parse).ToList();

    [GeneratedRegex("data-news=\"([^\"]+)\"")]
    private static partial Regex UnseenCodes();

    private static List<Guid> Texts(string html) => TextIds().Matches(html).Select(m => Guid.Parse(m.Groups[1].Value)).ToList();

    [GeneratedRegex("<li class=\"feed__event\" id=\"news-[a-z-]+-([0-9a-f]{32})\"")]
    private static partial Regex TextIds();

    private static Task<HttpResponseMessage> SeeAsync(TestBrowser browser, params IEnumerable<Guid> codes) =>
        browser.PostAsync(ApiRoutes.Me.NewsSeen, new NewsSeenRequest { Codes = codes.ToList() });

    private static async Task SeenAsync(TestBrowser browser, params IEnumerable<Guid> codes)
    {
        using var seen = await SeeAsync(browser, codes);
        seen.StatusCode.ShouldBe(HttpStatusCode.NoContent, await seen.Content.ReadAsStringAsync());
    }

    private Task<long> KeptAsync(Guid user) => Database.ScalarAsync<long>("SELECT count(*) FROM notify.news_seen WHERE user_id = @u", ("u", user));

    /// <summary>A telling on its way while the account is deleted, whichever of the two comes first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_seen_is_left_of_a_deleted_account(bool toldFirst)
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        var user = await Database.UserIdAsync(email);
        await SeenAsync(member, Guid.NewGuid());
        (await KeptAsync(user)).ShouldBe(1);

        var key = NewsSeenStore.PersonLock(user);
        await using var held = await Database.HoldLockAsync(key);
        Task<HttpResponseMessage> Tell() => SeeAsync(member, Guid.NewGuid());
        Task<HttpResponseMessage> Delete() => member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.Root);
        // Its session is asked before the lock, so a telling that waits is let in though the account goes before it.
        var first = toldFirst ? Tell() : Delete();
        await Database.WaitingForLockAsync(key, first);
        var second = toldFirst ? Delete() : Tell();
        await Database.WaitingForLockAsync(key, second, 2);
        first.IsCompleted.ShouldBeFalse();
        second.IsCompleted.ShouldBeFalse("both wait for the person's lock");
        await held.ReleaseAsync();

        using var one = await first;
        using var two = await second;
        one.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        two.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await KeptAsync(user)).ShouldBe(0);
    }

    [Fact]
    public async Task An_edited_text_is_unread_in_both_places_until_what_it_says_now_was_seen()
    {
        var (author, _, profileId) = await Factory.PublicMemberAsync("Rūta Mockutė");
        using var _a = author;
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowMemberAsync(profileId);
        await member.FollowBillAsync(Bill);

        async Task<Guid> WriteAsync(string text)
        {
            using var written = await author.WriteReasonAsync(Bill, "for", text);
            written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
            return (await written.ReadAsync<ReasonCreatedResponse>()).Id;
        }

        async Task EditAsync(Guid id, string text)
        {
            using var saved = await author.SendAsync(HttpMethod.Put, AppealRoutes.ReasonOf(id), new ReasonRequest { Side = "for", Text = text });
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        }

        async Task<BillSeenResponse> OpenAsync()
        {
            using var opened = await member.PostAsync(ApiRoutes.Me.BillSeenOf(Bill));
            return (await opened.ReadAsync<BillSeenResponse>())!;
        }

        async Task<int> CountAsync() => (await member.GetJsonAsync<MyBillsResponse>(ApiRoutes.Me.Bills + "?numbers=" + Bill)).Bills.Single().New?.Reasons ?? 0;
        async Task<Guid?> ShownAsync(Guid id) => (await member.AllReasonsAsync(Bill)).Single(r => r.Id == id).Revision;

        var (earlier, later) = (await WriteAsync("Pirmas argumentas, kurį autorė taisys."), await WriteAsync("Antras argumentas, kurio ji netaisys."));
        var html = await PageAsync(member);
        Texts(html).ShouldBe([later, earlier]);
        (await OpenAsync()).Watch.ShouldAllBe(w => w.Revision == null);
        (await ShownAsync(earlier)).ShouldBeNull();
        var before = Unseen(html);
        await SeenAsync(member, before);
        Unseen(await PageAsync(member)).ShouldBeEmpty();
        (await CountAsync()).ShouldBe(0);

        // Edited: unread in the news, on the bill's page and in the lists; its place, by when it was made public, is the same.
        await EditAsync(earlier, "Pirmas argumentas po taisymo.");
        html = await PageAsync(member);
        Texts(html).ShouldBe([later, earlier]);
        var watched = (await OpenAsync()).Watch.ShouldHaveSingleItem();
        watched.Id.ShouldBe(earlier);
        watched.Revision.ShouldNotBeNull().ShouldBe((await ShownAsync(earlier)).ShouldNotBeNull());
        Unseen(html).ShouldBe(watched.Codes);
        (await CountAsync()).ShouldBe(1);

        // A page opened before the edit tells what it showed, late.
        await SeenAsync(member, before);
        Unseen(await PageAsync(member)).ShouldBe(watched.Codes);
        (await OpenAsync()).Watch.ShouldHaveSingleItem();
        (await CountAsync()).ShouldBe(1);

        // Edited once more before the first edit is told.
        await EditAsync(earlier, "Pirmas argumentas po antro taisymo.");
        await SeenAsync(member, watched.Codes);
        var now = (await OpenAsync()).Watch.ShouldHaveSingleItem();
        now.Revision.ShouldNotBe(watched.Revision);
        Unseen(await PageAsync(member)).ShouldBe(now.Codes);

        // Read on the bill's page, it is read in the news.
        await SeenAsync(member, now.Codes);
        Unseen(await PageAsync(member)).ShouldBeEmpty();
        (await OpenAsync()).Watch.ShouldBeEmpty();
        (await CountAsync()).ShouldBe(0);
    }

    /// <summary>The code of the text itself can be the oldest kept and go; what it says now still was seen.</summary>
    [Fact]
    public async Task An_edited_text_stays_read_when_only_what_it_says_now_is_still_kept()
    {
        var (author, _, profileId) = await Factory.PublicMemberAsync("Rūta Mockutė");
        using var _a = author;
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowMemberAsync(profileId);
        await member.FollowBillAsync(Bill);
        using var written = await author.WriteReasonAsync(Bill, "for", "Argumentas, kurį autorė taisys.");
        var id = (await written.ReadAsync<ReasonCreatedResponse>()).Id;
        async Task EditAsync(string text)
        {
            using var saved = await author.SendAsync(HttpMethod.Put, AppealRoutes.ReasonOf(id), new ReasonRequest { Side = "for", Text = text });
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        }

        async Task<IReadOnlyList<WatchedTextResponse>> WatchedAsync()
        {
            using var opened = await member.PostAsync(ApiRoutes.Me.BillSeenOf(Bill));
            return (await opened.ReadAsync<BillSeenResponse>())!.Watch;
        }

        var stable = Unseen(await PageAsync(member)).ShouldHaveSingleItem();
        await EditAsync("Argumentas po taisymo.");
        await SeenAsync(member, Unseen(await PageAsync(member)));
        await Database.ExecuteAsync("DELETE FROM notify.news_seen WHERE user_id = @u AND code = @c", ("u", await Database.UserIdAsync(email)), ("c", stable));

        Unseen(await PageAsync(member)).ShouldBeEmpty();
        (await WatchedAsync()).ShouldBeEmpty();

        await EditAsync("Argumentas po antro taisymo.");
        Unseen(await PageAsync(member)).ShouldNotBeEmpty();
        (await WatchedAsync()).ShouldHaveSingleItem().Id.ShouldBe(id);
    }

    [Fact]
    public async Task At_the_limit_what_is_told_now_always_fits_and_the_oldest_goes()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        var user = await Database.UserIdAsync(email);
        Task FillAsync(int count) => Database.ExecuteAsync(
            "DELETE FROM notify.news_seen WHERE user_id = @u; INSERT INTO notify.news_seen (user_id, code, seen_at) SELECT @u, md5('veikla' || n)::uuid, now() - interval '1 day' - n * interval '1 second' FROM generate_series(1, @n) n",
            ("u", user), ("n", count));
        Task<Guid> CodeAsync(int n) => Database.ScalarAsync<Guid>("SELECT md5('veikla' || @n)::uuid", ("n", n));
        Task<bool> HasAsync(Guid code) => Database.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM notify.news_seen WHERE user_id = @u AND code = @c)", ("u", user), ("c", code));

        // What an edited text says now, while the text itself is among the kept, and the oldest of them.
        await FillAsync(NewsSeenRules.MostKept);
        var (oldest, edited) = (await CodeAsync(NewsSeenRules.MostKept), Guid.NewGuid());
        await SeenAsync(member, oldest, edited);
        (await HasAsync(edited)).ShouldBeTrue();
        (await HasAsync(oldest)).ShouldBeTrue("it was told just now");
        (await HasAsync(await CodeAsync(NewsSeenRules.MostKept - 1))).ShouldBeFalse();
        (await KeptAsync(user)).ShouldBe(NewsSeenRules.MostKept);

        foreach (var knownFirst in new[] { true, false })
        {
            await FillAsync(NewsSeenRules.MostKept - 1);
            var (known, added) = (await CodeAsync(1), Guid.NewGuid());
            await SeenAsync(member, knownFirst ? [known, added] : [added, known]);
            (await HasAsync(known)).ShouldBeTrue();
            (await HasAsync(added)).ShouldBeTrue("a known one takes no room");
            (await KeptAsync(user)).ShouldBe(NewsSeenRules.MostKept);
        }
    }

    [Fact]
    public async Task A_comment_in_an_MPs_name_is_no_news_to_any_of_their_accounts_and_still_is_to_others_it_mentions()
    {
        using var mp = await Factory.MpAccountAsync(MpSteps.Gluosnis);
        var (writing, writingKey, _) = await Factory.OfficeMemberAsync(mp, "Eglė Padėjėja");
        using var _w = writing;
        using var _wk = writingKey;
        var (reading, readingKey, _) = await Factory.OfficeMemberAsync(mp, "Tomas Padėjėjas");
        using var _r = reading;
        using var _rk = readingKey;
        var (other, _, otherProfile) = await Factory.PublicMemberAsync("Rūta Mockutė");
        using var _o = other;
        try
        {
            await Database.PrepareBillAsync(other, (await ModeratorAsync()).Browser, Bill, "for");
            var response = (await mp.Browser.RespondOkAsync(Bill, "for", "Balsuosiu už.")).Id;
            var readingProfile = (await reading.SavedProfileAsync(null, true)).ProfileId.ShouldNotBeNull();

            async Task<Guid> CommentAsync(TestBrowser writer, string kind, Guid on, string text, string[] people)
            {
                using var written = await writer.PostAsync(CommentRoutes.ThreadOf(kind, on), new CommentRequest { Text = text, ProfileIds = people });
                written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
                return (await written.ReadAsync<CommentCreatedResponse>()).Id;
            }

            var comment = await CommentAsync(writing, "response", response, "Patikslinu atsakymą.", [readingProfile, otherProfile]);
            (await other.ThreadAsync("response", response)).Items.Single(c => c.Id == comment).Author.Voice.ShouldBe("mp");

            foreach (var own in new[] { mp.Browser, writing, reading })
            {
                Texts(await PageAsync(own)).ShouldNotContain(comment);
            }

            Texts(await PageAsync(other)).ShouldContain(comment);

            // What another person writes of the office member is their news.
            var argument = (await other.RecordAsync(Bill)).Reasons.ShouldHaveSingleItem().Id;
            var theirs = await CommentAsync(other, "reason", argument, "Ačiū padėjėjui.", [readingProfile]);
            Texts(await PageAsync(reading)).ShouldContain(theirs);
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
        }
    }
}
