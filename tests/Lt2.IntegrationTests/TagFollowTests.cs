using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.11.9 over HTTP and through the follow job: a member follows a tag of the bills, whatever a moderator makes of it; its bills' news stand on
/// "Veikla", and come by email only once turned on, never twice to who follows the bill as well. The bills and the tags are the test's own.
/// </summary>
public sealed class TagFollowTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string News = "/veikla";
    private const string Bill = "XVP-9881";
    private const string Other = "XVP-9882";
    private const string Tag = "bandomoji_žyma";
    private const string Second = "kita_bandomoji";
    private const string Key = "bandomoji_zyma";
    private const long Vote = 99199881;
    private static readonly string[] Keys = [Key, Second, "pervadinta_bandomoji"];

    /// <summary>Midday in Vilnius of the day after tomorrow: later than anything the test's requests write.</summary>
    private readonly DateTimeOffset _noon = VilniusTime.StartOf(VilniusTime.DateOf(DateTimeOffset.UtcNow).AddDays(2)).AddHours(12);

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ForgetRhythmPassesAsync();
        var moderator = (await ModeratorAsync()).Browser;
        foreach (var bill in new[] { Bill, Other })
        {
            await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @b, @t)", ("b", bill), ("t", "Bandomoji pataisa su žyma " + bill));
            await Database.RefreshBillCardsAsync();
            using var described = await moderator.SendAsync(
                HttpMethod.Put, AppealRoutes.BillDescriptionOf(bill), new ModeratorDescriptionRequest { Description = "Projektas keičia tvarką.", PlainTitle = "Keičiama tvarka " + bill, Statement = "Bandymas." });
            described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
        }

        await TagAsync(Bill, Tag);
        await TagAsync(Other, Second);
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.RemoveVoteAsync(Vote);
        await Database.ExecuteAsync("DELETE FROM notify.follow WHERE kind = 'tag' AND key = ANY(@keys); DELETE FROM appeals.tag_rename", ("keys", Keys));
        foreach (var bill in new[] { Bill, Other })
        {
            await Database.UnplanAsync(bill);
            await Database.ForgetEventsAsync(bill);
            await Database.UnfollowBillAsync(bill);
            await Database.FreeBillAsync(bill);
            await Database.DeleteBillsAsync(bill);
        }

        Fresh();
    }

    private void Fresh() => Factory.Services.GetRequiredService<IMemoryCache>().Remove(Lt2.Appeals.Application.TaggedBills.CacheKey);

    private async Task TagAsync(string bill, params string[] tags)
    {
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET tags = @t, tags_by = 'moderator' WHERE bill_number = @b", ("t", tags), ("b", bill));
        Fresh();
    }

    private Task RegisterAsync(string bill, DateOnly day) => Database.ExecuteAsync("UPDATE parliament.bill SET registered_on = @d WHERE number = @b", ("d", day), ("b", bill));

    private Task VoteAsync(DateTimeOffset at) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result, "for", against, abstain)
        SELECT @v, v.agenda_item_id, b.id, @at, 'Pritarta', 'StageResult', 'Consideration', false, true, 74, 44, 10 FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
        INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
        """, ("b", Bill), ("v", Vote), ("at", at.UtcDateTime));

    private async Task RunAtAsync(DateTimeOffset now)
    {
        Fresh();
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFollows>().RunAsync(now, TestContext.Current.CancellationToken);
    }

    private async Task<int> RenameAsync(string tag, string? to)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var renamed = await scope.ServiceProvider.GetRequiredService<ITagModeration>().RenameAsync(
            tag, to, new StaffActor(Guid.NewGuid(), "moderator", null), TestContext.Current.CancellationToken);
        Fresh();
        return renamed.Value;
    }

    private static async Task<HttpStatusCode> FollowAsync(TestBrowser browser, string tag, bool follow = true)
    {
        using var answer = await browser.SendAsync(follow ? HttpMethod.Put : HttpMethod.Delete, FollowRoutes.TagOf(tag));
        return answer.StatusCode;
    }

    private static async Task SetAsync(TestBrowser browser, NoticeSettingsRequest change)
    {
        using var set = await browser.SendAsync(HttpMethod.Put, FollowRoutes.Notices, change);
        set.StatusCode.ShouldBe(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync());
    }

    private static Task<MyTagsResponse> MineAsync(TestBrowser browser) => browser.GetJsonAsync<MyTagsResponse>(FollowRoutes.MyTags);

    private static async Task<List<string>> FollowedAsync(TestBrowser browser) => (await MineAsync(browser)).Followed.Select(t => t.Tag).ToList();

    private static async Task<string> PageAsync(TestBrowser browser, string path) =>
        WebUtility.HtmlDecode(await browser.Client.GetStringAsync(path, TestContext.Current.CancellationToken));

    [Fact]
    public async Task A_member_follows_a_tag_however_it_is_typed_and_it_goes_with_the_account()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        (await MineAsync(member)).All.Single(t => t.Tag == Tag).Open.ShouldBe(1);
        (await FollowAsync(member, "#Bandomoji zyma")).ShouldBe(HttpStatusCode.NoContent);
        (await FollowAsync(member, Tag)).ShouldBe(HttpStatusCode.NoContent, "again changes nothing");
        (await FollowAsync(member, "nera_tokios_zymos")).ShouldBe(HttpStatusCode.NotFound);

        var mine = await MineAsync(member);
        mine.Followed.ShouldBe([new TagResponse(Tag, 1)]);
        mine.Suggested.ShouldNotContain(t => t.Tag == Tag);
        (await member.GetJsonAsync<FollowingResponse>(FollowRoutes.MineOneOf("tag", "#" + Tag))).Following.ShouldBeTrue();
        (await member.Client.GetStringAsync(ApiRoutes.Me.Export)).ShouldContain(Key, customMessage: "theirs to take along");

        using var visitor = Factory.NewBrowser();
        (await FollowAsync(visitor, Tag)).ShouldBe(HttpStatusCode.Unauthorized);
        using (var refused = await visitor.Client.GetAsync(FollowRoutes.MyTags, TestContext.Current.CancellationToken))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await FollowAsync(member, Tag, follow: false)).ShouldBe(HttpStatusCode.NoContent);
        (await FollowedAsync(member)).ShouldBeEmpty();
        await FollowAsync(member, Tag);
        var user = await Database.UserIdAsync(email);
        await member.DeleteAccountAsync();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.follow WHERE user_id = @u", ("u", user))).ShouldBe(0);
    }

    [Fact]
    public async Task Tags_are_suggested_from_the_bills_a_member_follows()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(Bill);
        (await MineAsync(member)).Suggested.Select(t => t.Tag).ShouldBe([Tag]);
        await FollowAsync(member, Tag);
        (await MineAsync(member)).Suggested.ShouldNotContain(t => t.Tag == Tag);
    }

    /// <summary>A follow goes where a moderator takes the tag: to its new name, into the tag it was merged with, or away with it.</summary>
    [Fact]
    public async Task A_follow_moves_with_a_renamed_or_merged_tag_and_ends_with_a_removed_one()
    {
        var (one, _) = await Factory.MemberAsync();
        using var _o = one;
        var (both, _) = await Factory.MemberAsync();
        using var _b = both;
        await FollowAsync(one, Tag);
        await FollowAsync(both, Tag);
        await FollowAsync(both, Second);

        (await RenameAsync(Tag, "pervadinta_bandomoji")).ShouldBe(1);
        (await FollowedAsync(one)).ShouldBe(["pervadinta_bandomoji"]);
        (await RenameAsync("pervadinta_bandomoji", Second)).ShouldBe(1);
        (await FollowedAsync(one)).ShouldBe([Second]);
        (await FollowedAsync(both)).ShouldBe([Second], "once, though they followed both");
        (await RenameAsync(Second, null)).ShouldBe(2);
        (await FollowedAsync(one)).ShouldBeEmpty();
        (await FollowedAsync(both)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_news_of_the_bills_with_a_followed_tag_say_by_which_and_can_be_put_away()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var (stranger, _) = await Factory.MemberAsync();
        using var _s = stranger;
        await RegisterAsync(Bill, VilniusTime.DateOf(DateTimeOffset.UtcNow).AddDays(-5));
        await VoteAsync(DateTimeOffset.UtcNow.AddHours(-2));
        await FollowAsync(member, Tag);

        var html = await PageAsync(member, News);
        html.ShouldContain($"id=\"news-voted-{Vote}\"");
        html.ShouldContain($"id=\"news-registered-{Bill}\"");
        html.ShouldContain($"id=\"by-tags-{Bill}\"");
        html.ShouldContain($"id=\"follow-{Bill}\"");
        (await PageAsync(stranger, News)).ShouldNotContain($"id=\"news-voted-{Vote}\"");

        // Followed itself, it is the person's own bill: no reason is needed, and its registration is not news.
        await member.FollowBillAsync(Bill);
        html = await PageAsync(member, News);
        html.ShouldContain($"id=\"news-voted-{Vote}\"");
        html.ShouldNotContain($"id=\"by-tags-{Bill}\"");
        html.ShouldNotContain($"id=\"news-registered-{Bill}\"");

        // "Man neaktualu" on one of a tag's bills.
        await Database.UnfollowBillAsync(Bill);
        using (var hidden = await member.SendAsync(HttpMethod.Put, ApiRoutes.Me.SimilarHiddenOf(Bill)))
        {
            hidden.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await PageAsync(member, News)).ShouldNotContain($"id=\"news-voted-{Vote}\"");
    }

    [Fact]
    public async Task Emails_about_a_tags_bills_come_only_once_turned_on_and_never_twice_to_who_follows_the_bill()
    {
        var (quiet, quietEmail) = await Factory.MemberAsync();
        using var _q = quiet;
        var (told, toldEmail) = await Factory.MemberAsync();
        using var _t = told;
        var (own, ownEmail) = await Factory.MemberAsync();
        using var _o = own;
        foreach (var member in new[] { quiet, told, own })
        {
            await FollowAsync(member, Tag);
        }

        await own.FollowBillAsync(Bill);
        var held = await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices);
        (held.TagNew, held.TagSeimas).ShouldBe((false, false));
        await SetAsync(told, new NoticeSettingsRequest { TagNew = true, TagSeimas = true });
        await SetAsync(own, new NoticeSettingsRequest { TagNew = true, TagSeimas = true });

        await RegisterAsync(Bill, VilniusTime.DateOf(_noon));
        await VoteAsync(_noon.AddMinutes(-30));
        await RunAtAsync(_noon);
        await RunAtAsync(_noon.AddMinutes(15));

        using (var registered = JsonDocument.Parse(await Database.NoticesAsync(MessageKinds.FollowTagBillEmail, toldEmail)))
        {
            var bill = registered.RootElement.EnumerateArray().ShouldHaveSingleItem();
            bill.GetProperty("billNumber").GetString().ShouldBe(Bill);
            bill.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ShouldBe([Tag]);
        }

        using (var voted = JsonDocument.Parse(await Database.NoticesAsync(MessageKinds.FollowVotedEmail, toldEmail)))
        {
            voted.RootElement.EnumerateArray().ShouldHaveSingleItem().GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ShouldBe([Tag]);
        }

        (await Database.InboxAsync(quietEmail)).ShouldNotContain(m => m.Kind.Contains("follow", StringComparison.Ordinal) || m.Kind == MessageKinds.GatheredNoticesEmail);
        using (var voted = JsonDocument.Parse(await Database.NoticesAsync(MessageKinds.FollowVotedEmail, ownEmail)))
        {
            var one = voted.RootElement.EnumerateArray().ShouldHaveSingleItem("as the bill's follower alone");
            (one.TryGetProperty("tags", out var tags) && tags.ValueKind != JsonValueKind.Null).ShouldBeFalse();
        }

        (await Database.EmailsAsync(MessageKinds.FollowTagBillEmail, ownEmail)).ShouldBe(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.bill_event WHERE bill_number = @b AND kind = 'registered'", ("b", Bill))).ShouldBe(1);
    }

    /// <summary>A bill registered before the follow is on the tag's list already; one known with its tag some days after it was registered is still told.</summary>
    [Fact]
    public async Task A_bill_is_told_when_its_tag_comes_days_later_but_not_one_from_before_the_follow()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await FollowAsync(member, Tag);
        await FollowAsync(member, Second);
        await SetAsync(member, new NoticeSettingsRequest { TagNew = true });
        await TagAsync(Bill);
        await RegisterAsync(Bill, VilniusTime.DateOf(_noon));
        await RegisterAsync(Other, VilniusTime.DateOf(DateTimeOffset.UtcNow).AddDays(-1));
        await RunAtAsync(_noon);
        (await Database.EmailsAsync(MessageKinds.FollowTagBillEmail, email)).ShouldBe(0);

        await TagAsync(Bill, Tag);
        await RunAtAsync(_noon.AddDays(3));
        (await Database.EmailsAsync(MessageKinds.FollowTagBillEmail, email)).ShouldBe(1);
    }
}
