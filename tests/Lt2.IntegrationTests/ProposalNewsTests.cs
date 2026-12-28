using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.33.8 through the follow job: members are told what became of a proposal they supported before it happened, once, by the
/// switch <c>proposals</c> and in their rhythm; no event names a person, no email says that the person supports the proposal, and
/// withdrawing the consent takes the emails not sent yet with it. The bill, its proposals and its votes are the test's own.
/// </summary>
public sealed class ProposalNewsTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9861";
    private const string Title = "Bandomoji pataisa, kurios pasiūlymų likimas pranešamas";
    private const string Family = "Mažesnis tarifas parduodant šeimos verslą";
    private const string Conclusion = "000000000009861aaaa0000000009861";
    private const long Refused = 99199861;
    private const long Final = 99199862;

    /// <summary>When the test started; the votes and the runs are at moments chosen from it.</summary>
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-4000-8000-00000000961{n}");

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ForgetRhythmPassesAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, @title);
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-00000000961' || n)::uuid, (SELECT id FROM parliament.bill WHERE number = @bill),
                   @bill, @on::date, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pranesamas' || n, false, NULL
            FROM generate_series(1, 2) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id) VALUES (@a, 1, 'Jonas Petraitis', NULL), (@b, 1, 'Ona Jonaitienė', NULL);
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            VALUES (@a, @family, 'Kas keistųsi.', 'ai', now(), now()), (@b, 'Pataisa įsigaliotų metais vėliau', 'Kas keistųsi.', 'moderator', now(), now());
            """,
            ("bill", Bill), ("title", Title), ("a", Id(1)), ("b", Id(2)), ("family", Family), ("on", VilniusTime.DateOf(_started).AddDays(-20)));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id IN (@a, @b)", ("a", Refused), ("b", Final));
        await Database.ExecuteAsync(
            "DELETE FROM parliament.conclusion_opinion WHERE document_id = @d; DELETE FROM parliament.conclusion_document WHERE id = @d", ("d", Conclusion));
        await Database.ForgetEventsAsync(Bill);
        await Database.UnfollowBillAsync(Bill);
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
    }

    private async Task RunAtAsync(DateTimeOffset now)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFollows>().RunAsync(now, TestContext.Current.CancellationToken);
    }

    private static async Task SupportAsync(TestBrowser browser, int n)
    {
        using var given = await browser.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Id(n)));
        given.StatusCode.ShouldBe(HttpStatusCode.OK, await given.Content.ReadAsStringAsync());
    }

    /// <summary>A member who supports the first proposal, since <paramref name="ago"/>.</summary>
    private async Task<(TestBrowser Browser, string Email)> SupporterAsync(TimeSpan ago)
    {
        var (browser, email) = await Factory.MemberAsync();
        await SupportAsync(browser, 1);
        await Database.ExecuteAsync("UPDATE appeals.proposal_support SET created_at = @t WHERE user_id = @u", ("t", (_started - ago).UtcDateTime), ("u", await Database.UserIdAsync(email)));
        return (browser, email);
    }

    private Task VoteAsync(long id, string wording, string kind, string stage, DateTimeOffset at, int votesFor = 0) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result, "for", against, abstain)
        SELECT @v, v.agenda_item_id, b.id, @at, @w, @k, @s, false, @f > 0, nullif(@f, 0), 44, 10 FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
        INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
        """, ("b", Bill), ("v", id), ("w", wording), ("k", kind), ("s", stage), ("at", at.UtcDateTime), ("f", votesFor));

    private Task RefusedAtAsync(DateTimeOffset at) =>
        VoteAsync(Refused, "Nepritarta – dėl J. Petraičio pasiūlymo, kuriam nepritarė pagrindinis komitetas", "Amendment", "Consideration", at);

    private async Task<JsonElement> LatestAsync(string email)
    {
        var raw = (await Database.LatestEmailAsync(MessageKinds.ProposalNewsEmail, email)).ShouldNotBeNull();
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.Clone();
    }

    private Task<long> ToldAsync(string email) => Database.EmailsAsync(MessageKinds.ProposalNewsEmail, email);

    private static List<string> Kinds(JsonElement email) => email.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("kind").GetString()!).ToList();

    [Fact]
    public async Task Supporters_are_told_of_the_opinion_the_Seimas_decision_and_the_final_vote_once_each_and_no_event_names_them()
    {
        var (member, email) = await SupporterAsync(TimeSpan.FromDays(10));
        using var _m = member;
        var (other, otherEmail) = await Factory.MemberAsync();
        using var _o = other;
        await SupportAsync(other, 2);
        await RunAtAsync(_started);
        (await ToldAsync(email)).ShouldBe(0, "nothing happened yet");

        // The conclusion is dated five days ago and the site read it an hour ago.
        var day = VilniusTime.DateOf(_started).AddDays(-5);
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.conclusion_document (id, bill_number, day, found_at, read_at, status, attempts) VALUES (@d, @b, @day, @at, @at, 'saved', 1);
            INSERT INTO parliament.conclusion_opinion (document_id, position, makers, proposed_on, part, opinion) VALUES (@d, 1, 'Seimo narys J.Petraitis', @on, NULL, 'rejected');
            """, ("d", Conclusion), ("b", Bill), ("day", day), ("at", _started.AddHours(-1).UtcDateTime), ("on", VilniusTime.DateOf(_started).AddDays(-20)));
        await RunAtAsync(_started.AddMinutes(1));
        await RunAtAsync(_started.AddMinutes(16));
        (await ToldAsync(email)).ShouldBe(1, "once");
        var told = await LatestAsync(email);
        Kinds(told).ShouldBe(["opinion"]);
        (told.GetProperty("billNumber").GetString(), told.GetProperty("title").GetString(), told.GetProperty("titleByAi").GetBoolean()).ShouldBe((Bill, Family, true));
        told.GetProperty("proposalPath").GetString().ShouldBe(Lt2.Vocabulary.BillTextLinks.ToProposal(Bill, Id(1)));
        told.GetProperty("stopToken").GetString().ShouldNotBeNullOrEmpty();
        told.GetRawText().ShouldNotContain("support", Case.Insensitive);

        await RefusedAtAsync(_started.AddMinutes(20));
        await RunAtAsync(_started.AddMinutes(31));
        (await ToldAsync(email)).ShouldBe(2);
        var line = (await LatestAsync(email)).GetProperty("lines").EnumerateArray().ShouldHaveSingleItem();
        (line.GetProperty("kind").GetString(), line.GetProperty("outcome").GetString(), line.GetProperty("mayReturn").GetBoolean()).ShouldBe(("decided", "rejected", true));

        await VoteAsync(Final, "Pritarta – dėl šio įstatymo priėmimo", "StageResult", "Adoption", _started.AddMinutes(40), 74);
        await RunAtAsync(_started.AddMinutes(46));
        (await ToldAsync(email)).ShouldBe(3);
        var last = await LatestAsync(email);
        Kinds(last).ShouldBe(["decided", "final-vote"], "the last email says all of it");
        last.GetProperty("lines")[0].GetProperty("mayReturn").GetBoolean().ShouldBeFalse();
        last.GetProperty("lines")[1].GetProperty("for").GetInt32().ShouldBe(74);
        last.GetProperty("notKnown").GetBoolean().ShouldBeFalse();

        // The other proposal had only the bill's end, and nothing tells whether it is in the bill.
        (await ToldAsync(otherEmail)).ShouldBe(1);
        Kinds(await LatestAsync(otherEmail)).ShouldBe(["final-vote"]);
        (await LatestAsync(otherEmail)).GetProperty("notKnown").GetBoolean().ShouldBeTrue();

        await RunAtAsync(_started.AddMinutes(61));
        ((await ToldAsync(email)), await ToldAsync(otherEmail)).ShouldBe((3L, 1L));
        var user = await Database.UserIdAsync(email);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.bill_event e WHERE bill_number = @b AND kind = 'proposal'", ("b", Bill))).ShouldBe(4);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.bill_event e WHERE bill_number = @b AND (e::text LIKE '%' || @u || '%' OR e::text LIKE '%' || replace(@u, '-', '') || '%')", ("b", Bill), ("u", user.ToString())))
            .ShouldBe(0, "an event holds the proposal and no person");
    }

    [Fact]
    public async Task Who_supported_it_afterwards_or_took_the_support_back_or_turned_the_switch_off_is_not_told()
    {
        var (before, beforeEmail) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _b = before;
        var (after, afterEmail) = await SupporterAsync(TimeSpan.FromMinutes(30));
        using var _a = after;
        var (gone, goneEmail) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _g = gone;
        (await gone.SendAsync(HttpMethod.Delete, ParliamentRoutes.ProposalSupportOf(Bill, Id(1)))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (quiet, quietEmail) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _q = quiet;
        (await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).Proposals.ShouldBeTrue("on at first");
        using (var off = await quiet.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Planned = true, Voted = true, Proposals = false }))
        {
            off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).Proposals.ShouldBeFalse();
        await RefusedAtAsync(_started.AddHours(-1));
        await RunAtAsync(_started.AddMinutes(1));
        (await ToldAsync(beforeEmail)).ShouldBe(1);
        (await ToldAsync(afterEmail)).ShouldBe(0, "the vote was before their support");
        (await ToldAsync(goneEmail)).ShouldBe(0);
        (await ToldAsync(quietEmail)).ShouldBe(0);
    }

    [Fact]
    public async Task A_vote_first_seen_after_three_days_is_never_sent_and_one_undone_before_the_daily_email_is_left_out()
    {
        var (member, email) = await SupporterAsync(TimeSpan.FromDays(12));
        using var _m = member;
        await RefusedAtAsync(_started.AddDays(-4));
        await RunAtAsync(_started);
        (await ToldAsync(email)).ShouldBe(0);
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @v", ("v", Refused));
        await Database.ForgetEventsAsync(Bill);

        await ChooseAsync(member, NoticeFrequencies.Daily);
        await RefusedAtAsync(_started.AddHours(-1));
        await RunAtAsync(_started.AddMinutes(1));
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @v", ("v", Refused));
        await RunAtAsync(Morning());
        (await ToldAsync(email)).ShouldBe(0, "the Seimas's data no longer has the vote");
    }

    [Fact]
    public async Task A_withdrawn_proposal_and_a_rejected_bill_are_told_and_an_end_is_not_told_of_the_withdrawn_one()
    {
        var (member, email) = await SupporterAsync(TimeSpan.FromDays(3));
        using var _m = member;
        var (other, otherEmail) = await Factory.MemberAsync();
        using var _o = other;
        await SupportAsync(other, 2);
        await Database.ExecuteAsync("UPDATE parliament.bill_proposal SET withdrawn = true, withdrawn_at = @t WHERE id = @i", ("i", Id(1)), ("t", _started.AddMinutes(-5).UtcDateTime));
        await RunAtAsync(_started.AddMinutes(1));
        Kinds(await LatestAsync(email)).ShouldBe(["withdrawn"]);

        var closed = _started.AddMinutes(5);
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_outcome (bill_id, outcome, decided_on, attempts) SELECT id, 'rejected', @d, 0 FROM parliament.bill WHERE number = @b;
            UPDATE parliament.bill SET e_seimas_url = 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000aaaa11f1aaaa000000009861' WHERE number = @b;
            """, ("b", Bill), ("d", VilniusTime.DateOf(_started)));
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Lt2.Appeals.IAppealsMaintenance>().CloseFinishedAsync(CancellationToken.None);
        }

        await RunAtAsync(closed);
        var end = (await LatestAsync(otherEmail)).GetProperty("lines").EnumerateArray().ShouldHaveSingleItem();
        end.GetProperty("kind").GetString().ShouldBe("bill-rejected");
        end.GetProperty("on").GetString().ShouldBe(VilniusTime.DateOf(_started).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        (await ToldAsync(email)).ShouldBe(1, "a withdrawn proposal had ended already");
    }

    /// <summary>What waits to be sent would tell of a support that the withdrawn consent deleted, so it goes in the same transaction, and other notices stay.</summary>
    [Fact]
    public async Task Withdrawing_the_consent_takes_the_emails_not_sent_yet_with_it_alone_and_inside_a_gathered_one()
    {
        var (alone, aloneEmail) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _a = alone;
        var (daily, dailyEmail) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _d = daily;
        await daily.FollowBillAsync(Bill);
        await Database.AgeFollowsAsync(dailyEmail, TimeSpan.FromDays(2));
        await ChooseAsync(daily, NoticeFrequencies.Daily);
        await RefusedAtAsync(_started.AddHours(-2));
        await VoteAsync(Final, "Pritarta – dėl pritarimo po svarstymo", "StageResult", "Consideration", _started.AddHours(-1), 74);
        await RunAtAsync(_started.AddMinutes(1));
        await RunAtAsync(Morning());
        (await ToldAsync(aloneEmail)).ShouldBe(1);
        var gathered = (await Database.InboxAsync(dailyEmail)).Single(m => m.Kind == MessageKinds.GatheredNoticesEmail).Payload;
        gathered.GetProperty("notices").EnumerateArray().Select(n => n.GetProperty("kind").GetString()).ShouldBe([MessageKinds.FollowVotedEmail, MessageKinds.ProposalNewsEmail], ignoreOrder: true);

        foreach (var browser in new[] { alone, daily })
        {
            (await browser.SendAsync(HttpMethod.Delete, ApiRoutes.Me.PositionConsent)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await ToldAsync(aloneEmail)).ShouldBe(0);
        (await ToldAsync(dailyEmail)).ShouldBe(0);
        (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, dailyEmail)).ShouldBe(1, "the followed bill's vote is still told");
    }

    /// <summary>
    /// The job reads who supports what before it writes the emails: a consent withdrawn, or an account deleted, between the two
    /// waits for the job and takes the email it wrote. The test stands for the job: it holds the job's lock and writes the email.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_withdrawal_during_the_jobs_run_takes_the_email_that_run_writes(bool deletesTheAccount)
    {
        var (browser, email) = await SupporterAsync(TimeSpan.FromDays(2));
        using var _b = browser;
        Task<HttpResponseMessage> withdrawing;
        await using (var run = await Database.HoldLockAsync("lt2.follows.delivery"))
        {
            withdrawing = browser.SendAsync(HttpMethod.Delete, deletesTheAccount ? ApiRoutes.Me.Root : ApiRoutes.Me.PositionConsent);
            await Database.WaitingForLockAsync("lt2.follows.delivery", withdrawing);
            await run.ExecuteAsync(
                """
                INSERT INTO notify.outbox (id, kind, payload, recipient, created_at, due_at, attempts)
                VALUES (gen_random_uuid(), @kind, jsonb_build_object('to', @to::text), lower(@to), now(), now() + interval '1 hour', 0)
                """,
                ("kind", MessageKinds.ProposalNewsEmail), ("to", email));
            await run.ReleaseAsync();
        }

        using var withdrawn = await withdrawing;
        withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE recipient = lower(@to) AND kind = @kind", ("to", email), ("kind", MessageKinds.ProposalNewsEmail))).ShouldBe(0);
    }

    private DateTimeOffset Morning() => VilniusTime.StartOf(VilniusTime.DateOf(_started.AddMinutes(1)).AddDays(1)).AddHours(8).AddMinutes(30);

    private static async Task ChooseAsync(TestBrowser browser, string frequency)
    {
        using var chosen = await browser.SendAsync(HttpMethod.Put, NoticeFrequencyRoutes.Mine, new NoticeFrequencyRequest { Frequency = frequency });
        chosen.StatusCode.ShouldBe(HttpStatusCode.NoContent, await chosen.Content.ReadAsStringAsync());
    }
}
