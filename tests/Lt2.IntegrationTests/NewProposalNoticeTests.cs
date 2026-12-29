using System.Globalization;
using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Follows;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.33.9 and 8.24.2 through the follow job: a bill's followers are told how many proposals to change it were registered, at
/// most one email a bill a day, by the switch <c>newProposals</c> and in their rhythm; and an email that goes anyway says how many
/// arguments are new on the bills the person follows, each argument once and never as a reason for an email. The bill and its
/// proposals are the test's own; the runs are at moments chosen from midday, so none crosses midnight unless it means to.
/// </summary>
public sealed class NewProposalNoticeTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9871";
    private const string Title = "Bandomoji pataisa, kurios sekėjams pranešama apie pasiūlymus";
    private const long Vote = 99199871;

    /// <summary>Midday in Vilnius of the day after tomorrow: later than anything the test's requests write.</summary>
    private readonly DateTimeOffset _noon = VilniusTime.StartOf(VilniusTime.DateOf(DateTimeOffset.UtcNow).AddDays(2)).AddHours(12);

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        await Database.ForgetRhythmPassesAsync();
        await Database.ExecuteAsync("INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, @title)", ("bill", Bill), ("title", Title));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await CleanAsync();

    private async Task CleanAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @v", ("v", Vote));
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

    /// <summary>The import first had this many proposals at <paramref name="listed"/>, registered so many days before.</summary>
    private Task ListAsync(int count, DateTimeOffset? listed, int registeredBefore = 1, bool withdrawn = false) => Database.ExecuteAsync(
        """
        INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, listed_at)
        SELECT gen_random_uuid(), b.id, @b, @on::date, 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/' || gen_random_uuid(), @w, @at
        FROM generate_series(1, @n), parliament.bill b WHERE b.number = @b
        """,
        ("b", Bill), ("n", count), ("on", VilniusTime.DateOf(listed ?? _noon).AddDays(-registeredBefore)), ("w", withdrawn), ("at", (object?)listed?.UtcDateTime ?? DBNull.Value));

    private Task VoteAsync(DateTimeOffset at, string stage = "Consideration") => Database.ExecuteAsync(
        """
        INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, kind, stage, is_consensus, has_result, "for", against, abstain)
        SELECT @v, v.agenda_item_id, b.id, @at, 'Pritarta', 'StageResult', @s, false, true, 74, 44, 10 FROM parliament.vote v, parliament.bill b WHERE v.id = 99100102 AND b.number = @b;
        INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @v ON CONFLICT DO NOTHING;
        """, ("b", Bill), ("v", Vote), ("s", stage), ("at", at.UtcDateTime));

    private async Task<(TestBrowser Browser, string Email)> FollowerAsync(string? frequency = null)
    {
        var (browser, email) = await Factory.MemberAsync();
        await browser.FollowBillAsync(Bill);
        if (frequency is not null)
        {
            using var chosen = await browser.SendAsync(HttpMethod.Put, NoticeFrequencyRoutes.Mine, new NoticeFrequencyRequest { Frequency = frequency });
            chosen.StatusCode.ShouldBe(HttpStatusCode.NoContent, await chosen.Content.ReadAsStringAsync());
        }

        return (browser, email);
    }

    private async Task<List<int>> CountsAsync(string email)
    {
        using var told = JsonDocument.Parse(await Database.NoticesAsync(MessageKinds.FollowProposalsEmail, email));
        return told.RootElement.EnumerateArray().Select(p => p.GetProperty("count").GetInt32()).ToList();
    }

    private static List<(string Bill, int Count)> Arguments(JsonElement email) =>
        email.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object
            ? a.GetProperty("bills").EnumerateArray().Select(b => (b.GetProperty("billNumber").GetString()!, b.GetProperty("count").GetInt32())).ToList()
            : [];

    private static async Task WriteAsync(TestBrowser browser, string text)
    {
        using var written = await browser.WriteReasonAsync(Bill, "for", text);
        written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Followers_get_one_email_a_day_with_how_many_proposals_came_and_the_later_ones_the_next_day()
    {
        var (member, email) = await FollowerAsync();
        using var _m = member;
        await ListAsync(2, _noon.AddMinutes(-20), registeredBefore: 1);
        await ListAsync(1, _noon.AddMinutes(-20), registeredBefore: 3);
        await RunAtAsync(_noon);
        await RunAtAsync(_noon.AddMinutes(15));
        (await CountsAsync(email)).ShouldBe([3], "one email for all of an import, once");
        using var told = JsonDocument.Parse((await Database.LatestEmailAsync(MessageKinds.FollowProposalsEmail, email))!);
        told.RootElement.GetProperty("latestOn").GetString().ShouldBe(VilniusTime.DateOf(_noon).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        told.RootElement.GetProperty("proposalsPath").GetString().ShouldBe(Lt2.Vocabulary.BillTextLinks.ToProposals(Bill));

        await ListAsync(1, _noon.AddHours(5));
        await RunAtAsync(_noon.AddHours(5).AddMinutes(10));
        await ListAsync(4, _noon.AddHours(11));
        await RunAtAsync(_noon.AddHours(11).AddMinutes(10));
        (await CountsAsync(email)).ShouldBe([3], "the day's one email went");
        await RunAtAsync(_noon.AddHours(20));
        (await CountsAsync(email)).ShouldBe([3, 5], "both later imports in the next day's one");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.bill_event WHERE bill_number = @b AND kind = 'proposed'", ("b", Bill))).ShouldBe(3, "one event an import, not one a proposal");
    }

    [Fact]
    public async Task Proposals_from_before_the_follow_old_ones_withdrawn_ones_and_a_finished_bills_are_not_told()
    {
        await ListAsync(5, DateTimeOffset.UtcNow.AddHours(-1));
        var (member, email) = await FollowerAsync();
        using var _m = member;
        await RunAtAsync(DateTimeOffset.UtcNow.AddMinutes(1));
        (await CountsAsync(email)).ShouldBeEmpty("they were on the bill's page when the person followed it");

        await ListAsync(7, null);
        await ListAsync(8, _noon.AddMinutes(-20), registeredBefore: 40);
        await ListAsync(1, _noon.AddMinutes(-20), withdrawn: true);
        await RunAtAsync(_noon);
        (await CountsAsync(email)).ShouldBeEmpty();

        await ListAsync(3, _noon.AddMinutes(5));
        await RunAtAsync(_noon.AddMinutes(8));
        (await CountsAsync(email)).ShouldBe([3], "a reading with nothing to tell does not use up the day's one email");

        await Database.ForgetEventsAsync(Bill);
        await Database.ExecuteAsync("DELETE FROM parliament.bill_proposal WHERE revision = @b", ("b", Bill));
        await ListAsync(2, _noon.AddMinutes(20));
        await VoteAsync(_noon.AddMinutes(10), "Adoption");
        await RunAtAsync(_noon.AddMinutes(30));
        (await CountsAsync(email)).ShouldBe([3], "the Seimas no longer considers them");
        (await Database.EmailsAsync(MessageKinds.FollowVotedEmail, email)).ShouldBe(1, "the run had something to tell");
    }

    /// <summary>
    /// A moderator closed the record before the open data says that the bill ended (design 8.33.9): the bill's page says the proposals are no
    /// longer considered, so nobody is told of them, in any rhythm; the day's one email is not used up by them.
    /// </summary>
    [Fact]
    public async Task Proposals_of_a_bill_whose_record_a_moderator_closed_are_not_told()
    {
        var (member, email) = await FollowerAsync();
        using var _m = member;
        var (daily, dailyEmail) = await FollowerAsync(NoticeFrequencies.Daily);
        using var _d = daily;
        var moderator = (await StaffMembers.SharedAsync(Factory, Database, "moderator")).Browser;
        var record = await moderator.RecordIdAsync(Bill);
        await ListAsync(3, _noon.AddMinutes(-20));
        using (var closed = await moderator.PostAsync(AppealRoutes.With(AppealRoutes.CloseRecord, record), new CloseRecordRequest
        {
            Reason = "withdrawn", DecidedOn = ReasonsToComeSteps.VilniusToday(), SourceUrl = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/bandymas", Statement = "Iniciatoriai atsiėmė.",
        }))
        {
            closed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await closed.Content.ReadAsStringAsync());
        }

        await RunAtAsync(_noon);
        (await CountsAsync(email)).ShouldBeEmpty();

        using (var reopened = await moderator.PostAsync(AppealRoutes.With(AppealRoutes.ReopenRecord, record), new StatementRequest { Statement = "Uždaryta per klaidą." }))
        {
            reopened.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reopened.Content.ReadAsStringAsync());
        }

        await ListAsync(1, _noon.AddMinutes(20));
        await RunAtAsync(_noon.AddMinutes(30));
        (await CountsAsync(email)).ShouldBe([1], "the same day: the closed record's used up nothing");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET status = 'closed', closed_at = now() WHERE bill_number = @b", ("b", Bill));
        await RunAtAsync(_noon.AddHours(20).AddMinutes(30));
        (await CountsAsync(dailyEmail)).ShouldBeEmpty("closed again by the time the morning's email is made");
    }

    /// <summary>An email counts to two minutes before its run, that moment included, and the next one from after it: each argument once.</summary>
    [Fact]
    public async Task An_argument_of_the_very_moment_an_email_counts_to_is_counted_once()
    {
        var (member, email) = await FollowerAsync();
        using var _m = member;
        var (first, firstEmail) = await Factory.MemberAsync();
        using var _f = first;
        await WriteAsync(first, "Slaptas pirmas argumentas apie šią pataisą.");
        var (second, secondEmail) = await Factory.MemberAsync();
        using var _s = second;
        await WriteAsync(second, "Slaptas antras argumentas apie šią pataisą.");
        async Task PublishedAtAsync(string author, DateTimeOffset at) => await Database.ExecuteAsync(
            "UPDATE appeals.reason SET first_public_at = @at WHERE author_user_id = @u", ("at", at.UtcDateTime), ("u", await Database.UserIdAsync(author)));
        var run = _noon.AddMinutes(15);
        await PublishedAtAsync(firstEmail, run.AddMinutes(-2).AddSeconds(-1));
        await PublishedAtAsync(secondEmail, run.AddMinutes(-2));

        await VoteAsync(_noon.AddMinutes(5));
        await RunAtAsync(run);
        Arguments((await Database.InboxAsync(email))[^1].Payload).ShouldBe([(Bill, 2)]);

        await PublishedAtAsync(firstEmail, run.AddMinutes(-2).AddSeconds(1));
        await ListAsync(1, run.AddMinutes(5));
        await RunAtAsync(run.AddMinutes(15));
        Arguments((await Database.InboxAsync(email))[^1].Payload).ShouldBe([(Bill, 1)], "a second later is the next email's, and the moment itself is not told twice");
    }

    [Fact]
    public async Task The_switch_and_the_daily_choice_hold_for_them_as_for_every_kind()
    {
        var (quiet, quietEmail) = await FollowerAsync();
        using var _q = quiet;
        (await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).NewProposals.ShouldBeTrue("on at first");
        using (var off = await quiet.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { NewProposals = false }))
        {
            off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await quiet.GetJsonAsync<NoticeSettingsResponse>(FollowRoutes.Notices)).ShouldSatisfyAllConditions(n => n.NewProposals.ShouldBeFalse(), n => n.Proposals.ShouldBeTrue("the supported proposals' switch is another"));
        var (daily, dailyEmail) = await FollowerAsync(NoticeFrequencies.Daily);
        using var _d = daily;
        await ListAsync(2, _noon.AddMinutes(-20));
        await RunAtAsync(_noon);
        await ListAsync(1, _noon.AddHours(5));
        await RunAtAsync(_noon.AddHours(6));
        (await CountsAsync(dailyEmail)).ShouldBeEmpty("a daily choice waits for the morning");
        await RunAtAsync(_noon.AddHours(20).AddMinutes(30));
        (await CountsAsync(dailyEmail)).ShouldBe([3], "everything since the last morning in one line");
        (await CountsAsync(quietEmail)).ShouldBeEmpty();
    }

    [Fact]
    public async Task New_arguments_send_nothing_by_themselves_and_are_counted_once_in_an_email_that_goes_anyway()
    {
        var (member, email) = await FollowerAsync();
        using var _m = member;
        var (quiet, quietEmail) = await FollowerAsync();
        using var _q = quiet;
        using (var off = await quiet.SendAsync(HttpMethod.Put, FollowRoutes.Notices, new NoticeSettingsRequest { Voted = false }))
        {
            off.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var (first, _) = await Factory.MemberAsync();
        using var _f = first;
        await WriteAsync(first, "Slaptas pirmas argumentas apie šią pataisą.");
        var (second, _) = await Factory.MemberAsync();
        using var _s = second;
        await WriteAsync(second, "Slaptas antras argumentas apie šią pataisą.");
        await WriteAsync(member, "Paties sekėjo argumentas apie šią pataisą.");
        await RunAtAsync(_noon);
        (await Database.InboxAsync(email)).ShouldNotContain(m => m.Kind == MessageKinds.GatheredNoticesEmail, "arguments never cause an email");

        await VoteAsync(_noon.AddMinutes(5));
        await RunAtAsync(_noon.AddMinutes(15));
        var (_, voted) = (await Database.InboxAsync(email)).Single(m => m.Kind == MessageKinds.GatheredNoticesEmail);
        voted.GetProperty("notices").EnumerateArray().ShouldHaveSingleItem().GetProperty("kind").GetString().ShouldBe(MessageKinds.FollowVotedEmail);
        Arguments(voted).ShouldBe([(Bill, 2)], "never the person's own");
        voted.GetRawText().ShouldNotContain("Slaptas");
        (await Database.InboxAsync(quietEmail)).ShouldNotContain(m => m.Kind == MessageKinds.GatheredNoticesEmail);

        // Counted once: the next email has none to count, so it is the email it would be alone.
        await ListAsync(1, _noon.AddMinutes(20));
        await RunAtAsync(_noon.AddMinutes(30));
        (await Database.InboxAsync(email))[^1].Kind.ShouldBe(MessageKinds.FollowProposalsEmail);
        var other = (await Database.InboxAsync(quietEmail))[^1].Payload;
        Arguments(other).ShouldBe([(Bill, 3)], "whoever had no email yet is told of all of them");
    }
}
