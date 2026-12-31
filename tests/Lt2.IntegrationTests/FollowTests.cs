using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.11.2 over HTTP and through the worker's job: following bills and MPs, the account page's list and switches,
/// and the two follow emails, sent once per event to those who followed before it, through the outbox.
/// </summary>
public sealed class FollowTests(DatabaseFixture database) : ApiTest(database)
{
    private async Task<FollowRunOutcome> RunJobAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IFollows>().RunAsync(DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_member_follows_and_unfollows_bills_and_MPs_and_sees_only_their_own()
    {
        using var visitor = NewBrowser();
        using (var refused = await visitor.SendAsync(HttpMethod.Put, FollowRoutes.BillOf(AppealSteps.TaxBill)))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var (member, _) = await Factory.MemberAsync(consent: false);
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.TaxBill);
        await member.FollowBillAsync(AppealSteps.TaxBill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        var mine = await member.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine);
        mine.Bills.Single().Number.ShouldBe(AppealSteps.TaxBill);
        mine.Bills.Single().Title.ShouldBe("Gyventojų pajamų mokesčio įstatymo pataisa");
        mine.Mps.Single().LastName.ShouldBe("Petraitis");

        using (var unknownBill = await member.SendAsync(HttpMethod.Put, FollowRoutes.BillOf("XVP-9999")))
        {
            await unknownBill.ShouldBeProblemAsync(HttpStatusCode.NotFound, "bill.not-found");
        }

        using (var unknownMp = await member.SendAsync(HttpMethod.Put, FollowRoutes.MpOf("nera-tokio")))
        {
            await unknownMp.ShouldBeProblemAsync(HttpStatusCode.NotFound, "mp.not-found");
        }

        (await member.SendAsync(HttpMethod.Delete, FollowRoutes.BillOf(AppealSteps.TaxBill))).Dispose();
        (await member.SendAsync(HttpMethod.Delete, FollowRoutes.MpOf(ReasonsToComeSteps.Petraitis))).Dispose();
        mine = await member.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine);
        mine.Bills.ShouldBeEmpty();
        mine.Mps.ShouldBeEmpty();

        using var raw = await member.Client.GetAsync(FollowRoutes.Mine);
        raw.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    /// <summary>
    /// Design 8.11.2, "Seimas baigė svarstyti": a followed bill with a final vote says how and when the Seimas finished it, and
    /// <c>DELETE /me/follows/finished-bills</c> stops following it and leaves the others; the account page shows the group with
    /// its button; a visitor is refused.
    /// </summary>
    [Fact]
    public async Task A_member_sees_which_followed_bills_are_finished_and_unfollows_them_all_at_once()
    {
        const long finalVote = 99100906;
        using var visitor = NewBrowser();
        using (var refused = await visitor.SendAsync(HttpMethod.Delete, FollowRoutes.FinishedBills))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var (member, _) = await Factory.MemberAsync(consent: false);
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.TaxBill);
        await member.FollowBillAsync(AppealSteps.SecondBill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        var (other, _) = await Factory.MemberAsync(consent: false);
        using var _o = other;
        await other.FollowBillAsync(AppealSteps.TaxBill);

        await Database.AddAdoptionVoteAsync(finalVote, ReasonsToComeSteps.TaxConsiderationVote);
        try
        {
            var mine = await member.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine);
            var held = new DateTimeOffset(DateTime.SpecifyKind(
                await Database.ScalarAsync<DateTime>("SELECT held_at FROM parliament.vote WHERE id = @id", ("id", finalVote)), DateTimeKind.Utc));
            mine.Bills.Single(b => b.Number == AppealSteps.TaxBill).Finished.ShouldBe(new Lt2.Api.Contracts.Appeals.BillEndResponse("vote", Lt2.SharedKernel.VilniusTime.DateOf(held)));
            mine.Bills.Single(b => b.Number == AppealSteps.SecondBill).Finished.ShouldBeNull();

            var account = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/mano-veikla/sekimas"));
            account.ShouldContain("id=\"follows-finished\"");
            account.ShouldContain("Nebesekti visų baigtų (1)");
            account.ShouldContain("Galutinis balsavimas " + Lt2.SharedKernel.VilniusTime.DateOf(held).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

            using (var done = await member.SendAsync(HttpMethod.Delete, FollowRoutes.FinishedBills))
            {
                done.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            mine = await member.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine);
            mine.Bills.Select(b => b.Number).ShouldBe([AppealSteps.SecondBill]);
            mine.Mps.Count.ShouldBe(1, "only finished bills stop being followed");
            (await other.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine)).Bills.Single().Number.ShouldBe(AppealSteps.TaxBill, "another member's follows stay");

            using (var again = await member.SendAsync(HttpMethod.Delete, FollowRoutes.FinishedBills))
            {
                again.StatusCode.ShouldBe(HttpStatusCode.NoContent, "nothing finished left: nothing changes");
            }
        }
        finally
        {
            await Database.RemoveVoteAsync(finalVote);
        }
    }

    /// <summary>
    /// The follow button's own read (design 8.8 <c>GET /me/follows/{kind}/{key}</c>): whether the caller follows one bill, MP,
    /// organisation or member, by the keys the follow operations take; another member's follow is not the caller's; an unknown
    /// thing is not followed; an unknown kind is not found; a visitor is refused.
    /// </summary>
    [Fact]
    public async Task A_member_asks_whether_they_follow_one_thing_and_hears_only_of_their_own()
    {
        using var visitor = NewBrowser();
        using (var refused = await visitor.Client.GetAsync(FollowRoutes.MineOneOf(FollowKinds.Bill, AppealSteps.TaxBill), TestContext.Current.CancellationToken))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        var (rep, _) = await Factory.MemberAsync("Sekamos Atstovė");
        using var _r = rep;
        var organisation = await rep.RegisterOrganisationAsync();
        var (author, _, profileId) = await Factory.PublicMemberAsync("Sekama Autorė");
        using var _a = author;
        var (member, _) = await Factory.MemberAsync(consent: false);
        using var _m = member;
        var (other, _) = await Factory.MemberAsync(consent: false);
        using var _o = other;

        async Task<bool> FollowingAsync(TestBrowser browser, string kind, string key) =>
            (await browser.GetJsonAsync<FollowingResponse>(FollowRoutes.MineOneOf(kind, key))).Following;

        (string Kind, string Key)[] things =
        [
            (FollowKinds.Bill, AppealSteps.TaxBill), (FollowKinds.Mp, ReasonsToComeSteps.Petraitis),
            (FollowKinds.Organisation, organisation.Slug), (FollowKinds.Member, profileId),
        ];
        foreach (var (kind, key) in things)
        {
            (await FollowingAsync(member, kind, key)).ShouldBeFalse(kind);
        }

        await other.FollowBillAsync(AppealSteps.TaxBill);
        await other.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        (await FollowingAsync(member, FollowKinds.Bill, AppealSteps.TaxBill)).ShouldBeFalse("another member's follow is theirs");
        (await FollowingAsync(member, FollowKinds.Mp, ReasonsToComeSteps.Petraitis)).ShouldBeFalse("another member's follow is theirs");

        await member.FollowBillAsync(AppealSteps.TaxBill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        using (var followed = await member.SendAsync(HttpMethod.Put, FollowRoutes.OrganisationOf(organisation.Slug)))
        {
            followed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await member.FollowMemberAsync(profileId);
        foreach (var (kind, key) in things)
        {
            (await FollowingAsync(member, kind, key)).ShouldBeTrue(kind);
        }

        (await FollowingAsync(member, FollowKinds.Bill, AppealSteps.TaxBill.ToLowerInvariant())).ShouldBeTrue("a bill's number in any case");
        (await FollowingAsync(member, FollowKinds.Bill, "XVP-9999")).ShouldBeFalse();
        (await FollowingAsync(member, FollowKinds.Mp, "nera-tokio")).ShouldBeFalse();
        (await FollowingAsync(member, FollowKinds.Organisation, "nera-tokios")).ShouldBeFalse();
        using (var unknownKind = await member.Client.GetAsync(FollowRoutes.MineOneOf("vote", "1"), TestContext.Current.CancellationToken))
        {
            await unknownKind.ShouldBeProblemAsync(HttpStatusCode.NotFound, "not-found");
        }

        (await member.SendAsync(HttpMethod.Delete, FollowRoutes.BillOf(AppealSteps.TaxBill))).Dispose();
        (await FollowingAsync(member, FollowKinds.Bill, AppealSteps.TaxBill)).ShouldBeFalse();
        using var raw = await member.Client.GetAsync(FollowRoutes.MineOneOf(FollowKinds.Mp, ReasonsToComeSteps.Petraitis), TestContext.Current.CancellationToken);
        raw.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    /// <summary>
    /// A double press of "Išsaugoti" on the email switches: saves at once on an account with no switches stored yet all succeed
    /// and make one row (the person's lock on it), over HTTP and through the module many at once.
    /// </summary>
    [Fact]
    public async Task Two_saves_of_the_switches_at_once_both_succeed_and_make_one_row()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        var userId = await Database.UserIdAsync(email);
        await member.AntiforgeryTokenAsync();

        var pressed = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = false })));
        foreach (var response in pressed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
            response.Dispose();
        }

        (await member.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).Planned.ShouldBeFalse();

        for (var round = 0; round < 5; round++)
        {
            await Database.ExecuteAsync("DELETE FROM notify.notice_setting WHERE user_id = @u", ("u", userId));
            var saves = Enumerable.Range(0, 4).Select(async i =>
            {
                await using var scope = Factory.Services.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<IFollows>()
                    .ChangeNoticesAsync(userId, new NoticeChange(i % 2 == 0, true), TestContext.Current.CancellationToken);
            });
            (await Task.WhenAll(saves)).ShouldAllBe(r => r.IsSuccess, $"round {round + 1}");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.notice_setting WHERE user_id = @u", ("u", userId))).ShouldBe(1);
        }
    }

    [Fact]
    public async Task A_follower_gets_one_planned_email_and_nobody_who_followed_later_gets_it()
    {
        await Database.ForgetEventsAsync(AppealSteps.SecondBill);
        var (early, earlyEmail) = await Factory.MemberAsync();
        using var _e = early;
        await early.FollowBillAsync(AppealSteps.SecondBill);
        await Database.AgeFollowsAsync(earlyEmail, TimeSpan.FromHours(1));
        var date = ReasonsToComeSteps.VilniusToday().AddDays(5);
        await Database.PlanAsync(AppealSteps.SecondBill, date, "adoption");
        try
        {
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-planned", earlyEmail)).ShouldBe(1);
            using (var payload = JsonDocument.Parse((await Database.LatestEmailAsync("email.follow-planned", earlyEmail))!))
            {
                payload.RootElement.GetProperty("billNumber").GetString().ShouldBe(AppealSteps.SecondBill);
                payload.RootElement.GetProperty("date").GetString().ShouldBe(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                payload.RootElement.GetProperty("stage").GetString().ShouldBe("adoption");
                payload.RootElement.GetProperty("accountPath").GetString().ShouldBe("/paskyra/pranesimai#email-frequency");
                payload.RootElement.GetProperty("movedFrom").ValueKind.ShouldBe(JsonValueKind.Null, "the bill was put on the agenda, not moved");
            }

            // Recorded once: a second run sends nothing more.
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-planned", earlyEmail)).ShouldBe(1);

            // Someone who follows now gets nothing about a date seen before they followed.
            var (late, lateEmail) = await Factory.MemberAsync();
            using var _l = late;
            await late.FollowBillAsync(AppealSteps.SecondBill);
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-planned", lateEmail)).ShouldBe(0);

            // A bill nobody followed has a date; its first follower is not told of it either: it was on the page already.
            await Database.ForgetEventsAsync(AppealSteps.ThirdBill);
            await Database.PlanAsync(AppealSteps.ThirdBill, date, "consideration");
            await Database.ExecuteAsync("UPDATE parliament.planned_item SET first_seen = now() - interval '1 hour' WHERE bill_number = @b", ("b", AppealSteps.ThirdBill));
            var (first, firstEmail) = await Factory.MemberAsync();
            using var _f = first;
            await first.FollowBillAsync(AppealSteps.ThirdBill);
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-planned", firstEmail)).ShouldBe(0);
            (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM notify.bill_event WHERE bill_number = @b AND kind = 'planned'", ("b", AppealSteps.ThirdBill))).ShouldBe(1, "recorded, sent to nobody");

            // The date moves again the same Vilnius day: recorded, and it waits for the next day.
            await Database.PlanAsync(AppealSteps.SecondBill, date.AddDays(2), "adoption");
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-planned", earlyEmail)).ShouldBe(1);
            (await Database.ScalarAsync<string>(
                "SELECT outcome FROM notify.bill_event WHERE bill_number = @b AND kind = 'planned' AND key = @k",
                ("b", AppealSteps.SecondBill), ("k", date.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))).ShouldBe("waiting");

            var mine = await early.GetJsonAsync<MyFollowsResponse>(FollowRoutes.Mine);
            mine.Bills.Single(b => b.Number == AppealSteps.SecondBill).Planned!.Date.ShouldBe(date.AddDays(2));
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
            await Database.UnplanAsync(AppealSteps.ThirdBill);
        }
    }

    /// <summary>
    /// Design 8.32.6 (owner, 2026-12-04): a follower hears once that the bill is on its main committee's agenda, with the
    /// committee, the day and the sitting's start, under the "planned" switch; a day no longer the bill's is never sent.
    /// </summary>
    [Fact]
    public async Task A_follower_gets_one_email_when_the_bill_goes_on_its_main_committees_agenda()
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        await Database.ForgetEventsAsync(AppealSteps.SecondBill);
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.SecondBill);
        await Database.AgeFollowsAsync(email, TimeSpan.FromHours(1));
        var day = ReasonsToComeSteps.VilniusToday().AddDays(4);
        var starts = Lt2.SharedKernel.VilniusTime.StartOf(day).AddHours(10);
        await Database.ExecuteAsync(
            """
            WITH c AS (SELECT id FROM parliament.body WHERE slug = @slug), b AS (SELECT id FROM parliament.bill WHERE number = @n),
            e AS (INSERT INTO parliament.committee_entry (id, body_id, day, source_url, body, entered_at, entered_by, rows, added, changed, removed, created_bills)
                  SELECT gen_random_uuid(), c.id, @d, 'https://www.lrs.lt/sip/portal.show?p_r=35763', @n, now(), gen_random_uuid(), 1, 1, 0, 0, 0 FROM c RETURNING id, body_id)
            INSERT INTO parliament.committee_item (id, body_id, day, bill_id, stage, position, source_url, entry_id, first_seen)
            SELECT gen_random_uuid(), e.body_id, @d, b.id, 'consideration', 1, 'https://www.lrs.lt/sip/portal.show?p_r=35763', e.id, now() FROM e, b;
            UPDATE parliament.bill SET lead_committee_id = (SELECT id FROM parliament.body WHERE slug = @slug) WHERE number = @n;
            INSERT INTO parliament.committee_sitting (id, seimas_id, body_id, starts_at, ends_at, room, title, closed, remote, extraordinary, first_seen)
            SELECT gen_random_uuid(), (random() * 1e12)::bigint, id, @s, NULL, NULL, 'Biudžeto ir finansų komiteto posėdis', false, false, false, now() FROM parliament.body WHERE slug = @slug;
            """,
            ("slug", budget), ("n", AppealSteps.SecondBill), ("d", day), ("s", starts));
        try
        {
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-committee", email)).ShouldBe(1);
            using (var payload = JsonDocument.Parse((await Database.LatestEmailAsync("email.follow-committee", email))!))
            {
                payload.RootElement.GetProperty("billNumber").GetString().ShouldBe(AppealSteps.SecondBill);
                payload.RootElement.GetProperty("committee").GetString().ShouldBe(budget);
                payload.RootElement.GetProperty("day").GetString().ShouldBe(day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                payload.RootElement.GetProperty("startsAt").GetDateTimeOffset().ShouldBe(starts);
                payload.RootElement.GetProperty("stage").GetString().ShouldBe("consideration");
            }

            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-committee", email)).ShouldBe(1, "once per committee day");

            // With the "planned" switch off, a new committee day is not told.
            await Database.ExecuteAsync("UPDATE parliament.committee_item SET day = day + 2 WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = @n)", ("n", AppealSteps.SecondBill));
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var userId = await Database.UserIdAsync(email);
                (await scope.ServiceProvider.GetRequiredService<IFollows>().ChangeNoticesAsync(userId, new NoticeChange(false, true), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
            }

            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-committee", email)).ShouldBe(1, "the planned switch is off");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.committee_item");
            await Database.ExecuteAsync("DELETE FROM parliament.committee_entry");
            await Database.ExecuteAsync("DELETE FROM parliament.committee_sitting WHERE title = 'Biudžeto ir finansų komiteto posėdis'");
            await Database.ExecuteAsync("UPDATE parliament.bill SET lead_committee_id = NULL");
        }
    }

    /// <summary>
    /// Design 8.11.2: a bill taken off a day still ahead and planned for another is a move, and the email says from which date.
    /// </summary>
    [Fact]
    public async Task A_planned_date_that_moved_says_the_date_before()
    {
        await Database.ForgetEventsAsync(AppealSteps.SecondBill);
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.SecondBill);
        await Database.AgeFollowsAsync(email, TimeSpan.FromDays(3));
        var before = ReasonsToComeSteps.VilniusToday().AddDays(2);
        var date = before.AddDays(3);

        // The earlier date was seen and sent two days ago; the bill is now planned for another day.
        await Database.ExecuteAsync(
            "INSERT INTO notify.bill_event (bill_number, kind, key, first_seen, outcome, sent_at) VALUES (@b, 'planned', @k, now() - interval '2 days', 'sent', now() - interval '2 days')",
            ("b", AppealSteps.SecondBill), ("k", before.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        await Database.PlanAsync(AppealSteps.SecondBill, date, "adoption");
        try
        {
            await RunJobAsync();
            using var payload = JsonDocument.Parse((await Database.LatestEmailAsync("email.follow-planned", email))!);
            payload.RootElement.GetProperty("date").GetString().ShouldBe(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            payload.RootElement.GetProperty("movedFrom").GetString().ShouldBe(before.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            await Database.UnplanAsync(AppealSteps.SecondBill);
        }
    }

    /// <summary>
    /// Design 8.13.1, "Off the site" (owner, 2026-11-26): members' emails name a bill by its readable title whoever wrote it,
    /// an AI one included, and by the official title while a report about the description is open.
    /// </summary>
    [Fact]
    public async Task A_follow_email_names_the_bill_by_its_readable_title_unless_its_description_is_reported()
    {
        const string Readable = "Keičiama vietinių rinkliavų tvarka";
        await Database.ForgetEventsAsync(AppealSteps.SecondBill);
        await Database.FreeBillAsync(AppealSteps.SecondBill);
        var moderator = (await ModeratorAsync()).Browser;
        var (follower, email) = await Factory.MemberAsync();
        using var _f = follower;
        var (reporter, _) = await Factory.MemberAsync(consent: false);
        using var _r = reporter;
        await follower.FollowBillAsync(AppealSteps.SecondBill);
        await Database.AgeFollowsAsync(email, TimeSpan.FromHours(1));
        Guid? recordId = null;
        try
        {
            using (var described = await moderator.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(AppealSteps.SecondBill),
                       new Lt2.Api.Contracts.Appeals.ModeratorDescriptionRequest { Description = AppealSteps.Description, Statement = "Bandymas.", PlainTitle = Readable }))
            {
                described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
            }

            await Database.ExecuteAsync("UPDATE appeals.bill_record SET description_source = 'ai' WHERE bill_number = @n", ("n", AppealSteps.SecondBill));
            await Database.PlanAsync(AppealSteps.SecondBill, ReasonsToComeSteps.VilniusToday().AddDays(5), "adoption");
            await RunJobAsync();
            using (var payload = JsonDocument.Parse((await Database.LatestEmailAsync("email.follow-planned", email))!))
            {
                payload.RootElement.GetProperty("billTitle").GetString().ShouldBe(Readable);
            }

            // An open report about the description: the official title again.
            recordId = await moderator.RecordIdAsync(AppealSteps.SecondBill);
            using (var reported = await reporter.PostAsync(AppealRoutes.Reports,
                       new Lt2.Api.Contracts.Appeals.ReportRequest { TargetKind = "record", TargetId = recordId.Value, Ground = "inaccurate", Text = "Netikslu." }))
            {
                reported.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reported.Content.ReadAsStringAsync());
            }

            await using var scope = Factory.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<Lt2.SharedKernel.IReadableTitles>()
                .ShareableAsync([AppealSteps.SecondBill], TestContext.Current.CancellationToken)).ShouldBeEmpty();
        }
        finally
        {
            if (recordId is { } id)
            {
                await Database.ExecuteAsync("DELETE FROM appeals.report WHERE target_id = @id", ("id", id));
            }

            await Database.UnplanAsync(AppealSteps.SecondBill);
            await Database.FreeBillAsync(AppealSteps.SecondBill);
        }
    }

    [Fact]
    public async Task A_follower_gets_one_voted_email_with_how_the_MPs_they_follow_voted_and_no_side()
    {
        await Database.ForgetEventsAsync(AppealSteps.TaxBill);
        var (follower, email) = await Factory.MemberAsync();
        using var _f = follower;
        await follower.FollowBillAsync(AppealSteps.TaxBill);
        await follower.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        await Database.AgeFollowsAsync(email, TimeSpan.FromDays(10));
        var (late, lateEmail) = await Factory.MemberAsync();
        using var _l = late;
        await late.FollowBillAsync(AppealSteps.TaxBill);
        await Database.AgeFollowsAsync(lateEmail, TimeSpan.FromMinutes(30));
        var (quiet, quietEmail) = await Factory.MemberAsync();
        using var _q = quiet;
        await quiet.FollowBillAsync(AppealSteps.TaxBill);
        await Database.AgeFollowsAsync(quietEmail, TimeSpan.FromDays(10));
        (await quiet.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = true, Voted = false })).Dispose();
        (await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).ShouldBe(new NoticeSettingsResponse(true, false));

        var old = await Database.MoveVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, DateTimeOffset.UtcNow.AddHours(-1));
        try
        {
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-voted", email)).ShouldBe(1);
            var payload = (await Database.LatestEmailAsync("email.follow-voted", email))!;
            using (var json = JsonDocument.Parse(payload))
            {
                var root = json.RootElement;
                root.GetProperty("stage").GetString().ShouldBe("consideration");
                root.GetProperty("for").GetInt32().ShouldBe(74);
                root.GetProperty("votePath").GetString().ShouldBe("/seimas/balsavimai/" + ReasonsToComeSteps.TaxConsiderationVote);
                var mp = root.GetProperty("mps").EnumerateArray().Single();
                mp.GetProperty("name").GetString().ShouldBe("Jonas Petraitis");
                mp.GetProperty("choice").GetString().ShouldBe("against");
                root.TryGetProperty("side", out _).ShouldBeFalse();
                root.TryGetProperty("position", out _).ShouldBeFalse();
            }

            (await Database.EmailsAsync("email.follow-voted", lateEmail)).ShouldBe(0, "followed after the vote was held");
            (await Database.EmailsAsync("email.follow-voted", quietEmail)).ShouldBe(0, "the voted email is switched off");

            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-voted", email)).ShouldBe(1, "one email per event");
        }
        finally
        {
            await Database.RestoreVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, old);
        }
    }

    [Fact]
    public async Task A_vote_older_than_three_days_when_first_seen_is_recorded_and_never_sent()
    {
        await Database.ForgetEventsAsync(AppealSteps.TaxBill);
        var (follower, email) = await Factory.MemberAsync();
        using var _f = follower;
        await follower.FollowBillAsync(AppealSteps.TaxBill);
        await Database.AgeFollowsAsync(email, TimeSpan.FromDays(30));
        var old = await Database.MoveVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, DateTimeOffset.UtcNow.AddDays(-5));
        try
        {
            await RunJobAsync();
            (await Database.EmailsAsync("email.follow-voted", email)).ShouldBe(0);
            (await Database.ScalarAsync<string>(
                "SELECT outcome FROM notify.bill_event WHERE bill_number = @b AND kind = 'voted' AND key = @k",
                ("b", AppealSteps.TaxBill), ("k", ReasonsToComeSteps.TaxConsiderationVote.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ShouldBe("skipped");
        }
        finally
        {
            await Database.RestoreVoteAsync(ReasonsToComeSteps.TaxConsiderationVote, old);
        }
    }

    [Fact]
    public async Task Follows_are_in_the_export_and_go_with_the_account()
    {
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.ThirdBill);
        await member.FollowMpAsync(ReasonsToComeSteps.Petraitis);
        (await member.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = false, Voted = true })).Dispose();
        using (var export = await member.Client.GetAsync(ApiRoutes.Me.Export))
        {
            using var json = JsonDocument.Parse(await export.Content.ReadAsStringAsync());
            var follows = json.RootElement.GetProperty("follows");
            follows.GetProperty("follows").GetArrayLength().ShouldBe(2);
            follows.GetProperty("emails").GetProperty("planned").GetBoolean().ShouldBeFalse();
        }

        var userId = await Database.UserIdAsync(email);
        (await member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.Root)).Dispose();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.follow WHERE user_id = @u", ("u", userId))).ShouldBe(0);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.notice_setting WHERE user_id = @u", ("u", userId))).ShouldBe(0);
    }

    [Fact]
    public async Task The_account_page_lists_the_follows_and_the_bill_page_offers_to_follow()
    {
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        await member.FollowBillAsync(AppealSteps.ThirdBill);
        var account = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/mano-veikla/sekimas"));
        account.ShouldContain("id=\"followed-items\"");
        account.ShouldContain(AppealSteps.ThirdBill);
        account.ShouldNotContain("id=\"follow-notices\"");
        var notices = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/paskyra/pranesimai"));
        notices.ShouldContain("Kai Seimas balsuoja dėl sekamo projekto");
        notices.ShouldNotContain("id=\"followed-items\"");

        var bill = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/seimas/" + AppealSteps.ThirdBill));
        bill.ShouldContain("id=\"follow-toggle-bill\"");
        bill.ShouldContain("Nebesekti");

        using var visitor = NewBrowser();
        var forVisitor = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/p/" + ReasonsToComeSteps.Petraitis));
        forVisitor.ShouldContain("id=\"follow-mp\"");
        forVisitor.ShouldNotContain("Nebesekti");
    }
}
