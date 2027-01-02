using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.34: phone notifications over HTTP, through the follow job and through the worker's sender. The devices are the
/// person's own; a run writes at most one notification a device, by day only, whatever the emails are set to; what is sent can be
/// read by that browser alone; a push service's answer decides what happens to the message and the device. The job runs at
/// moments of a week of this class's own (<see cref="ReasonsToComeSteps.MondayInWeeks"/> 91).
/// </summary>
public sealed class PhoneNoticeTests(DatabaseFixture database) : ApiTest(database)
{
    private const string VotedBill = AppealSteps.TaxBill;
    private const string PlannedBill = AppealSteps.SecondBill;

    private static readonly string PrivateKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static readonly Lock Gate = new();
    private static SharedFactory<PushFactory>? _push;

    private static readonly DateOnly Monday = ReasonsToComeSteps.MondayInWeeks(91);

    private static DateTimeOffset At(int hour, int minute = 0, int day = 1) => VilniusTime.StartOf(Monday.AddDays(day)).AddHours(hour).AddMinutes(minute);

    /// <summary>A site with the push key and its address, as a deployment has them.</summary>
    private PushFactory Site
    {
        get
        {
            lock (Gate)
            {
                _push ??= new SharedFactory<PushFactory>(() => new PushFactory(Database, PrivateKey));
            }

            return _push.Take();
        }
    }

    private static async Task<PhoneNoticesResponse> MineAsync(TestBrowser browser) => await browser.GetJsonAsync<PhoneNoticesResponse>(PhoneNoticeRoutes.Mine);

    private static async Task TurnOnAsync(TestBrowser browser, Phone phone)
    {
        using var added = await browser.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, phone.Request);
        added.StatusCode.ShouldBe(HttpStatusCode.NoContent, await added.Content.ReadAsStringAsync());
    }

    private async Task RunAtAsync(DateTimeOffset now)
    {
        await using var scope = Site.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFollows>().RunAsync(now, TestContext.Current.CancellationToken);
    }

    /// <summary>What waits to go to the phone, oldest first, without its welcome.</summary>
    private async Task<List<JsonElement>> WaitingAsync(Phone phone)
    {
        using var rows = JsonDocument.Parse(await Database.ScalarAsync<string>(
            "SELECT coalesce(json_agg(payload::json->'notification' ORDER BY created_at, id), '[]'::json)::text FROM notify.push_message WHERE device_id = @d", ("d", phone.Id)) ?? "[]");
        return rows.RootElement.EnumerateArray().Where(n => n.GetProperty("title").GetString() != "Pranešimai įjungti").Select(n => n.Clone()).ToList();
    }

    private async Task<(TestBrowser Browser, string Email, Phone Phone)> FollowerAsync(params string[] bills)
    {
        var (browser, email) = await Site.MemberAsync();
        foreach (var bill in bills)
        {
            await browser.FollowBillAsync(bill);
        }

        await Database.AgeFollowsAsync(email, TimeSpan.FromDays(400));
        var phone = new Phone();
        await TurnOnAsync(browser, phone);
        return (browser, email, phone);
    }

    private async Task<DateTime> StartAsync()
    {
        await Database.ForgetEventsAsync(VotedBill);
        await Database.ForgetEventsAsync(PlannedBill);
        await Database.UnplanAsync(PlannedBill);
        await Database.ForgetRhythmPassesAsync();
        return await Database.MoveVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, At(9));
    }

    private async Task EndAsync(DateTime vote)
    {
        await Database.RestoreVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, vote);
        await Database.UnplanAsync(PlannedBill);
        await Database.ForgetEventsAsync(VotedBill);
        await Database.ForgetEventsAsync(PlannedBill);
        await Database.ForgetRhythmPassesAsync();
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    [Fact]
    public async Task A_member_turns_them_on_and_off_in_their_own_browsers_only_and_the_address_is_never_answered()
    {
        using (var visitor = Site.NewBrowser())
        {
            (await visitor.Client.GetAsync(PhoneNoticeRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await visitor.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, new Phone().Request)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await visitor.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf("aa"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var (other, _) = await Site.MemberAsync(consent: false);
        using var _o = other;
        var mine = await MineAsync(member);
        Base64Url.DecodeFromChars(mine.PublicKey!).Length.ShouldBe(65);
        mine.Devices.ShouldBeEmpty();

        var phone = new Phone();
        await TurnOnAsync(member, phone);
        await TurnOnAsync(member, phone);
        using (var raw = await member.Client.GetAsync(PhoneNoticeRoutes.Mine))
        {
            var json = await raw.Content.ReadAsStringAsync();
            json.ShouldNotContain("web.push.apple.com");
            json.ShouldNotContain(phone.Request.Auth);
            raw.Headers.CacheControl!.NoStore.ShouldBeTrue();
        }

        var device = (await MineAsync(member)).Devices.ShouldHaveSingleItem("the same browser again is the same device");
        (device.Id, device.Service).ShouldBe((phone.Id, "apple"));
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id))).ShouldBe(1, "one welcome");

        // Another member cannot remove it, and turning the same browser on for them moves it to them alone.
        (await other.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf(phone.Id))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await MineAsync(member)).Devices.Count.ShouldBe(1);
        await TurnOnAsync(other, phone);
        (await MineAsync(member)).Devices.ShouldBeEmpty();
        (await MineAsync(other)).Devices.Count.ShouldBe(1);

        (await other.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf(phone.Id))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await MineAsync(other)).Devices.ShouldBeEmpty();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id))).ShouldBe(0, "what waited goes with it");
    }

    [Fact]
    public async Task A_subscription_at_an_unknown_push_service_or_with_wrong_keys_is_refused_and_a_site_without_a_key_offers_nothing()
    {
        var (member, email) = await Site.MemberAsync(consent: false);
        using var _m = member;
        foreach (var address in new[] { "https://wns2-db5p.notify.windows.com/w/?token=x", "https://postgres/", "" })
        {
            using var refused = await member.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, new Phone().Request with { Endpoint = address });
            await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "push.browser-unsupported");
        }

        using (var refused = await member.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, new Phone().Request with { P256dh = "AAAA" }))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "push.subscription-invalid");
        }

        // Design 8.34.1: the phone's choices are on the page only once some device is on.
        var off = await member.Client.GetStringAsync("/paskyra/pranesimai");
        off.ShouldContain("id=\"phone-notices\"");
        off.ShouldContain("id=\"notice-voted\"");
        off.ShouldNotContain("id=\"phone-notice-voted\"");
        var phone = new Phone();
        await TurnOnAsync(member, phone);
        (await member.Client.GetStringAsync("/paskyra/pranesimai")).ShouldContain("id=\"phone-notice-voted\"");
        (await member.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf(phone.Id))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await member.Client.GetStringAsync("/paskyra/pranesimai")).ShouldNotContain("id=\"phone-notice-voted\"");

        var (elsewhere, _) = await Factory.MemberAsync(consent: false);
        using var _e = elsewhere;
        (await MineAsync(elsewhere)).PublicKey.ShouldBeNull();
        (await elsewhere.Client.GetStringAsync("/paskyra/pranesimai")).ShouldNotContain("id=\"phone-notices\"");
        using var none = await elsewhere.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, new Phone().Request);
        await none.ShouldBeProblemAsync(HttpStatusCode.Conflict, "push.not-offered");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_device WHERE user_id = @u", ("u", await Database.UserIdAsync(email)))).ShouldBe(0);
    }

    [Fact]
    public async Task An_eleventh_device_replaces_the_oldest()
    {
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var phones = Enumerable.Range(0, 11).Select(_ => new Phone()).ToList();
        foreach (var phone in phones)
        {
            await TurnOnAsync(member, phone);
        }

        (await MineAsync(member)).Devices.Select(d => d.Id).ShouldBe(phones.Skip(1).Select(p => p.Id));
    }

    [Fact]
    public async Task A_vote_is_told_once_on_every_phone_whatever_the_emails_are_set_to_and_opens_the_vote()
    {
        var vote = await StartAsync();
        try
        {
            var (member, email, phone) = await FollowerAsync(VotedBill);
            using var _m = member;
            var second = new Phone();
            await TurnOnAsync(member, second);
            (await member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = false, Voted = false, Statements = false, Responses = false, Members = false, Comments = false }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var (stranger, _, strangers) = await FollowerAsync();
            using var _s = stranger;

            await RunAtAsync(At(10));
            await RunAtAsync(At(10, 15));
            foreach (var one in new[] { phone, second })
            {
                var told = (await WaitingAsync(one)).ShouldHaveSingleItem();
                told.GetProperty("title").GetString()!.ShouldStartWith("Seimas balsavo: už ");
                told.GetProperty("body").GetString()!.ShouldStartWith(VotedBill + " · ");
                told.GetProperty("navigate").GetString().ShouldBe($"{PushFactory.Address}/seimas/balsavimai/{ReasonsToComeSteps.TaxConsiderationVote}");
                told.GetRawText().ShouldNotContain(email);
            }

            (await WaitingAsync(strangers)).ShouldBeEmpty("does not follow the bill");
            (await Database.InboxAsync(email)).ShouldNotContain(m => m.Kind == MessageKinds.FollowVotedEmail, "the email is switched off");
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    [Fact]
    public async Task What_a_run_finds_comes_together_and_nothing_goes_at_night()
    {
        var vote = await StartAsync();
        try
        {
            var (member, _, phone) = await FollowerAsync(VotedBill, PlannedBill);
            using var _m = member;
            await Database.MoveVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, At(22, 5));
            await RunAtAsync(At(22, 7));
            (await WaitingAsync(phone)).ShouldBeEmpty("after ten in the evening");
            await Database.PlanAsync(PlannedBill, Monday.AddDays(9), "adoption");
            await RunAtAsync(At(7, 52, day: 2));
            (await WaitingAsync(phone)).ShouldBeEmpty("before eight");

            await RunAtAsync(At(8, 7, day: 2));
            var told = (await WaitingAsync(phone)).ShouldHaveSingleItem("one notification for both");
            told.GetProperty("title").GetString().ShouldBe("Naujienos apie projektus: 2");
            told.GetProperty("body").GetString()!.ShouldContain($"{PlannedBill}: Planuojama ");
            told.GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + "/");
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    [Fact]
    public async Task A_planned_date_that_keeps_moving_is_told_once_a_day()
    {
        var vote = await StartAsync();
        try
        {
            var (member, _, phone) = await FollowerAsync(PlannedBill);
            using var _m = member;
            await Database.PlanAsync(PlannedBill, Monday.AddDays(9), "adoption");
            await RunAtAsync(At(10));
            await Database.PlanAsync(PlannedBill, Monday.AddDays(10), "adoption");
            await RunAtAsync(At(11));
            (await WaitingAsync(phone)).ShouldHaveSingleItem("the date moved again the same day");
            await RunAtAsync(At(8, 7, day: 2));
            var told = await WaitingAsync(phone);
            told.Count.ShouldBe(2);
            told[1].GetProperty("title").GetString()!.ShouldStartWith("Perkelta: planuojama " + Monday.AddDays(10).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    /// <summary>Design 8.34.1 (owner, 2026-12-29): each kind has a tick for the phone and one for emails, and neither says anything about the other.</summary>
    [Fact]
    public async Task What_a_phone_shows_is_chosen_by_kind_apart_from_the_emails_and_a_stop_link_leaves_it()
    {
        var vote = await StartAsync();
        try
        {
            var (member, email, phone) = await FollowerAsync(VotedBill, PlannedBill);
            using var _m = member;
            async Task SetAsync(NoticeSettingsRequest request) => (await member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, request)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            async Task<NoticeSettingsResponse> NowAsync() => await member.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices);
            (await NowAsync()).Phone.ShouldBe(new PhoneNoticeKinds(), "all on at first");

            var chosen = new PhoneNoticeKinds(Voted: false);
            await SetAsync(new NoticeSettingsRequest { Planned = false, Phone = new PhoneNoticesChange(Voted: false) });
            (await NowAsync()).ShouldSatisfyAllConditions(n => n.Phone.ShouldBe(chosen), n => n.Voted.ShouldBeTrue(), n => n.Planned.ShouldBeFalse());
            await SetAsync(new NoticeSettingsRequest { Planned = false });
            (await NowAsync()).Phone.ShouldBe(chosen, "not named, not changed");

            await Database.PlanAsync(PlannedBill, Monday.AddDays(9), "adoption");
            await RunAtAsync(At(10));
            (await WaitingAsync(phone)).ShouldHaveSingleItem().GetProperty("title").GetString()!.ShouldStartWith("Planuojama ");
            (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, email)).ShouldBe(1);
            (await Database.EmailsAsync(MessageKinds.FollowPlannedEmail, email)).ShouldBe(0);

            var token = (await Database.InboxAsync(email)).Last(m => m.Kind == MessageKinds.FollowVotedEmail).Payload.GetProperty("stopToken").GetString()!;
            using var mailProgram = new HttpRequestMessage(HttpMethod.Post, NoticeStopRoutes.StopOf(token)) { Content = new FormUrlEncodedContent([new("List-Unsubscribe", "One-Click")]) };
            using var visitor = Site.NewBrowser();
            (await visitor.Client.SendAsync(mailProgram)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await NowAsync()).ShouldSatisfyAllConditions(n => n.Voted.ShouldBeFalse(), n => n.Phone.ShouldBe(chosen, "the link stops emails"));

            using var export = JsonDocument.Parse(await member.Client.GetStringAsync(ApiRoutes.Me.Export));
            export.RootElement.GetRawText().ShouldContain("\"phone\"");
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    /// <summary>Design 8.11.9: a tag's bills come to the phone by ticks of their own, off at first and whatever the emails' are.</summary>
    [Fact]
    public async Task A_tags_bills_are_told_on_the_phone_only_once_turned_on_there()
    {
        const string tag = "telefono_bandymas";
        var vote = await StartAsync();
        void Fresh() => Site.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(Lt2.Appeals.Application.TaggedBills.CacheKey);
        await Database.FreeBillAsync(VotedBill);
        await Database.ExecuteAsync(
            """
            INSERT INTO appeals.bill_record (id, bill_number, description, description_source, description_at, status, opened_at, published_at, sending, threshold_set_by, changed_at, tags)
            VALUES (gen_random_uuid(), @b, 'Aprašymas.', 'moderator', now(), 'open', now(), now(), 'automatic', 'default', now(), @t)
            """,
            ("t", new[] { tag }), ("b", VotedBill));
        Fresh();
        try
        {
            var (told, toldEmail, phone) = await FollowerAsync();
            using var _t = told;
            var (quiet, quietEmail, silent) = await FollowerAsync();
            using var _q = quiet;
            foreach (var (member, email) in new[] { (told, toldEmail), (quiet, quietEmail) })
            {
                (await member.SendAsync(HttpMethod.Put, FollowRoutes.TagOf(tag))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
                await Database.AgeFollowsAsync(email, TimeSpan.FromDays(400));
            }

            (await told.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Phone = new PhoneNoticesChange(TagSeimas: true) })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await quiet.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { TagSeimas = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await RunAtAsync(At(10));

            (await WaitingAsync(phone)).ShouldHaveSingleItem();
            (await WaitingAsync(silent)).ShouldBeEmpty();
            (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, toldEmail)).ShouldBe(0);
            (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, quietEmail)).ShouldBe(1);
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM notify.follow WHERE kind = 'tag' AND key = @k", ("k", tag));
            await Database.FreeBillAsync(VotedBill);
            Fresh();
            await EndAsync(vote);
        }
    }

    /// <summary>Design 8.33.9 and 8.34.1: how many came, once a day a bill, each phone by when it was turned on, whatever the emails' switch says.</summary>
    [Fact]
    public async Task New_proposals_are_told_once_a_day_with_how_many_came()
    {
        var vote = await StartAsync();
        const string marked = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/phone-notice-test";
        Task ListAsync(int count, DateTimeOffset at) => Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, listed_at)
            SELECT gen_random_uuid(), b.id, @b, @on::date, @url || gen_random_uuid(), false, @at FROM generate_series(1, @n), parliament.bill b WHERE b.number = @b
            """,
            ("b", PlannedBill), ("n", count), ("on", VilniusTime.DateOf(at)), ("at", at.UtcDateTime), ("url", marked));
        try
        {
            var (member, email, phone) = await FollowerAsync(PlannedBill);
            using var _m = member;
            (await member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { NewProposals = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            var added = new Phone();
            await TurnOnAsync(member, added);
            await Database.ExecuteAsync("UPDATE notify.push_device SET added_at = @at WHERE id = @d", ("at", At(23).UtcDateTime), ("d", added.Id));

            await ListAsync(2, At(9, 50));
            await RunAtAsync(At(10));
            await ListAsync(1, At(14, 50));
            await RunAtAsync(At(15));
            var told = (await WaitingAsync(phone)).ShouldHaveSingleItem("the day's one notification went");
            told.GetProperty("title").GetString().ShouldBe("2 nauji pasiūlymai, kaip keisti projektą");
            told.GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + Lt2.Vocabulary.BillTextLinks.ToProposals(PlannedBill));

            await ListAsync(4, At(7, 30, day: 2));
            await RunAtAsync(At(8, 7, day: 2));
            (await WaitingAsync(phone))[^1].GetProperty("title").GetString().ShouldBe("5 nauji pasiūlymai, kaip keisti projektą", "yesterday's later one with the morning's");
            (await WaitingAsync(added)).ShouldHaveSingleItem().GetProperty("title").GetString().ShouldBe("4 nauji pasiūlymai, kaip keisti projektą", "only what came after it was turned on");
            (await Database.EmailsAsync(MessageKinds.FollowProposalsEmail, email)).ShouldBe(0, "the email is switched off");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.bill_proposal WHERE url LIKE @u || '%'", ("u", marked));
            await EndAsync(vote);
        }
    }

    /// <summary>
    /// Owner, 2026-12-29: every kind that comes by email comes to phones as well. One argument's comments ring at most once a day (design
    /// 8.34.1), and a profile switched off takes back what waits and names it (8.25.1).
    /// </summary>
    [Fact]
    public async Task A_committee_day_an_organisation_a_followed_member_and_comments_are_told_and_a_closed_profile_takes_its_own_back()
    {
        const string text = "Slaptas komentaro tekstas, kurio pranešime būti neturi.";
        var moderator = await ModeratorAsync();
        await Database.FreeBillAsync(AppealSteps.ThirdBill);
        await Database.ForgetEventsAsync(AppealSteps.ThirdBill);
        await Database.ExecuteAsync("DELETE FROM notify.bill_event WHERE kind = 'comment'");
        var vote = await StartAsync();
        try
        {
            var bill = await Site.PrepareCommentedBillAsync(Database, moderator.Browser, AppealSteps.ThirdBill);
            var author = bill.ArgumentAuthor;
            var authors = new Phone();
            await TurnOnAsync(author, authors);
            await Database.UnfollowBillAsync(AppealSteps.ThirdBill); // taking a side followed it
            var (followed, _, profileId) = await Site.PublicMemberAsync("Komentuojanti Sekama");
            using var _w = followed;
            var (follower, email) = await Site.MemberAsync();
            using var _f = follower;
            await follower.FollowBillAsync(AppealSteps.ThirdBill);
            await follower.FollowMemberAsync(profileId);
            (await follower.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(bill.OrganisationSlug))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await Database.AgeFollowsAsync(email, TimeSpan.FromDays(400));
            var followers = new Phone();
            await TurnOnAsync(follower, followers);

            async Task<Guid> CommentAsync(DateTimeOffset at)
            {
                var id = await followed.CommentOkAsync("reason", bill.ReasonId, text);
                await Database.ExecuteAsync("UPDATE appeals.comment SET created_at = @at WHERE id = @i", ("at", at.UtcDateTime), ("i", id));
                return id;
            }

            await Database.ExecuteAsync("UPDATE appeals.organisation_statement SET first_public_at = @at WHERE id = @i", ("at", At(9, 40).UtcDateTime), ("i", bill.StatementId));
            await Database.PlanInCommitteeAsync(AppealSteps.ThirdBill, "biudzeto-ir-finansu-komitetas", Monday.AddDays(9));
            var first = await CommentAsync(At(9, 50));
            await RunAtAsync(At(10));

            var gathered = (await WaitingAsync(followers)).ShouldHaveSingleItem();
            gathered.GetProperty("title").GetString().ShouldBe("Naujienos apie projektus: 3");
            gathered.GetProperty("navigate").GetString().ShouldBe($"{PushFactory.Address}/seimas/{AppealSteps.ThirdBill}", "all of one bill");
            var lines = gathered.GetProperty("body").GetString()!.Split('\n');
            lines.ShouldContain(l => l.StartsWith($"{AppealSteps.ThirdBill}: Komitete planuojama ", StringComparison.Ordinal));
            lines.ShouldContain($"{AppealSteps.ThirdBill}: „{bill.OrganisationName}“: prašo balsuoti už");
            lines.ShouldContain($"{AppealSteps.ThirdBill}: Komentuojanti Sekama: naujas komentaras");
            var commented = (await WaitingAsync(authors)).ShouldHaveSingleItem();
            commented.GetProperty("title").GetString().ShouldBe("Nauji komentarai po jūsų argumentu");
            commented.GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + Lt2.Vocabulary.BillTextLinks.ToComment(AppealSteps.ThirdBill, first));
            (gathered.GetRawText() + commented.GetRawText()).ShouldNotContain("Slaptas");

            var second = await CommentAsync(At(14, 50));
            await RunAtAsync(At(15));
            (await WaitingAsync(authors)).Count.ShouldBe(1, "one argument's comments, once a day");
            (await WaitingAsync(followers)).Count.ShouldBe(2, "a followed member's comment is told as it comes");
            await RunAtAsync(At(8, 7, day: 2));
            var told = await WaitingAsync(authors);
            told.Count.ShouldBe(2);
            told[1].GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + Lt2.Vocabulary.BillTextLinks.ToComment(AppealSteps.ThirdBill, second));

            (await author.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Phone = new PhoneNoticesChange(Comments: false) })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await CommentAsync(At(9, day: 3));
            await RunAtAsync(At(10, day: 3));
            (await WaitingAsync(authors)).Count.ShouldBe(2, "switched off on the phone");
            (await Database.CommentNoticesAsync(bill.ArgumentAuthorEmail)).Count.ShouldBe(3, "and still on by email");

            await followed.SavedProfileAsync(null, isPublic: false);
            (await WaitingAsync(followers)).ShouldBeEmpty("each of them named the profile");
            (await WaitingAsync(authors)).Count.ShouldBe(2, "the author's name nobody");
        }
        finally
        {
            await Database.ClearCommitteesAsync();
            await Database.FreeBillAsync(AppealSteps.ThirdBill);
            await Database.ForgetEventsAsync(AppealSteps.ThirdBill);
            await Database.ExecuteAsync("DELETE FROM notify.bill_event WHERE kind = 'comment'");
            await EndAsync(vote);
        }
    }

    /// <summary>
    /// What became of a supported proposal: the bill's news without a word of the support, on each phone by when it was turned on; a withdrawn
    /// consent takes back what waits of it and nothing else (design 8.33.8, 8.34.4).
    /// </summary>
    [Fact]
    public async Task What_became_of_a_supported_proposal_is_told_and_a_withdrawn_consent_takes_it_back()
    {
        const string bill = "XVP-9862";
        const long refused = 99199863;
        var proposal = Guid.Parse("00000000-0000-4000-8000-000000009621");
        var vote = await StartAsync();
        async Task CleanAsync()
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @v", ("v", refused));
            await Database.UnplanAsync(bill);
            await Database.ForgetEventsAsync(bill);
            await Database.UnfollowBillAsync(bill);
            await Database.FreeBillAsync(bill);
            await Database.DeleteBillsAsync(bill);
        }

        await CleanAsync();
        try
        {
            await Database.ExecuteAsync(
                """
                INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa telefonui');
                INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
                SELECT @p, id, @bill, @on::date, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/telefonui', false, NULL FROM parliament.bill WHERE number = @bill;
                INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@p, 1, 'Jonas Petraitis', NULL);
                INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at) VALUES (@p, 'Slaptas pasiūlymo pavadinimas', 'Kas keistųsi.', 'ai', now(), now());
                """, ("bill", bill), ("p", proposal), ("on", VilniusTime.DateOf(DateTimeOffset.UtcNow).AddDays(-20)));
            await Database.RefreshBillCardsAsync();
            var (member, email, phone) = await FollowerAsync(bill);
            using var _m = member;
            using (var given = await member.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(bill, proposal)))
            {
                given.StatusCode.ShouldBe(HttpStatusCode.OK, await given.Content.ReadAsStringAsync());
            }

            var late = new Phone();
            await TurnOnAsync(member, late);
            await Database.ExecuteAsync("UPDATE notify.push_device SET added_at = @at WHERE id = @d", ("at", At(23).UtcDateTime), ("d", late.Id));
            await Database.PlanAsync(bill, Monday.AddDays(9), "adoption");
            await RunAtAsync(At(10));
            await Database.ExecuteAsync(
                """
                INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result)
                SELECT @v, v.agenda_item_id, b.id, @at, 'Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas', 'Amendment', 'Consideration', false, false
                FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
                INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
                """, ("v", refused), ("b", bill), ("at", At(10, 30).UtcDateTime));
            await RunAtAsync(At(11));
            await RunAtAsync(At(11, 15));

            var told = await WaitingAsync(phone);
            told.Select(n => n.GetProperty("title").GetString()!.Split(' ')[0]).ShouldBe(["Planuojama", "Seimas"]);
            told[1].GetProperty("title").GetString().ShouldBe("Seimas nepritarė pasiūlymui, kaip keisti projektą");
            told[1].GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + Lt2.Vocabulary.BillTextLinks.ToProposal(bill, proposal));
            told[1].GetRawText().ShouldNotContain("Slaptas");
            told[1].GetRawText().ShouldNotContain("palaik", Case.Insensitive);
            (await WaitingAsync(late)).ShouldBeEmpty("turned on after both");
            (await Database.EmailsAsync(MessageKinds.ProposalNewsEmail, email)).ShouldBe(1);

            (await member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.PositionConsent)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            (await WaitingAsync(phone)).ShouldHaveSingleItem("the bill's own news stays").GetProperty("title").GetString()!.ShouldStartWith("Planuojama ");
            (await Database.EmailsAsync(MessageKinds.ProposalNewsEmail, email)).ShouldBe(0);
        }
        finally
        {
            await CleanAsync();
            await EndAsync(vote);
        }
    }

    [Fact]
    public async Task Nothing_from_before_the_phone_was_turned_on_and_nothing_to_a_locked_account()
    {
        var vote = await StartAsync();
        try
        {
            var (member, email, phone) = await FollowerAsync(VotedBill);
            using var _m = member;
            await Database.ExecuteAsync("UPDATE notify.push_device SET added_at = @at WHERE id = @d", ("at", At(10, 1).UtcDateTime), ("d", phone.Id));
            var (locked, lockedEmail, lockedPhone) = await FollowerAsync(VotedBill);
            using var _l = locked;
            await Database.ExecuteAsync("UPDATE identity.profile SET locked_at = now() WHERE user_id = @u", ("u", await Database.UserIdAsync(lockedEmail)));
            await RunAtAsync(At(10));
            (await WaitingAsync(phone)).ShouldBeEmpty();
            (await WaitingAsync(lockedPhone)).ShouldBeEmpty();
            (await Database.InboxAsync(email)).ShouldContain(m => m.Kind == MessageKinds.FollowVotedEmail, "the email still comes");
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    /// <summary>One vote can be on several bills: each is told, by phone and by email, and the run goes on for everybody else.</summary>
    [Fact]
    public async Task A_joint_vote_is_told_for_each_of_its_bills()
    {
        var vote = await StartAsync();
        await Database.ExecuteAsync(
            "INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT @v, id FROM parliament.bill WHERE number = @b", ("v", ReasonsToComeSteps.TaxConsiderationVote), ("b", PlannedBill));
        try
        {
            var (both, bothEmail, phone) = await FollowerAsync(VotedBill, PlannedBill);
            using var _b = both;
            var (one, oneEmail, onePhone) = await FollowerAsync(PlannedBill);
            using var _o = one;
            await RunAtAsync(At(10));

            var told = (await WaitingAsync(phone)).ShouldHaveSingleItem();
            told.GetProperty("title").GetString().ShouldBe("Naujienos apie projektus: 2");
            told.GetProperty("body").GetString()!.Split('\n').Select(line => line.Split(": ")[0]).ShouldBe([VotedBill, PlannedBill], ignoreOrder: true);
            (await WaitingAsync(onePhone)).ShouldHaveSingleItem().GetProperty("body").GetString()!.ShouldStartWith(PlannedBill + " · ");
            (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, bothEmail)).ShouldBe(2);
            (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, oneEmail)).ShouldBe(1);
        }
        finally
        {
            await Database.ExecuteAsync(
                "DELETE FROM parliament.vote_bill WHERE vote_id = @v AND bill_id = (SELECT id FROM parliament.bill WHERE number = @b)", ("v", ReasonsToComeSteps.TaxConsiderationVote), ("b", PlannedBill));
            await EndAsync(vote);
        }
    }

    /// <summary>Design 8.34.1: each device is told what was first seen after it was turned on, also when several answers make one notification.</summary>
    [Fact]
    public async Task A_phone_added_between_two_answers_is_told_the_later_one()
    {
        await Database.FreeBillAsync(AppealSteps.ThirdBill);
        await Database.ForgetEventsAsync(AppealSteps.ThirdBill);
        var vote = await StartAsync();
        using var first = await Site.MpAccountAsync(MpSteps.Azuolaitis);
        using var second = await Site.MpAccountAsync(MpSteps.Pusinskiene);
        try
        {
            var (member, _, old) = await FollowerAsync(AppealSteps.ThirdBill);
            using var _m = member;
            var added = new Phone();
            await TurnOnAsync(member, added);
            Task DeviceSinceAsync(Phone phone, DateTimeOffset at) =>
                Database.ExecuteAsync("UPDATE notify.push_device SET added_at = @at WHERE id = @d", ("at", at.UtcDateTime), ("d", phone.Id));
            Task AnsweredAtAsync(string stance, DateTimeOffset at) =>
                Database.ExecuteAsync("UPDATE appeals.mp_response SET announced_at = @at WHERE bill_number = @b AND stance = @s", ("at", at.UtcDateTime), ("b", AppealSteps.ThirdBill), ("s", stance));
            await DeviceSinceAsync(old, At(9));
            await DeviceSinceAsync(added, At(23));
            await first.Browser.RespondOkAsync(AppealSteps.ThirdBill, "for", "Pirmas atsakymas, vakare.");
            await AnsweredAtAsync("for", At(22, 1));
            await RunAtAsync(At(22, 7));
            await second.Browser.RespondOkAsync(AppealSteps.ThirdBill, "against", "Antras atsakymas, ryte.");
            await AnsweredAtAsync("against", At(8, 1, day: 2));
            await RunAtAsync(At(8, 7, day: 2));

            (await WaitingAsync(old)).ShouldHaveSingleItem().GetProperty("title").GetString()!.ShouldContain("2");
            (await WaitingAsync(added)).ShouldHaveSingleItem().GetProperty("title").GetString()!.ShouldContain(MpSteps.Pusinskiene.Name);
        }
        finally
        {
            foreach (var mp in new[] { first, second })
            {
                await mp.Browser.DeleteAccountAsync();
            }

            await Database.FreeBillAsync(AppealSteps.ThirdBill);
            await Database.ForgetEventsAsync(AppealSteps.ThirdBill);
            await EndAsync(vote);
        }
    }

    /// <summary>A run reads whose devices there are well before it writes: one that is another account's by then gets nothing of the first one's.</summary>
    [Fact]
    public async Task A_browser_turned_on_for_another_account_during_a_run_is_not_told_the_first_ones_news()
    {
        var vote = await StartAsync();
        try
        {
            var (member, _, phone) = await FollowerAsync(VotedBill);
            using var _m = member;
            var (other, _) = await Site.MemberAsync(consent: false);
            using var _o = other;

            // Being changed at the moment the run looks again: left out, not waited for.
            await using (var changing = await Database.HoldAsync("DELETE FROM notify.push_device WHERE id = @d", ("d", phone.Id)))
            {
                await RunAtAsync(At(10));
                await changing.ReleaseAsync();
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id))).ShouldBe(0);

            // Changed after it: what the run writes goes with the first person's registration.
            await TurnOnAsync(member, phone);
            await Database.ForgetEventsAsync(VotedBill);
            Task run, turnedOn;
            await using (var held = await Database.HoldAsync("LOCK TABLE notify.push_message IN SHARE MODE"))
            {
                run = RunAtAsync(At(10, 15));
                await Database.WaitingForTableAsync("notify.push_message", run);
                turnedOn = TurnOnAsync(other, phone);
                await Task.WhenAny(turnedOn, Task.Delay(500, TestContext.Current.CancellationToken));
                await held.ReleaseAsync();
            }

            await run;
            await turnedOn;
            (await MineAsync(member)).Devices.ShouldBeEmpty();
            (await MineAsync(other)).Devices.ShouldHaveSingleItem().Id.ShouldBe(phone.Id);
            (await WaitingAsync(phone)).ShouldBeEmpty("only the welcome of the account it now tells");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id))).ShouldBe(1);
        }
        finally
        {
            await EndAsync(vote);
        }
    }

    [Fact]
    public async Task The_export_says_which_service_and_since_when_without_the_address_and_deleting_the_account_takes_all_of_it()
    {
        var (member, email, phone) = await FollowerAsync();
        using var _m = member;
        var userId = await Database.UserIdAsync(email);
        var json = await member.Client.GetStringAsync(ApiRoutes.Me.Export);
        using (var export = JsonDocument.Parse(json))
        {
            var device = export.RootElement.GetProperty("phoneNotices").EnumerateArray().ShouldHaveSingleItem();
            device.EnumerateObject().Select(p => p.Name).ShouldBe(["service", "addedAt"], ignoreOrder: true);
        }

        json.ShouldNotContain("web.push.apple.com");
        (await member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.Root)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_device WHERE user_id = @u", ("u", userId))).ShouldBe(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id))).ShouldBe(0);
    }

    [Fact]
    public async Task The_worker_sends_what_only_that_browser_can_read_and_a_services_answer_decides_the_rest()
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        Phone reached = new(), gone = new(), busy = new(), refused = new();
        foreach (var phone in new[] { reached, gone, busy, refused })
        {
            await TurnOnAsync(member, phone);
        }

        var service = new PushServiceStandIn(address =>
            address == gone.Request.Endpoint ? HttpStatusCode.Gone
            : address == busy.Request.Endpoint ? HttpStatusCode.TooManyRequests
            : address == refused.Request.Endpoint ? HttpStatusCode.Forbidden
            : HttpStatusCode.Created);
        await using var worker = Worker(service, PrivateKey);
        var dispatcher = worker.GetRequiredService<IPushDispatcher>();
        (await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(4);
        (await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(0, "the busy one waits its turn");

        var sent = service.Sent.Single(s => s.Address == reached.Request.Endpoint);
        sent.Encoding.ShouldBe("aes128gcm");
        sent.Authorization.ShouldStartWith("vapid t=");
        sent.TimeToLive.ShouldBeInRange(86_000, 86_400);
        var text = reached.Read(sent.Body);
        using (var message = JsonDocument.Parse(text))
        {
            message.RootElement.GetProperty("notification").GetProperty("title").GetString().ShouldBe("Pranešimai įjungti");
            message.RootElement.GetProperty("notification").GetProperty("navigate").GetString().ShouldBe(PushFactory.Address + "/paskyra/pranesimai#phone-notices");
        }

        Should.Throw<CryptographicException>(() => gone.Read(sent.Body));
        (await MineAsync(member)).Devices.Select(d => d.Id).ShouldBe([reached.Id, busy.Id, refused.Id], ignoreOrder: true, "the one whose subscription ended is forgotten");
        (await Database.ScalarAsync<string>("SELECT string_agg(device_id, ',') FROM notify.push_message")).ShouldBe(busy.Id, "sent and refused ones are gone");
        (await Database.ScalarAsync<int>("SELECT attempts FROM notify.push_message")).ShouldBe(1);
        (await Database.ScalarAsync<bool>("SELECT due_at BETWEEN now() + interval '30 seconds' AND now() + interval '90 seconds' FROM notify.push_message")).ShouldBeTrue();

        // Past its day, it is dropped untried.
        await Database.ExecuteAsync("UPDATE notify.push_message SET due_at = now(), expires_at = now()");
        var tried = service.Sent.Count;
        (await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        service.Sent.Count.ShouldBe(tried);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message")).ShouldBe(0);
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    /// <summary>Design 8.34.1: what a late worker or a busy push service puts off past ten in the evening goes at eight.</summary>
    [Fact]
    public async Task What_was_written_by_day_is_not_sent_at_night_and_waits_untried_for_the_morning()
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var phone = new Phone();
        await TurnOnAsync(member, phone);
        await Database.ExecuteAsync(
            "UPDATE notify.push_message SET welcome = false, created_at = @c, due_at = @c, expires_at = @c + interval '1 day' WHERE device_id = @d",
            ("c", At(21, 55).UtcDateTime), ("d", phone.Id));
        var service = new PushServiceStandIn(_ => HttpStatusCode.ServiceUnavailable);
        var clock = new Clock { Now = At(21, 58) };
        await using var worker = Worker(service, PrivateKey, clock);
        var dispatcher = worker.GetRequiredService<IPushDispatcher>();
        Task<string?> WaitsAsync() => Database.ScalarAsync<string>(
            "SELECT concat_ws('|', to_char(due_at AT TIME ZONE 'Europe/Vilnius', 'HH24:MI'), attempts) FROM notify.push_message WHERE device_id = @d", ("d", phone.Id));

        (await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        (await WaitsAsync()).ShouldBe("21:59|1", "a minute later is still in hours");
        clock.Now = At(21, 59);
        (await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        (await WaitsAsync()).ShouldBe("08:00|2", "five minutes later is not");

        // A worker that stood still in the evening finds it due at night.
        await Database.ExecuteAsync("UPDATE notify.push_message SET due_at = @t WHERE device_id = @d", ("t", At(21, 59).UtcDateTime), ("d", phone.Id));
        clock.Now = At(23);
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);
        service.Sent.Count.ShouldBe(2);
        (await WaitsAsync()).ShouldBe("08:00|2");
        clock.Now = At(8, day: 2);
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);
        service.Sent.Count.ShouldBe(3);
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    /// <summary>Eleven news items for the phone, due now: ten go at once, and the eleventh waits for one of them.</summary>
    private Task ElevenNewsAsync(Phone phone, DateTimeOffset at) => Database.ExecuteAsync(
        """
        DELETE FROM notify.push_message WHERE device_id = @d;
        INSERT INTO notify.push_message (id, device_id, payload, created_at, due_at, expires_at, attempts)
        SELECT gen_random_uuid(), @d, '{"notification":{"title":"Naujiena"}}', @t, @t, @t + interval '1 day', 0 FROM generate_series(1, 11)
        """,
        ("d", phone.Id), ("t", at.UtcDateTime));

    /// <summary>A stand-in whose first ten requests wait until all ten are there and <paramref name="then"/> has run.</summary>
    private static PushServiceStandIn AtTheTenth(Func<Task> then, HttpStatusCode answer)
    {
        var all = new TaskCompletionSource();
        var arrived = 0;
        return new PushServiceStandIn(_ => answer)
        {
            During = async () =>
            {
                if (Interlocked.Increment(ref arrived) == 10)
                {
                    await then();
                    all.SetResult();
                }

                await all.Task.WaitAsync(TimeSpan.FromSeconds(30));
            },
        };
    }

    /// <summary>Design 8.34.1: the hours are looked at before each one, so a batch that started before ten in the evening stops there.</summary>
    [Fact]
    public async Task A_batch_that_runs_past_ten_in_the_evening_leaves_the_rest_for_the_morning_and_only_a_welcome_goes()
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var phone = new Phone();
        await TurnOnAsync(member, phone);
        var clock = new Clock { Now = At(21, 59) };
        await ElevenNewsAsync(phone, clock.Now);
        var service = AtTheTenth(
            () =>
            {
                clock.Now = At(22);
                return Task.CompletedTask;
            },
            HttpStatusCode.Created);
        await using var worker = Worker(service, PrivateKey, clock);
        var dispatcher = worker.GetRequiredService<IPushDispatcher>();
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);
        service.Sent.Count.ShouldBe(10);
        (await Database.ScalarAsync<string>(
            "SELECT string_agg(concat_ws('|', to_char(due_at AT TIME ZONE 'Europe/Vilnius', 'DD HH24:MI'), attempts), ',') FROM notify.push_message"))
            .ShouldBe($"{Monday.AddDays(2):dd} 08:00|0");

        // Turned on at night: the first one answers the press; news written at the same moment waits.
        var other = new Phone();
        await TurnOnAsync(member, other);
        await Database.ExecuteAsync("UPDATE notify.push_message SET created_at = @t, due_at = @t, expires_at = @t + interval '1 day' WHERE welcome", ("t", clock.Now.UtcDateTime));
        await Database.ExecuteAsync(
            """
            INSERT INTO notify.push_message (id, device_id, payload, created_at, due_at, expires_at, attempts)
            VALUES (gen_random_uuid(), @d, '{"notification":{"title":"Naujiena"}}', @t, @t, @t + interval '1 day', 0)
            """,
            ("d", other.Id), ("t", clock.Now.UtcDateTime));
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);
        service.Sent.Count.ShouldBe(11);
        other.Read(service.Sent[^1].Body).ShouldContain("Pranešimai įjungti");
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    /// <summary>Each message is looked at just before it goes: a browser turned on for another account meanwhile gets none of the first one's, and stays on.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_browser_that_changed_hands_during_a_batch_gets_nothing_more_and_the_old_ones_answer_says_nothing_of_it(HttpStatusCode answer)
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var (other, _) = await Site.MemberAsync(consent: false);
        using var _o = other;
        var phone = new Phone();
        await TurnOnAsync(member, phone);
        await Database.ExecuteAsync("UPDATE notify.push_device SET refused_since = @t", ("t", At(12).AddDays(-8).UtcDateTime));
        await ElevenNewsAsync(phone, At(12));
        var service = AtTheTenth(() => TurnOnAsync(other, phone), answer);
        await using var worker = Worker(service, PrivateKey, new Clock { Now = At(12) });
        await worker.GetRequiredService<IPushDispatcher>().DispatchDueAsync(TestContext.Current.CancellationToken);

        service.Sent.Count.ShouldBe(10);
        (await MineAsync(other)).Devices.ShouldHaveSingleItem().Id.ShouldBe(phone.Id);
        (await Database.ScalarAsync<bool>("SELECT bool_and(refused_since IS NULL) FROM notify.push_device")).ShouldBeTrue("nothing was refused to the new owner");
        (await Database.ScalarAsync<bool>("SELECT bool_and(welcome) FROM notify.push_message")).ShouldBeTrue();
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    /// <summary>Design 8.34.1: a locked account is told nothing, also what was written before the lock and waited for another try.</summary>
    [Fact]
    public async Task What_waits_for_another_try_does_not_go_to_an_account_locked_meanwhile()
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, email) = await Site.MemberAsync(consent: false);
        using var _m = member;
        await TurnOnAsync(member, new Phone());
        var service = new PushServiceStandIn(_ => HttpStatusCode.TooManyRequests);
        await using var worker = Worker(service, PrivateKey);
        var dispatcher = worker.GetRequiredService<IPushDispatcher>();
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);
        await Database.ExecuteAsync("UPDATE identity.profile SET locked_at = now() WHERE user_id = @u", ("u", await Database.UserIdAsync(email)));
        await Database.ExecuteAsync("UPDATE notify.push_message SET due_at = now()");
        await dispatcher.DispatchDueAsync(TestContext.Current.CancellationToken);

        service.Sent.Count.ShouldBe(1);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message")).ShouldBe(0);
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
    }

    /// <summary>Design 8.34.4: a device whose service refuses everything for a week is forgotten; one it took meanwhile is not.</summary>
    [Fact]
    public async Task A_device_refused_for_a_week_is_forgotten()
    {
        await Database.ExecuteAsync("DELETE FROM notify.push_device");
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var phone = new Phone();
        await TurnOnAsync(member, phone);
        var answer = HttpStatusCode.Forbidden;
        var clock = new Clock { Now = At(12) };
        await using var worker = Worker(new PushServiceStandIn(_ => answer), PrivateKey, clock);
        async Task<string?> SendAsync(DateTimeOffset at)
        {
            clock.Now = at;
            await Database.ExecuteAsync("DELETE FROM notify.push_message");
            await Database.ExecuteAsync(
                """
                INSERT INTO notify.push_message (id, device_id, payload, created_at, due_at, expires_at, attempts)
                SELECT gen_random_uuid(), id, '{}', @t, @t, @t + interval '1 day', 0 FROM notify.push_device
                """,
                ("t", at.UtcDateTime));
            await worker.GetRequiredService<IPushDispatcher>().DispatchDueAsync(TestContext.Current.CancellationToken);
            return await Database.ScalarAsync<string>(
                "SELECT string_agg(coalesce(to_char(refused_since AT TIME ZONE 'UTC', 'YYYY-MM-DD'), 'taken'), ',') FROM notify.push_device");
        }

        var first = Monday.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        (await SendAsync(At(12))).ShouldBe(first);
        (await SendAsync(At(12, day: 7))).ShouldBe(first, "six days");
        answer = HttpStatusCode.Created;
        (await SendAsync(At(13, day: 7))).ShouldBe("taken");
        answer = HttpStatusCode.Forbidden;
        (await SendAsync(At(12, day: 9))).ShouldNotBeNull();
        (await SendAsync(At(12, day: 16))).ShouldBeNull("a week of refusals");
        (await MineAsync(member)).Devices.ShouldBeEmpty();
    }

    /// <summary>Design 8.34.3: a browser its push service gave another address stays the device it was, and nothing is said.</summary>
    [Fact]
    public async Task A_browser_with_a_new_address_replaces_the_device_it_was_and_nobody_elses()
    {
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var (other, _) = await Site.MemberAsync(consent: false);
        using var _o = other;
        Phone was = new(), theirs = new(), now = new();
        await TurnOnAsync(member, was);
        await TurnOnAsync(other, theirs);
        await Database.ExecuteAsync("UPDATE notify.push_device SET added_at = added_at - interval '30 days' WHERE id = @d", ("d", was.Id));
        var added = (await MineAsync(member)).Devices.Single().AddedAt;

        (await member.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, now.Request with { Replaces = was.Id })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var device = (await MineAsync(member)).Devices.ShouldHaveSingleItem();
        (device.Id, device.AddedAt).ShouldBe((now.Id, added));
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id = @d", ("d", now.Id)))
            .ShouldBe(1, "what waited goes to the new address, and no second welcome");

        // Not a device of theirs: another account's, or a lost phone they removed from this list meanwhile. Nothing is turned on.
        var lost = new Phone();
        await TurnOnAsync(member, lost);
        (await member.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf(lost.Id))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        foreach (var not in new[] { theirs, lost })
        {
            (await member.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, new Phone().Request with { Replaces = not.Id })).StatusCode
                .ShouldBe(HttpStatusCode.NoContent);
        }

        (await MineAsync(other)).Devices.ShouldHaveSingleItem().Id.ShouldBe(theirs.Id, "another account's device stays");
        (await MineAsync(member)).Devices.ShouldHaveSingleItem().Id.ShouldBe(now.Id);
    }

    /// <summary>Design 8.34.3: a list opened before the browser's address changed, however often, still removes that device; nobody else's list does.</summary>
    [Fact]
    public async Task A_device_is_removed_by_a_list_opened_before_its_address_changed()
    {
        var (member, _) = await Site.MemberAsync(consent: false);
        using var _m = member;
        var (other, _) = await Site.MemberAsync(consent: false);
        using var _o = other;
        Phone first = new(), second = new(), third = new(), stays = new();
        await TurnOnAsync(member, stays);
        await TurnOnAsync(member, first);
        await TurnOnAsync(member, third);
        await RenewAsync(member, first, second);
        await RenewAsync(member, second, third);

        await RemoveAsync(other, first.Id);
        (await MineAsync(member)).Devices.Count.ShouldBe(2);
        await RemoveAsync(member, first.Id);
        (await MineAsync(member)).Devices.ShouldHaveSingleItem().Id.ShouldBe(stays.Id);
    }

    /// <summary>
    /// A lost phone removed, or its account deleted, while the phone tells its new address: the renewal is stopped where
    /// it moves the news to the new one, and the other waits for it and ends the device it became.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_removal_or_a_deletion_during_a_change_of_address_leaves_neither_the_device_nor_its_news(bool deletesTheAccount)
    {
        var (member, email) = await Site.MemberAsync(consent: false);
        using var _m = member;
        using var phones = await Site.CodeSessionAsync(email);
        var user = await Database.UserIdAsync(email);
        Phone was = new(), now = new();
        await TurnOnAsync(phones, was);

        Task renewing;
        Task<HttpResponseMessage> removing;
        await using (var run = await Database.HoldAsync("LOCK TABLE notify.push_message IN SHARE MODE"))
        {
            renewing = RenewAsync(phones, was, now);
            await Database.WaitingForTableAsync("notify.push_message", renewing);
            removing = member.SendAsync(HttpMethod.Delete, deletesTheAccount ? ApiRoutes.Me.Root : PhoneNoticeRoutes.DeviceOf(was.Id));
            await Database.WaitingForLockAsync("lt2.push:" + user.ToString("N"), removing);
            await run.ReleaseAsync();
        }

        await renewing;
        using var removed = await removing;
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_device WHERE user_id = @u", ("u", user))).ShouldBe(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.push_message WHERE device_id IN (@a, @b)", ("a", was.Id), ("b", now.Id))).ShouldBe(0);
    }

    /// <summary>
    /// Design 8.34.4: the browser tells its new address by itself, also at the moment the member withdraws the consent. What is being moved to
    /// the new address is taken back like the rest, and what is not about it goes on.
    /// </summary>
    [Fact]
    public async Task A_consent_withdrawn_while_the_address_changes_takes_back_what_is_being_moved()
    {
        var (member, _) = await Site.MemberAsync();
        using var _m = member;
        Phone was = new(), now = new();
        await TurnOnAsync(member, was);
        await Database.ExecuteAsync("DELETE FROM notify.push_message WHERE device_id = @d", ("d", was.Id));
        async Task<Guid> WaitsAsync(string title, params string[] kinds)
        {
            var id = Guid.CreateVersion7();
            await Database.ExecuteAsync(
                """
                INSERT INTO notify.push_message (id, device_id, payload, kinds, about_members, welcome, created_at, due_at, expires_at, attempts)
                VALUES (@i, @d, json_build_object('notification', json_build_object('title', @t::text))::text, @k, ARRAY[]::text[], false, now(), now() + interval '1 hour', now() + interval '1 day', 0)
                """, ("i", id), ("d", was.Id), ("t", title), ("k", kinds));
            return id;
        }

        await WaitsAsync("Pasiūlymas", MessageKinds.ProposalNewsEmail);
        await WaitsAsync("Kartu", MessageKinds.FollowPlannedEmail, MessageKinds.ProposalNewsEmail);
        var planned = await WaitsAsync("Planuojama", MessageKinds.FollowPlannedEmail);

        // The change of address has moved the first two and stops at the third, held here; the withdrawal comes in between.
        Task renewed;
        Task<HttpResponseMessage> withdrawn;
        await using (var held = await Database.HoldAsync("SELECT 1 FROM notify.push_message WHERE id = @i FOR UPDATE", ("i", planned)))
        {
            renewed = RenewAsync(member, was, now);
            await Database.WaitingForAnyLockAsync(renewed);
            withdrawn = member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.PositionConsent);
            await Database.WaitingForAnyLockAsync(withdrawn, count: 2);
            renewed.IsCompleted.ShouldBeFalse();
            withdrawn.IsCompleted.ShouldBeFalse("both are under way at once");
            await held.ReleaseAsync();
        }

        await renewed;
        using var done = await withdrawn;
        done.StatusCode.ShouldBe(HttpStatusCode.NoContent, await done.Content.ReadAsStringAsync());
        (await MineAsync(member)).Devices.ShouldHaveSingleItem().Id.ShouldBe(now.Id);
        (await WaitingAsync(now)).ShouldHaveSingleItem("the proposal's news is taken back, the bill's own stays").GetProperty("title").GetString().ShouldBe("Planuojama");
    }

    private static async Task RenewAsync(TestBrowser browser, Phone was, Phone now)
    {
        using var renewed = await browser.SendAsync(HttpMethod.Put, PhoneNoticeRoutes.Devices, now.Request with { Replaces = was.Id });
        renewed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await renewed.Content.ReadAsStringAsync());
    }

    private static async Task RemoveAsync(TestBrowser browser, string id)
    {
        using var removed = await browser.SendAsync(HttpMethod.Delete, PhoneNoticeRoutes.DeviceOf(id));
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task The_push_services_are_on_the_allowlist_only_where_the_site_has_its_key()
    {
        await using var with = Worker(new PushServiceStandIn(_ => HttpStatusCode.Created), PrivateKey);
        with.GetRequiredService<AllowedHosts>().Hosts.ShouldBe(["web.push.apple.com", "fcm.googleapis.com", "updates.push.services.mozilla.com"], ignoreOrder: true);
        await using var without = Worker(new PushServiceStandIn(_ => HttpStatusCode.Created), "");
        without.GetRequiredService<AllowedHosts>().Hosts.ShouldBeEmpty();
        (await without.GetRequiredService<IPushDispatcher>().DispatchDueAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    [Theory]
    [InlineData("/manifest.webmanifest", "application/manifest+json")]
    [InlineData("/push-worker.js", "text/javascript")]
    [InlineData("/img/app/icon-192.png", "image/png")]
    public async Task What_a_phone_needs_to_install_the_site_is_served(string path, string type)
    {
        using var visitor = NewBrowser();
        using var served = await visitor.Client.GetAsync(path);
        served.StatusCode.ShouldBe(HttpStatusCode.OK);
        served.Content.Headers.ContentType!.MediaType.ShouldBe(type);
        (await visitor.Client.GetStringAsync("/")).ShouldContain("""<link rel="manifest" href="/manifest.webmanifest">""");
    }

    private ServiceProvider Worker(PushServiceStandIn service, string key, TimeProvider? clock = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:MailHashKey"] = "test-mail-hash-key", ["Push:PrivateKey"] = key, ["Site:Address"] = PushFactory.Address,
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(Database.WorkerConnectionString));
        services.AddNotificationsModule(configuration);
        services.AddNotificationsDispatcher(configuration);
        services.AddIdentityDirectory();
        services.AddOutboundAllowlist(configuration);
        services.AddHttpClient("push").ConfigurePrimaryHttpMessageHandler(() => service);
        return services.BuildServiceProvider();
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class PushFactory(DatabaseFixture database, string key) : Lt2Factory(database)
    {
        public const string Address = "https://lt2.test";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Site:Address", Address);
            builder.UseSetting("Push:PrivateKey", key);
        }
    }

    /// <summary>A phone's browser, invented: its subscription, and reading what was encrypted for it (RFC 8291, the browser's side).</summary>
    private sealed class Phone
    {
        private readonly ECDiffieHellman _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        private readonly byte[] _auth = RandomNumberGenerator.GetBytes(16);
        private readonly byte[] _point;

        public Phone()
        {
            var q = _key.ExportParameters(false).Q;
            _point = [4, .. q.X!, .. q.Y!];
            Request = new PhoneDeviceRequest
            {
                Endpoint = "https://web.push.apple.com/" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48)),
                P256dh = Base64Url.EncodeToString(_point),
                Auth = Base64Url.EncodeToString(_auth),
            };
        }

        public PhoneDeviceRequest Request { get; }

        public string Id => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Request.Endpoint)));

        public string Read(byte[] body)
        {
            var salt = body[..16];
            var theirs = body[21..86];
            using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = theirs[1..33], Y = theirs[33..] } });
            var material = HKDF.DeriveKey(HashAlgorithmName.SHA256, _key.DeriveRawSecretAgreement(sender.PublicKey), 32, _auth, [.. "WebPush: info\0"u8, .. _point, .. theirs]);
            using var aes = new AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray()), 16);
            var plain = new byte[body.Length - 86 - 16];
            aes.Decrypt(HKDF.DeriveKey(HashAlgorithmName.SHA256, material, 12, salt, "Content-Encoding: nonce\0"u8.ToArray()), body.AsSpan(86, plain.Length), body.AsSpan(body.Length - 16), plain);
            plain[^1].ShouldBe((byte)2, "the last record");
            return Encoding.UTF8.GetString(plain[..^1]);
        }
    }

    private sealed record Pushed(string Address, string Authorization, string Encoding, int TimeToLive, byte[] Body);

    private sealed class PushServiceStandIn(Func<string, HttpStatusCode> answer) : HttpMessageHandler
    {
        private readonly Lock _gate = new();

        public List<Pushed> Sent { get; } = [];

        /// <summary>Runs while the service is being asked, before it answers.</summary>
        public Func<Task>? During { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            var address = request.RequestUri!.AbsoluteUri;
            lock (_gate)
            {
                Sent.Add(new Pushed(
                    address, request.Headers.GetValues("Authorization").Single(), request.Content.Headers.ContentEncoding.Single(),
                    int.Parse(request.Headers.GetValues("TTL").Single(), System.Globalization.CultureInfo.InvariantCulture), body));
            }

            if (During is { } during)
            {
                await during();
            }

            return new HttpResponseMessage(answer(address));
        }
    }
}
