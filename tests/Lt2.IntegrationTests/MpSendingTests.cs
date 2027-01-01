using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Digests;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.19.1 to 8.19.3, 8.19.5: summaries really sent. Off: dry runs and nothing for MPs in the outbox; on: a summary prepared
/// the day before goes at its time, approved or not, unless a moderator declines it; the two locks; who receives one; the
/// introduction letter once per MP.
/// </summary>
public sealed class MpSendingTests(DatabaseFixture database) : ApiTest(database)
{
    private async Task<(StaffMember Moderator, StaffMember Admin, PreparedBill Bill, DateOnly Monday)> SummaryWeekAsync(int weeks, string bill = AppealSteps.ThirdBill)
    {
        var (moderator, admin) = await StaffAsync();
        await admin.SetFreshAsync("Digest:ThresholdMinimum", 1);
        var monday = ReasonsToComeSteps.MondayInWeeks(weeks);
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        var prepared = await Database.PrepareBillAsync(member, moderator.Browser, bill, "against", threshold: 1);
        await Database.PlanAsync(bill, monday.AddDays(3));
        return (moderator, admin, prepared, monday);
    }

    private async Task CleanUpAsync(StaffMember admin, string bill = AppealSteps.ThirdBill)
    {
        await admin.ResetFreshAsync("Digest:Sending");
        await admin.ResetFreshAsync("Digest:ThresholdMinimum");
        await admin.ResetFreshAsync("Digest:MaxPerWeek");
        await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number IN ('XVP-0618', 'XVP-0533', 'XVP-0412')");
        await Database.ResetMpMailAsync();
        await Database.FreeBillAsync(bill);
    }

    /// <summary>
    /// A run that writes one email per MP reads the MPs' links in one query and writes the outbox rows in one command, whatever
    /// the number of MPs.
    /// </summary>
    private static void FixedRoundTrips(IReadOnlyList<string> commands, string what)
    {
        commands.Count(c => c.Contains("INSERT INTO notify.outbox", StringComparison.Ordinal)).ShouldBe(1, what + ": one command writes every email");
        commands.Count(c => c.Contains("FROM notify.mp_mail_token", StringComparison.Ordinal)).ShouldBe(1, what + ": one query reads the links");
    }

    [Fact]
    public async Task With_sending_off_a_summary_stays_a_dry_run_and_nothing_for_an_mp_reaches_the_outbox()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(22);
        try
        {
            // Even with the letter sent, the setting off keeps it a dry run.
            (await admin.IntroduceAsync()).ShouldBeGreaterThan(0);
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            weekly.Status.ShouldBe("dry-run");
            (await Database.MpMailAsync()).ShouldBeEmpty("design 8.19.8: with sending off nothing for MPs is in the outbox");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r AND status = 'dry-run'", ("r", weekly.Id))).ShouldBe(weekly.MpCount);
            (await Database.ScalarAsync<DateTime?>("SELECT first_summarised_at FROM appeals.bill_record WHERE bill_number = 'XVP-0618'")).ShouldBeNull("a dry run does not count as summarised");

            using var stranger = NewBrowser();
            var html = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            html.ShouldContain("Bandomoji suvestinė: niekam nesiųsta");
            html.ShouldContain("Bandymas: suvestinės sudaromos, bet Seimo nariams nesiunčiamos.");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.1: the worker is another process than the one sending is switched off in, with a cache of its own. A summary whose time
    /// comes right after that is a dry run all the same.
    /// </summary>
    [Fact]
    public async Task A_worker_that_has_just_read_that_sending_is_on_sends_nothing_once_it_is_off()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(80);
        await using var worker = Factory.WithWebHostBuilder(_ => { });
        async Task<T> WorkAsync<T>(Func<IServiceProvider, Task<T>> work)
        {
            await using var scope = worker.Services.CreateAsyncScope();
            return await work(scope.ServiceProvider);
        }

        Task<string> AsReadThereAsync() => WorkAsync(s => s.GetRequiredService<ISettings>().GetAsync(SettingKeys.DigestSending, TestContext.Current.CancellationToken));
        try
        {
            (await admin.IntroduceAsync()).ShouldBeGreaterThan(0);
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            (await AsReadThereAsync()).ShouldBe("automatic");

            await admin.SetFreshAsync("Digest:Sending", "off");
            (await AsReadThereAsync()).ShouldBe("automatic", "its cache still says on, or this test shows nothing");
            var run = (await WorkAsync(s => s.GetRequiredService<IDigests>().RunDueAsync(MpSendingSteps.At(monday, 7, 5), TestContext.Current.CancellationToken))).Single();

            run.Status.ShouldBe("dry-run");
            (await Database.MpMailAsync()).ShouldBeEmpty();
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    [Fact]
    public async Task A_summary_prepared_the_day_before_goes_at_its_time_whether_approved_or_not_and_each_mp_gets_one_email_with_both_sides()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, bill, monday) = await SummaryWeekAsync(24);
        using var counter = new CommandCounter();
        try
        {
            var (introduced, introductionCommands) = await counter.TracedAsync(admin.Browser.Client, () => admin.IntroduceAsync());
            introduced.ShouldBeGreaterThan(2, "several MPs, so the round trips below would show a query per MP");
            FixedRoundTrips(introductionCommands, "the introduction letter");
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var since = await Database.ScalarAsync<DateTime>("SELECT clock_timestamp()");

            // Owner, 2026-11-17: prepared on Sunday at the same time, 24 hours ahead; nothing goes to MPs yet and nothing is public.
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 6, 55))).ShouldBeEmpty("before Sunday 07:00");
            var prepared = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single();
            (prepared.Status, prepared.Kind, prepared.RunDate).ShouldBe(("prepared", "weekly", monday));
            prepared.DueAt.ShouldBe(MpSendingSteps.At(monday, 7).ToUniversalTime());
            (await Database.MpMailAsync(kind: "email.mp-digest")).ShouldBeEmpty("a prepared summary queues nothing for MPs");
            using var stranger = NewBrowser();
            var date = monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            (await stranger.Client.GetAsync("/suvestines/" + date)).StatusCode.ShouldBe(HttpStatusCode.NotFound, "the public copy is made when it goes");

            // The moderators' screen lists it first, with the sending state and what it would hold, the MPs only counted.
            var screen = await moderator.Browser.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation);
            (screen.Sending, screen.SendingSetting, screen.Lock).ShouldBe(("automatic", "automatic", null));
            (await stranger.GetJsonAsync<DigestSendingResponse>(DigestRoutes.Sending)).Sending.ShouldBe("automatic", "the pages' own read of sending, public");
            screen.Runs[0].Id.ShouldBe(prepared.Id);
            screen.Runs[0].MpCount.ShouldBe(introduced);
            screen.Runs[0].Items.ShouldContain(i => i.BillNumber == AppealSteps.ThirdBill);
            JsonSerializer.Serialize(screen).ShouldNotContain("Uosytė", customMessage: "no MP is named on the screen");
            (await stranger.Client.GetAsync(DigestRoutes.Moderation)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await stranger.Client.PostAsync(DigestRoutes.ApproveOf(prepared.Id), null)).StatusCode.ShouldNotBe(HttpStatusCode.OK);

            // "Patvirtinti" needs no fresh passkey confirmation (it sends nothing) and is pressed once.
            await Database.ExecuteAsync(
                "UPDATE identity.session SET passkey_confirmed_at = now() - interval '11 minutes' WHERE user_id = @u", ("u", await Database.UserIdAsync(moderator.Email)));
            using (var approved = await moderator.ApproveDigestAsync(prepared.Id))
            {
                approved.StatusCode.ShouldBe(HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
                var marked = await approved.ReadAsync<DigestRunResponse>();
                marked.Status.ShouldBe("prepared", "it still goes at its own time");
            }

            using (var again = await admin.ApproveDigestAsync(prepared.Id))
            {
                await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "digest.not-prepared");
            }

            (await moderator.Browser.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation)).Runs[0].ApprovedAt.ShouldNotBeNull();
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 6, 55))).ShouldBeEmpty("approved, it still waits for its time");
            (await Database.MpMailAsync(kind: "email.mp-digest")).ShouldBeEmpty();

            var (runs, goCommands) = await counter.RunTracedAsync(() => Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5)));
            var run = runs.Single();
            run.Status.ShouldBe("sent");
            FixedRoundTrips(goCommands, "the summary going");
            run.SentCount.ShouldBe(introduced);
            var weekly = run;

            // One email per MP, to the official address, with both sides and the links.
            var emails = await Database.MpMailAsync(kind: "email.mp-digest");
            emails.Count.ShouldBe(introduced);
            emails.Select(e => e.To).Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(introduced, "one email per MP");
            emails.ShouldAllBe(e => e.To.EndsWith("@lrs.lt", StringComparison.OrdinalIgnoreCase));
            var uosyte = emails.Single(e => e.To == MpSteps.Uosyte.Address);
            uosyte.Payload.GetProperty("recipient").GetString().ShouldBe("official");
            uosyte.Payload.GetProperty("bills")[0].GetProperty("item").GetProperty("against").GetInt32().ShouldBe(1);
            var stored = await Database.ScalarAsync<int?>("SELECT for_reason_count FROM notify.digest_item WHERE run_id = @r AND bill_number = @b", ("r", weekly.Id), ("b", uosyte.Payload.GetProperty("bills")[0].GetProperty("item").GetProperty("billNumber").GetString()!));
            stored.ShouldNotBeNull();
            uosyte.Payload.GetProperty("bills")[0].GetProperty("item").GetProperty("forReasonCount").GetInt32().ShouldBe(stored.Value, "the email carries the stored number of arguments");
            uosyte.Payload.GetProperty("preferencesPath").GetString()!.ShouldStartWith(MpMailRoutes.PreferencesPage + "/");
            uosyte.Payload.GetProperty("unsubscribePath").GetString()!.ShouldEndWith("/stop");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("queued");
            (await Database.ScalarAsync<DateTime?>("SELECT first_summarised_at FROM appeals.bill_record WHERE id = @r", ("r", bill.Id)))
                .ShouldNotBeNull("design 8.12.2: a summary really sent counts as summarised");

            // Sent once: a later run of the job sends nothing again.
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 9))).ShouldBeEmpty();
            (await Database.MpMailAsync(kind: "email.mp-digest")).Count.ShouldBe(introduced);

            // The public copy says how many and when, never which MPs; the moderator is audited and named nowhere public.
            var page = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/suvestines/" + date));
            page.ShouldContain($"Išsiųsta Seimo nariams: {introduced}");
            page.ShouldNotContain("Bandymas: suvestinės sudaromos");
            page.ShouldNotContain("Uosytė");
            var api = await stranger.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday));
            JsonSerializer.Serialize(api).ShouldNotContain("lrs.lt");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'digest.sent' AND target = @t AND actor_user_id IS NULL", ("t", "digest:" + weekly.Id))).ShouldBe(1, "the system let it go");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'digest.approved' AND target = @t AND actor_role = 'moderator'", ("t", "digest:" + weekly.Id))).ShouldBe(1);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE details::text LIKE '%@%' AND occurred_at >= @s", ("s", since))).ShouldBe(0, "no address in an audit detail");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.36 (owner, 2027-01-01): an MP's summary says how many texts mention the MP and how many are about their bills and
    /// proposals, since the summary before it; numbers alone, nothing in an email to an MP nobody wrote about, and nothing public.
    /// </summary>
    [Fact]
    public async Task A_summary_tells_an_mp_how_many_texts_are_about_them_since_the_one_before()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(93);
        try
        {
            await admin.IntroduceAsync();
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var (author, _) = await Factory.MemberAsync();
            using var _a = author;
            await Database.ExecuteAsync(
                "INSERT INTO parliament.bill_initiator (bill_id, position, person_id) SELECT b.id, 1, p.id FROM parliament.bill b, parliament.person p WHERE b.number = @b AND p.seimas_person_id = @p",
                ("b", AppealSteps.ThirdBill), ("p", MpSteps.Uosyte.SeimasPersonId));
            var reason = (await author.AllReasonsAsync(AppealSteps.ThirdBill)).ShouldHaveSingleItem().Id;
            async Task WriteAsync(DateTimeOffset at, params StandInMp[] mentioned)
            {
                var slugs = new List<string>();
                foreach (var mp in mentioned)
                {
                    slugs.Add((await Database.SlugAsync(mp))!);
                }

                using var written = await author.PostAsync(CommentRoutes.ThreadOf("reason", reason), new CommentRequest { Text = "Slaptas klausimas Seimo nariui.", MpSlugs = slugs });
                written.StatusCode.ShouldBe(HttpStatusCode.Created, await written.Content.ReadAsStringAsync());
                await Database.ExecuteAsync("UPDATE appeals.comment SET created_at = @at WHERE id = @id", ("at", at.ToUniversalTime()), ("id", (await written.ReadAsync<CommentCreatedResponse>()).Id));
            }

            await WriteAsync(MpSendingSteps.At(monday.AddDays(-8), 12), MpSteps.Uosyte); // before the first one's seven days
            await WriteAsync(MpSendingSteps.At(monday.AddDays(-2), 12), MpSteps.Uosyte, MpSteps.Berzinyte);
            await WriteAsync(MpSendingSteps.At(monday.AddDays(-1), 12));
            await WriteAsync(MpSendingSteps.At(monday.AddDays(1), 12), MpSteps.Berzinyte);

            await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5));
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Of("weekly").Status.ShouldBe("sent");
            var first = await Database.MpMailAsync(kind: "email.mp-digest");
            Texts(first, MpSteps.Uosyte).ShouldBe((monday.AddDays(-7), 1, 2));
            Texts(first, MpSteps.Berzinyte).ShouldBe((monday.AddDays(-7), 1, 0));
            Texts(first, MpSteps.Klevinskas).ShouldBeNull("nobody wrote about the MP");
            first.ShouldAllBe(e => !e.Payload.GetRawText().Contains("Slaptas", StringComparison.Ordinal));
            using var visitor = NewBrowser();
            var copy = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            copy.ShouldNotContain("mini:", customMessage: "the numbers are for the MP alone");

            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = 'email.mp-digest'");
            await Database.PlanAsync(AppealSteps.ThirdBill, monday.AddDays(10));
            await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(6), 7, 5));
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(7), 7, 5))).Of("weekly").Status.ShouldBe("sent");
            var second = await Database.MpMailAsync(kind: "email.mp-digest");
            Texts(second, MpSteps.Uosyte).ShouldBe((monday, 0, 1), "only what came after the first one");
            Texts(second, MpSteps.Berzinyte).ShouldBe((monday, 1, 0));
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.bill_initiator WHERE bill_id = (SELECT id FROM parliament.bill WHERE number = @b)", ("b", AppealSteps.ThirdBill));
            await CleanUpAsync(admin);
        }

        static (DateOnly Since, int Mentioning, int OnOwn)? Texts(List<OutboxMpMail> emails, StandInMp mp)
        {
            var payload = emails.Single(e => e.To == mp.Address).Payload;
            return payload.TryGetProperty("texts", out var texts) && texts.ValueKind == JsonValueKind.Object
                ? (DateOnly.Parse(texts.GetProperty("since").GetString()!, System.Globalization.CultureInfo.InvariantCulture), texts.GetProperty("mentioning").GetInt32(), texts.GetProperty("onOwn").GetInt32())
                : null;
        }
    }

    /// <summary>
    /// Design 8.12.2 (owner, 2026-11-21): a bill that counts as reached only through a summary really sent, its participants now
    /// under a higher threshold, says so on its page.
    /// </summary>
    [Fact]
    public async Task A_bill_in_a_summary_really_sent_says_so_on_its_page_under_a_raised_threshold()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, bill, monday) = await SummaryWeekAsync(27);
        try
        {
            (await admin.IntroduceAsync()).ShouldBeGreaterThan(0);
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single().Status.ShouldBe("prepared");
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single().Status.ShouldBe("sent");

            using var stranger = NewBrowser();
            (await stranger.GetJsonAsync<RecordNextDigestResponse>(DigestRoutes.NextOfRecordOn(bill.Number))).Day.ShouldBeNull("nothing planned that would hold it");
            WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/seimas/" + bill.Number)).ShouldContain("Riba pasiekta – balsuoti prašo 1 dalyvis.", customMessage: "at its threshold");

            // A moderator raises the threshold: the bill is still reached, through the summary sent, and its page says so.
            using (var raised = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.With(AppealRoutes.RecordThreshold, bill.Id), new ModeratorThresholdRequest { Threshold = 5, Statement = "Bandymas." }))
            {
                raised.StatusCode.ShouldBe(HttpStatusCode.NoContent, await raised.Content.ReadAsStringAsync());
            }

            var page = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/seimas/" + bill.Number));
            page.ShouldContain("Projektas jau buvo suvestinėje Seimo nariams – balsuoti prašo 1 dalyvis.");
            page.ShouldNotContain("Riba pasiekta");
            page.ShouldNotContain("id=\"threshold-to-go\"", customMessage: "it counts as reached: nothing is missing");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    [Fact]
    public async Task A_declined_summary_sends_nothing_says_why_publicly_and_frees_its_place_under_the_ceiling()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, _, monday) = await SummaryWeekAsync(26);
        try
        {
            var introduced = await admin.IntroduceAsync();
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await admin.SetFreshAsync("Digest:MaxPerWeek", 1);
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single();
            weekly.Status.ShouldBe("prepared");

            using (var tooShort = await moderator.Browser.PostAsync(DigestRoutes.CancelOf(weekly.Id), new CancelDigestRequest { Statement = "Per trumpa." }))
            {
                tooShort.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            const string Statement = "Darbotvarkė pasikeitė, projektas nesvarstomas šią savaitę.";
            using (var cancelled = await moderator.Browser.PostAsync(DigestRoutes.CancelOf(weekly.Id), new CancelDigestRequest { Statement = Statement }))
            {
                cancelled.StatusCode.ShouldBe(HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync());
                (await cancelled.ReadAsync<DigestRunResponse>()).Status.ShouldBe("cancelled");
            }

            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).ShouldBeEmpty("a declined summary does not go, nor is the week's made again");
            (await Database.MpMailAsync(kind: "email.mp-digest")).ShouldBeEmpty();
            using var stranger = NewBrowser();
            var html = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            html.ShouldContain("Nesiųsta");
            html.ShouldContain(Statement);
            html.ShouldContain(AppealSteps.ThirdBill, customMessage: "the copy shows what it held when it was declined");

            // The bill's page says it too, in the row of the summary that held it: not read as sent.
            var bill = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/seimas/" + AppealSteps.ThirdBill));
            System.Text.RegularExpressions.Regex.IsMatch(bill, $"id=\"digest-status-{weekly.Id}\"[^>]*>nesiųsta<").ShouldBeTrue("the row's status");
            using (var approve = await moderator.ApproveDigestAsync(weekly.Id))
            {
                await approve.ShouldBeProblemAsync(HttpStatusCode.Conflict, "digest.not-prepared");
            }

            // The ceiling of one a week: the declined summary holds no place, so Wednesday's before-vote one reaches every MP.
            var beforeVote = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(2), 12, 5))).Single();
            beforeVote.Kind.ShouldBe("before-vote");
            beforeVote.Status.ShouldBe("sent");
            beforeVote.MpCount.ShouldBe(introduced, "a cancelled summary frees its place");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r AND status = 'skipped-ceiling'", ("r", beforeVote.Id))).ShouldBe(0);
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.32.5 (owner, 2026-12-23): the summary before a committee's sitting goes, in a week without a plenary too, only to
    /// that committee's members who kept the default choice, says so in its subject, and does not make the bill one MPs were told
    /// of. Nothing qualifying is decided once.
    /// </summary>
    [Fact]
    public async Task The_summary_before_a_committees_sitting_goes_to_its_members_only_and_leaves_the_bill_not_yet_summarised()
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        await Database.ResetMpMailAsync();
        var (_, admin, bill, monday) = await SummaryWeekAsync(75);
        try
        {
            await Database.UnplanAsync(AppealSteps.ThirdBill);
            await admin.IntroduceAsync();
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await Database.PlanInCommitteeAsync(AppealSteps.ThirdBill, budget, monday.AddDays(2));

            var gone = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 12, 5))).Single();
            (gone.Kind, gone.Status).ShouldBe(("before-committee", "sent"));
            var strangers = await Database.ScalarAsync<long>(
                """
                SELECT count(*) FROM notify.digest_delivery d WHERE d.run_id = @r AND NOT EXISTS (
                    SELECT 1 FROM parliament.membership m JOIN parliament.person p ON p.id = m.person_id JOIN parliament.body b ON b.id = m.body_id
                    WHERE p.seimas_person_id = d.seimas_person_id AND b.slug = @s)
                """,
                ("r", gone.Id), ("s", budget));
            strangers.ShouldBe(0);
            gone.SentCount.ShouldBeGreaterThan(0);
            var mail = await Database.MpMailAsync();
            mail.Count.ShouldBe(gone.SentCount);
            (await Database.ScalarAsync<DateTime?>("SELECT first_summarised_at FROM appeals.bill_record WHERE id = @r", ("r", bill.Id))).ShouldBeNull("one committee's members had it");

            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 12, 20))).ShouldBeEmpty("once a committee day");

            // Thursday has no committee's bill at its preparation: decided then, so one entered later that day waits.
            await Database.PlanInCommitteeAsync(AppealSteps.ThirdBill, budget, monday.AddDays(3));
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 13))).ShouldBeEmpty("nothing goes without its review");
        }
        finally
        {
            await Database.ClearCommitteesAsync();
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.32.5: Monday's summary spares a committee's members the same bill before the sitting only where they had it. One
    /// who got the introduction letter in its place and one who joined the committee on Monday get it then; the others do not.
    /// </summary>
    [Fact]
    public async Task Only_the_committees_members_who_missed_the_bill_on_monday_get_it_before_the_sitting()
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(79);
        var members = new List<long>();
        for (var i = 0; i < 2; i++)
        {
            members.Add(await Database.ScalarAsync<long>(
                """
                SELECT p.seimas_person_id FROM parliament.membership m JOIN parliament.person p ON p.id = m.person_id JOIN parliament.body b ON b.id = m.body_id
                WHERE b.slug = @s ORDER BY p.seimas_person_id OFFSET @n LIMIT 1
                """, ("s", budget), ("n", i)));
        }

        const string joined = "UPDATE parliament.membership SET \"from\" = @d WHERE person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = @p) AND body_id = (SELECT id FROM parliament.body WHERE slug = @s)";
        var since = await Database.ScalarAsync<DateOnly>(
            "SELECT m.\"from\" FROM parliament.membership m JOIN parliament.person p ON p.id = m.person_id JOIN parliament.body b ON b.id = m.body_id WHERE p.seimas_person_id = @p AND b.slug = @s",
            ("p", members[1]), ("s", budget));
        try
        {
            await admin.IntroduceAsync();
            await Database.ExecuteAsync("DELETE FROM notify.digest_delivery WHERE seimas_person_id = @p", ("p", members[0]));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await Database.PlanInCommitteeAsync(AppealSteps.ThirdBill, budget, monday.AddDays(2));
            await Database.ExecuteAsync(joined, ("d", monday), ("p", members[1]), ("s", budget));
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single().Status.ShouldBe("prepared");
            // As if the bill were there only for its committee's day.
            await Database.ExecuteAsync("UPDATE notify.digest_item SET committee_only = true WHERE run_id = (SELECT id FROM notify.digest_run WHERE status = 'prepared')");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            (weekly.Kind, weekly.Status).ShouldBe(("weekly", "sent"));
            (await Database.DeliveryAsync(weekly.Id, members[0])).ShouldBe("introduced");
            (await Database.DeliveryAsync(weekly.Id, members[1])).ShouldBeNull("not on the committee when it was prepared");
            weekly.SentCount.ShouldBeGreaterThan(0, "the members since before had it");

            // The mail server takes Monday's emails, so by Tuesday the deliveries say sent, not queued.
            await DispatchAllAsync(new MessageRefusingTransport("niekas@pavyzdys.test"));
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r AND status = 'sent'", ("r", weekly.Id))).ShouldBe(weekly.SentCount);
            (await Database.DeliveryAsync(weekly.Id, members[0])).ShouldBe("introduced");

            var before = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 12, 5))).Single();
            (before.Kind, before.Status, before.SentCount).ShouldBe(("before-committee", "sent", 2));
            foreach (var member in members)
            {
                (await Database.DeliveryAsync(before.Id, member)).ShouldBe("queued");
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r", ("r", before.Id))).ShouldBe(2);
        }
        finally
        {
            await Database.ExecuteAsync(joined, ("d", since), ("p", members[1]), ("s", budget));
            await Database.ClearCommitteesAsync();
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.32.5: a bill of the summary before a committee's sitting goes only while a member of the committee is left to get
    /// it. When the only one who missed it on Monday loses the official address after the preparation, the moderators see it
    /// would leave; alone, it takes the summary with it and nothing is public; beside a bill the members get, only that one goes.
    /// </summary>
    [Theory]
    [InlineData(81, false)]
    [InlineData(83, true)]
    public async Task A_committees_bill_nobody_is_left_to_get_does_not_go_and_is_in_no_public_copy(int week, bool withAnother)
    {
        const string budget = "biudzeto-ir-finansu-komitetas";
        const string another = AppealSteps.SecondBill;
        await Database.ResetMpMailAsync();
        var (moderator, admin, bill, monday) = await SummaryWeekAsync(week);
        var tuesday = monday.AddDays(1);
        var member = await Database.ScalarAsync<long>(
            """
            SELECT p.seimas_person_id FROM parliament.membership m JOIN parliament.person p ON p.id = m.person_id JOIN parliament.body b ON b.id = m.body_id
            WHERE b.slug = @s ORDER BY p.seimas_person_id LIMIT 1
            """, ("s", budget));
        const string moved = "UPDATE parliament.contact SET value = @v WHERE kind = 'El. p.' AND person_id = (SELECT id FROM parliament.person WHERE seimas_person_id = @p)";
        var address = await Database.ScalarAsync<string>(
            "SELECT c.value FROM parliament.contact c JOIN parliament.person p ON p.id = c.person_id WHERE c.kind = 'El. p.' AND p.seimas_person_id = @p", ("p", member));
        try
        {
            await admin.IntroduceAsync();
            await Database.ExecuteAsync("DELETE FROM notify.digest_delivery WHERE seimas_person_id = @p", ("p", member));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            (await Database.DeliveryAsync(weekly.Id, member)).ShouldBe("introduced", "the only one who missed the bill");

            await Database.PlanInCommitteeAsync(bill.Number, budget, monday.AddDays(2));
            if (withAnother)
            {
                using var author = (await Factory.MemberAsync()).Browser;
                await Database.PrepareBillAsync(author, moderator.Browser, another, "for", threshold: 1);
                await Database.PlanInCommitteeAsync(another, budget, monday.AddDays(2));
            }

            var prepared = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 12, 5))).Single();
            prepared.Items.Count.ShouldBe(withAnother ? 2 : 1);
            async Task<DigestReviewRunResponse> ScreenAsync() =>
                (await moderator.Browser.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation)).Runs.Single(r => r.Id == prepared.Id);
            (await ScreenAsync()).Items.Single(i => i.BillNumber == bill.Number).Leaves.ShouldBeNull("the member is still there to get it");

            await Database.ExecuteAsync(moved, ("v", "pavyzdys@pavyzdys.test"), ("p", member));
            var screen = await ScreenAsync();
            screen.Items.Single(i => i.BillNumber == bill.Number).Leaves.ShouldBe("recipients");
            (screen.MpCount > 0).ShouldBe(withAnother);

            var gone = (await Factory.RunDueAsync(MpSendingSteps.At(tuesday, 12, 5))).Single();
            using var stranger = NewBrowser();
            if (withAnother)
            {
                gone.Status.ShouldBe("sent");
                gone.SentCount.ShouldBe(screen.MpCount);
                (await stranger.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(tuesday))).ShouldHaveSingleItem().Items.ShouldHaveSingleItem().BillNumber.ShouldBe(another);
                (await Database.DeliveryAsync(gone.Id, member)).ShouldBeNull();
            }
            else
            {
                gone.Status.ShouldBe("dropped");
                using var copy = await stranger.Client.GetAsync(DigestRoutes.DigestOn(tuesday));
                copy.StatusCode.ShouldBe(HttpStatusCode.NotFound, "no public copy");
                (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r", ("r", gone.Id))).ShouldBe(0);
            }
        }
        finally
        {
            await Database.ExecuteAsync(moved, ("v", address!), ("p", member));
            await Database.ClearCommitteesAsync();
            await Database.FreeBillAsync(another);
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.2: a prepared summary goes on its sending day only. One still prepared when the worker comes back the next
    /// day does not go: it is dropped, audited with why, and has no public copy.
    /// </summary>
    [Fact]
    public async Task A_prepared_summary_whose_sending_day_passed_is_dropped_and_does_not_go()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(56);
        try
        {
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single();
            weekly.Status.ShouldBe("prepared");

            // The worker was down all Monday: on Tuesday morning the summary does not go.
            var late = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 8))).Single();
            late.Id.ShouldBe(weekly.Id);
            late.Status.ShouldBe("dropped");
            (await Database.ScalarAsync<string>("SELECT details->>'reason' FROM audit.event WHERE action = 'digest.dropped' AND target = @t", ("t", "digest:" + weekly.Id)))
                .ShouldBe("sending-day-passed");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r", ("r", weekly.Id))).ShouldBe(0);
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(1), 8, 15))).ShouldBeEmpty("dropped once, and the week's is not made again");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.2: the planned day is read when a summary goes, as the numbers are. A weekly summary shows the day as it is
    /// then; a before-vote summary's bill moved off its sitting drops out, and with no bill left the summary is dropped.
    /// </summary>
    [Fact]
    public async Task A_summary_goes_with_the_planned_day_as_it_is_then_and_a_bill_moved_off_its_sitting_leaves_a_before_vote_one()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, bill, monday) = await SummaryWeekAsync(58);
        try
        {
            // The weekly one, prepared with Thursday, goes with Friday when the agenda moved the bill.
            (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single().Items.Single().PlannedDate.ShouldBe(monday.AddDays(3));
            await Database.PlanAsync(bill.Number, monday.AddDays(4));
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            weekly.Status.ShouldBe("dry-run");
            weekly.Items.Single().PlannedDate.ShouldBe(monday.AddDays(4));

            // The following week's before-vote one, for Thursday's sitting, is prepared on Tuesday; by Wednesday the bill is
            // planned for another day, so it does not belong in it, and nothing is left to go.
            var next = monday.AddDays(7);
            await Database.PlanAsync(bill.Number, next.AddDays(3));
            var beforeVote = (await Factory.RunDueAsync(MpSendingSteps.At(next.AddDays(1), 12, 5))).Of("before-vote");
            beforeVote.Status.ShouldBe("prepared");
            beforeVote.SittingDate.ShouldBe(next.AddDays(3));
            await Database.PlanAsync(bill.Number, next.AddDays(8));
            var gone = (await Factory.RunDueAsync(MpSendingSteps.At(next.AddDays(2), 12, 5))).Single(r => r.Id == beforeVote.Id);
            gone.Status.ShouldBe("dropped");
            (await Database.ScalarAsync<string>("SELECT details->>'reason' FROM audit.event WHERE action = 'digest.dropped' AND target = @t", ("t", "digest:" + beforeVote.Id)))
                .ShouldBe("no-bill-left");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.4: a bill considered on Tuesday and adopted on Thursday is in the summary before Thursday's vote too, with that
    /// day and stage, though Monday's held it for Tuesday; it goes with Tuesday over, and drops out when Thursday's is taken off.
    /// </summary>
    [Fact]
    public async Task A_bill_on_tuesdays_and_thursdays_agenda_is_in_the_summary_before_thursdays_vote()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, bill, monday) = await SummaryWeekAsync(62);
        try
        {
            var (tuesday, thursday) = (monday.AddDays(1), monday.AddDays(3));
            await Database.PlanAsync(bill.Number, tuesday);
            await Database.PlanAlsoAsync(bill.Number, thursday, "adoption");

            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Of("weekly");
            weekly.Items.Single().PlannedDate.ShouldBe(tuesday, "the first of its days");
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 12, 5))).ShouldNotContain(r => r.Kind == "before-vote" && r.SittingDate == tuesday, "covered by Monday's");

            var prepared = (await Factory.RunDueAsync(MpSendingSteps.At(tuesday, 12, 5))).Of("before-vote");
            prepared.SittingDate.ShouldBe(thursday);
            var item = prepared.Items.Single();
            (item.BillNumber, item.PlannedDate, item.Stage).ShouldBe((bill.Number, (DateOnly?)thursday, "adoption"));

            var gone = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(2), 12, 5))).Single(r => r.Id == prepared.Id);
            (gone.Status, gone.Items.Single().PlannedDate).ShouldBe(("dry-run", (DateOnly?)thursday));
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    [Fact]
    public async Task No_summary_goes_before_the_introduction_letter()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, _, monday) = await SummaryWeekAsync(30);
        try
        {
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var screen = await moderator.Browser.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation);
            (screen.Sending, screen.SendingSetting, screen.Lock).ShouldBe(("off", "automatic", "no-introduction"));
            (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single().Status.ShouldBe("dry-run");
            (await Database.MpMailAsync()).ShouldBeEmpty();
            using var stranger = NewBrowser();
            (await stranger.GetJsonAsync<DigestRulesResponse>(DigestRoutes.Rules)).Sending.ShouldBe("off");
            (await stranger.GetJsonAsync<DigestSendingResponse>(DigestRoutes.Sending)).Sending.ShouldBe("off", "the pages' own read says the same");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.1, the trial switch (owner, 2026-11-30): with <c>Digest:WithoutIntroduction</c> on where all mail is caught,
    /// summaries do not wait for a letter, and each MP gets the summary itself; a site whose mail is not caught does not start.
    /// </summary>
    [Fact]
    public async Task With_the_trial_switch_a_summary_goes_before_any_introduction_letter()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(44);
        try
        {
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await using var trial = new TrialSwitchFactory(Database, withoutIntroduction: true, caught: true);
            await using (var scope = trial.Services.CreateAsyncScope())
            {
                var sending = await scope.ServiceProvider.GetRequiredService<IDigests>().SendingAsync(CancellationToken.None);
                (sending.Mode, sending.Lock).ShouldBe(("automatic", null));
            }

            (await trial.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single().Status.ShouldBe("prepared");
            var run = (await trial.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            run.Status.ShouldBe("sent");
            run.SentCount.ShouldBeGreaterThan(2);
            (await Database.MpMailAsync(kind: "email.mp-digest")).Count.ShouldBe(run.SentCount, "every MP gets the summary itself");
            (await Database.MpMailAsync(kind: "email.mp-introduction")).ShouldBeEmpty("no letter was written, so none goes");
            (await Database.DeliveryAsync(run.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("queued");
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    [Fact]
    public async Task A_site_whose_mail_is_not_caught_does_not_start_with_the_trial_switch_on()
    {
        await using var site = new TrialSwitchFactory(Database, withoutIntroduction: true, caught: false);

        Should.Throw<InvalidOperationException>(() => site.CreateClient())
            .Message.ShouldContain("Digest:WithoutIntroduction");
    }

    /// <summary>
    /// Design 8.19.1: the data speaks for itself. The test database's parliament data is the stand-in's (synthetic), so with
    /// <c>Demo:Allowed</c> false and the mail not declared caught, no MP mail of any kind leaves: no letter, no test copy, no
    /// summary, no preference email.
    /// </summary>
    [Fact]
    public async Task Synthetic_parliament_data_locks_mp_mail_even_when_demo_allowed_is_off()
    {
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.raw_document WHERE synthetic")).ShouldBeGreaterThan(0, "the seeded parliament is the stand-in's");
        await Database.ResetMpMailAsync();
        await using var forgotten = new InventedDataFactory(Database, demo: false, caught: false);
        var admin = await StaffMembers.ActiveAsync(forgotten, Database, "administrator");
        using var _a = admin;
        try
        {
            using (var saved = await admin.Browser.SendAsync(HttpMethod.Put, MpSendingAdminRoutes.Introduction, new IntroductionRequest
            {
                Subject = "Tema", Text = MpSendingSteps.Letter, SignerName = "Rūta Mockutė", SignerRole = "Vadovė",
            }))
            {
                saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            }

            (await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction)).MailMayLeave.ShouldBeFalse();
            using (var test = await admin.Browser.PostAsync(MpSendingAdminRoutes.IntroductionTest, new { }))
            {
                await test.ShouldBeProblemAsync(HttpStatusCode.Conflict, "mp-mail.not-caught");
            }

            using (var confirmed = await admin.Browser.ConfirmPasskeyAsync(admin.Authenticator))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            using (var send = await admin.Browser.PostAsync(MpSendingAdminRoutes.IntroductionSend, new { }))
            {
                await send.ShouldBeProblemAsync(HttpStatusCode.Conflict, "mp-mail.not-caught");
            }

            // A letter sent elsewhere and sending on: still locked, and the link's emails stay unsent too.
            await Database.ExecuteAsync("UPDATE notify.introduction_letter SET sent_at = now()");
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await using (var scope = forgotten.Services.CreateAsyncScope())
            {
                var sending = await scope.ServiceProvider.GetRequiredService<IDigests>().SendingAsync(CancellationToken.None);
                (sending.Mode, sending.Lock).ShouldBe(("off", "not-caught"));
            }

            var keys = new Lt2.Notifications.MpMail.MailKeys(new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:MailHashKey"] = "test-mail-hash-key" }).Build());
            var token = keys.DerivedToken(MpSteps.Uosyte.SeimasPersonId, "preferences", 0);
            await Database.ExecuteAsync(
                "INSERT INTO notify.mp_mail_token (id, seimas_person_id, kind, token_hash, created_at) VALUES (gen_random_uuid(), @p, 'preferences', @h, now())",
                ("p", MpSteps.Uosyte.SeimasPersonId), ("h", Lt2.Notifications.MpMail.MailKeys.TokenHash(token)));
            using var office = forgotten.NewBrowser();
            (await office.SendAsync(HttpMethod.Put, MpMailRoutes.TokenOf(token), new MpMailFrequencyRequest { Frequency = "weekly" })).StatusCode.ShouldBe(HttpStatusCode.OK);
            using (var renew = await office.PostAsync(MpMailRoutes.RenewOf(token), new { }))
            {
                await renew.ShouldBeProblemAsync(HttpStatusCode.Conflict, "mp-mail.not-caught");
            }

            (await Database.MpMailAsync()).ShouldBeEmpty("no MP mail of any kind reached the outbox");
        }
        finally
        {
            await admin.ResetFreshAsync("Digest:Sending");
            await Database.ResetMpMailAsync();
        }
    }

    [Fact]
    public async Task Where_the_data_is_invented_no_mp_mail_leaves_unless_the_mail_is_declared_caught()
    {
        await Database.ResetMpMailAsync();
        await using var invented = new InventedDataFactory(Database, demo: true, caught: false);
        var admin = await StaffMembers.ActiveAsync(invented, Database, "administrator");
        using var _a = admin;
        try
        {
            using (var saved = await admin.Browser.SendAsync(HttpMethod.Put, MpSendingAdminRoutes.Introduction, new IntroductionRequest
            {
                Subject = "Tema", Text = MpSendingSteps.Letter, SignerName = "Rūta Mockutė", SignerRole = "Vadovė",
            }))
            {
                saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            }

            var state = await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction);
            state.MailMayLeave.ShouldBeFalse();
            using (var send = await admin.Browser.PostAsync(MpSendingAdminRoutes.IntroductionSend, new { }))
            {
                await send.ShouldBeProblemAsync(HttpStatusCode.Conflict, "mp-mail.not-caught");
            }

            (await Database.MpMailAsync()).ShouldBeEmpty();

            // Even with a letter sent and sending on, the lock holds where the mail is not caught.
            await Database.ExecuteAsync("UPDATE notify.introduction_letter SET sent_at = now()");
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await using var scope = invented.Services.CreateAsyncScope();
            var sending = await scope.ServiceProvider.GetRequiredService<IDigests>().SendingAsync(CancellationToken.None);
            (sending.Mode, sending.Lock).ShouldBe(("off", "not-caught"));
        }
        finally
        {
            await admin.ResetFreshAsync("Digest:Sending");
            await Database.ResetMpMailAsync();
        }

        await using var caught = new InventedDataFactory(Database, demo: true, caught: true);
        await using var caughtScope = caught.Services.CreateAsyncScope();
        await Database.ExecuteAsync("INSERT INTO notify.introduction_letter (version, subject, text, signer_name, signer_role, written_by, written_at, sent_at) VALUES (1, 's', 't', 'n', 'r', gen_random_uuid(), now(), now())");
        try
        {
            (await caughtScope.ServiceProvider.GetRequiredService<IMpMailAdministration>().IntroductionAsync(CancellationToken.None)).MailMayLeave.ShouldBeTrue();
        }
        finally
        {
            await Database.ResetMpMailAsync();
        }
    }

    [Fact]
    public async Task The_letter_goes_once_per_mp_a_newcomer_gets_it_in_place_of_a_summary_and_a_new_version_only_to_those_who_had_none()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, _, monday) = await SummaryWeekAsync(32);
        try
        {
            var first = await admin.IntroduceAsync();
            (await Database.MpMailAsync(MpSteps.Uosyte.Address, "email.mp-introduction")).Count.ShouldBe(1);
            (await admin.IntroduceAsync()).ShouldBe(0, "once per MP: nobody has had none");

            // Laima Uosytė as if she joined the Seimas after the letter went: her next summary is the letter instead.
            await Database.ExecuteAsync(
                "DELETE FROM notify.digest_delivery WHERE seimas_person_id = @p AND run_id IN (SELECT id FROM notify.digest_run WHERE kind = 'introduction')",
                ("p", MpSteps.Uosyte.SeimasPersonId));
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            weekly.Status.ShouldBe("sent");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("introduced");
            (await Database.MpMailAsync(MpSteps.Uosyte.Address)).Select(m => m.Kind).ShouldBe(["email.mp-introduction"]);
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Berzinyte.SeimasPersonId)).ShouldBe("queued");
            weekly.SentCount.ShouldBe(first - 1);

            // A changed text is a new version, sent to MPs who have had none: nobody now.
            (await admin.IntroduceAsync("Lietuva 2.0 – antra versija")).ShouldBe(0);
            var state = await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction);
            state.Current!.Version.ShouldBe(2);
            state.Sent.Select(v => v.Version).ShouldBe([2, 1]);
            using var stranger = NewBrowser();
            var page = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync(DigestRoutes.IntroductionPage));
            page.ShouldContain("Lietuva 2.0 – antra versija");
            page.ShouldContain("Rūta Mockutė");
            page.ShouldContain("Ankstesnės versijos");
            // Owner, 2026-11-18: the letter in force opens the versions with what its text changed; here only the subject did.
            page.ShouldContain("Dabartinė versija, išsiųsta");
            page.ShouldNotContain("<ins>");
            (await stranger.GetJsonAsync<List<IntroductionLetterResponse>>(DigestRoutes.Introduction)).Count.ShouldBe(2);
            moderator.ShouldNotBeNull();
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.5: a summary's delivery replaced by the introduction letter is marked with what became of the letter. One
    /// that gave up is <c>failed</c>, so the MP is not counted as having had it and the letter is offered again; made due again
    /// by <c>jobs outbox-retry</c> (design 6.3), it waits as <c>introduced</c> and stays so once sent.
    /// </summary>
    [Fact]
    public async Task A_letter_in_place_of_a_summary_that_gave_up_is_not_counted_as_had_and_a_retried_one_that_goes_is()
    {
        await Database.ResetMpMailAsync();
        var (_, admin, _, monday) = await SummaryWeekAsync(54);
        var to = MpSteps.Uosyte.Address.ToLowerInvariant();
        try
        {
            await admin.IntroduceAsync();
            await Database.ExecuteAsync(
                "DELETE FROM notify.digest_delivery WHERE seimas_person_id = @p AND run_id IN (SELECT id FROM notify.digest_run WHERE kind = 'introduction')",
                ("p", MpSteps.Uosyte.SeimasPersonId));
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("introduced");
            (await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction)).WouldGoTo.ShouldBe(0, "her letter is on its way");

            // Only her letter is due, on its last attempt, and the mail server refuses the message (not her mailbox).
            await Database.ExecuteAsync(
                "UPDATE notify.outbox SET due_at = now() + interval '1 day' WHERE kind = ANY(@k) AND lower(payload->>'to') <> @to", ("k", MpSendingSteps.MpMailKinds), ("to", to));
            await Database.ExecuteAsync("UPDATE notify.outbox SET attempts = 7 WHERE kind = 'email.mp-introduction' AND lower(payload->>'to') = @to", ("to", to));
            var server = new MessageRefusingTransport(to);
            await DispatchAllAsync(server);
            server.Tried.ShouldBe(1);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE failed_at IS NOT NULL AND lower(payload->>'to') = @to", ("to", to))).ShouldBe(1);
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("failed");
            (await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction)).WouldGoTo.ShouldBe(1, "a letter that never went is not one she had");

            // Made due again, it waits in place of the summary, and once sent she has had it.
            (await Factory.Services.GetRequiredService<IOutboxRetry>().RetryFailedAsync(CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(1);
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("introduced");
            server.Refuse = false;
            await DispatchAllAsync(server);
            (await Database.MpMailAsync(MpSteps.Uosyte.Address)).ShouldBeEmpty("sent");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("introduced");
            (await admin.Browser.GetJsonAsync<IntroductionResponse>(MpSendingAdminRoutes.Introduction)).WouldGoTo.ShouldBe(0);
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>Sends every due outbox message through <paramref name="transport"/>, as the worker does.</summary>
    private async Task DispatchAllAsync(IEmailTransport transport)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:MailHashKey"] = "test-mail-hash-key" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => Npgsql.NpgsqlDataSource.Create(Database.WorkerConnectionString));
        services.AddNotificationsModule(configuration);
        services.AddNotificationsDispatcher(configuration);
        services.AddAuditModule();
        services.AddIdentityDirectory();
        services.AddSingleton(transport);
        await using var worker = services.BuildServiceProvider();
        var dispatcher = worker.GetRequiredService<INotificationsDispatcher>();
        while (await dispatcher.DispatchDueAsync(CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>A mail server that refuses one recipient's message (554 5.6.0, about the message) while told to, and takes every other.</summary>
    private sealed class MessageRefusingTransport(string refused) : IEmailTransport
    {
        public bool Refuse { get; set; } = true;

        public int Tried { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (!Refuse || !string.Equals(message.To, refused, StringComparison.OrdinalIgnoreCase))
            {
                return Task.CompletedTask;
            }

            Tried++;
            throw new MailKit.Net.Smtp.SmtpCommandException(
                MailKit.Net.Smtp.SmtpErrorCode.MessageNotAccepted, MailKit.Net.Smtp.SmtpStatusCode.TransactionFailed, "554 5.6.0 Message content rejected");
        }
    }

    [Fact]
    public async Task Preferences_and_the_suppression_list_keep_mps_out_and_a_confirmed_extra_recipient_gets_a_copy()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, _, monday) = await SummaryWeekAsync(34);
        try
        {
            await admin.IntroduceAsync();
            var uosyte = await Database.PreferencesTokenAsync(MpSteps.Uosyte.Address);
            var liepaitis = await Database.PreferencesTokenAsync(MpSteps.Liepaitis.Address);
            var gluosnis = await Database.PreferencesTokenAsync(MpSteps.Gluosnis.Address);
            using var office = NewBrowser();
            (await office.SendAsync(HttpMethod.Put, MpMailRoutes.TokenOf(uosyte), new MpMailFrequencyRequest { Frequency = "stopped" })).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await office.SendAsync(HttpMethod.Put, MpMailRoutes.TokenOf(liepaitis), new MpMailFrequencyRequest { Frequency = "before-vote" })).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await office.SendAsync(HttpMethod.Put, MpMailRoutes.ExtraOf(gluosnis), new MpMailExtraRequest { Address = "padejejas.gluosnio@pavyzdys.test" })).StatusCode.ShouldBe(HttpStatusCode.OK);
            var confirm = await Database.NoticeTokenAsync(MpSteps.Gluosnis.Address, "extra-confirm");
            (await office.PostAsync(MpMailRoutes.ConfirmExtra, new MpMailTokenRequest { Token = confirm })).StatusCode.ShouldBe(HttpStatusCode.OK);
            using (var suppressed = await admin.Browser.PostAsync(MpSendingAdminRoutes.Suppression, new SuppressRequest { Address = MpSteps.Berzinyte.Address, Statement = "Biuras paprašė nerašyti." }))
            {
                suppressed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await suppressed.Content.ReadAsStringAsync());
            }

            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE kind = ANY(@k)", ("k", MpSendingSteps.MpMailKinds));
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5))).Single();
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Uosyte.SeimasPersonId)).ShouldBe("skipped-preference");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Liepaitis.SeimasPersonId)).ShouldBe("skipped-preference", "before votes only");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Berzinyte.SeimasPersonId)).ShouldBe("suppressed");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Gluosnis.SeimasPersonId)).ShouldBe("queued");
            (await Database.DeliveryAsync(weekly.Id, MpSteps.Gluosnis.SeimasPersonId, "extra")).ShouldBe("queued");
            foreach (var mp in new[] { MpSteps.Uosyte, MpSteps.Liepaitis, MpSteps.Berzinyte })
            {
                (await Database.MpMailAsync(mp.Address)).ShouldBeEmpty(mp.Name);
            }

            var copy = (await Database.MpMailAsync("padejejas.gluosnio@pavyzdys.test", "email.mp-digest")).ShouldHaveSingleItem();
            copy.Payload.GetProperty("recipient").GetString().ShouldBe("extra");
            copy.Payload.GetProperty("mpName").GetString().ShouldBe("Kęstutis Gluosnis");
            copy.Payload.GetProperty("preferencesPath").ValueKind.ShouldBe(JsonValueKind.Null, "a copy never carries the MP's link");
            copy.Payload.GetProperty("copyStopPath").GetString()!.ShouldStartWith(MpMailRoutes.CopiesPage + "/");

            // The screen "Nesiunčiama" lists the MP, never the address; the other entries are only counted.
            var list = await admin.Browser.GetJsonAsync<SuppressionResponse>(MpSendingAdminRoutes.Suppression);
            list.Mps.ShouldHaveSingleItem().Slug.ShouldBe(await Database.SlugAsync(MpSteps.Berzinyte));
            list.Mps[0].Reason.ShouldBe("staff");
            JsonSerializer.Serialize(list).ShouldNotContain("@");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE address_hash LIKE '%berzinyte%'")).ShouldBe(0);
            using (var removed = await admin.Browser.SendAsync(HttpMethod.Delete, MpSendingAdminRoutes.Suppression, new UnsuppressRequest { EntryId = list.Mps[0].Id, Statement = "Biuras persigalvojo." }))
            {
                removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            (await admin.Browser.GetJsonAsync<SuppressionResponse>(MpSendingAdminRoutes.Suppression)).Mps.ShouldBeEmpty();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action IN ('suppression.added', 'suppression.removed') AND details::text NOT LIKE '%@%'")).ShouldBeGreaterThanOrEqualTo(2);
            using var member = NewBrowser();
            (await member.Client.GetAsync(MpSendingAdminRoutes.Suppression)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            moderator.ShouldNotBeNull();
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    [Fact]
    public async Task Two_moderators_approving_one_summary_at_the_same_moment_approve_it_once_and_two_runs_of_the_job_send_it_once()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin, _, monday) = await SummaryWeekAsync(36);
        try
        {
            await admin.IntroduceAsync();
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            var weekly = (await Factory.RunDueAsync(MpSendingSteps.At(monday.AddDays(-1), 7, 5))).Single();
            var answers = await Task.WhenAll(moderator.ApproveDigestAsync(weekly.Id), admin.ApproveDigestAsync(weekly.Id));
            answers.Select(a => a.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
            foreach (var answer in answers)
            {
                answer.Dispose();
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'digest.approved' AND target = @t", ("t", "digest:" + weekly.Id))).ShouldBe(1);
            var runs = await Task.WhenAll(Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 5)), Factory.RunDueAsync(MpSendingSteps.At(monday, 7, 6)));
            var sent = runs.SelectMany(r => r).First(r => r.Id == weekly.Id);
            sent.Status.ShouldBe("sent");
            (await Database.MpMailAsync(kind: "email.mp-digest")).Count.ShouldBe(sent.SentCount, "one email per MP, not two");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'digest.sent' AND target = @t", ("t", "digest:" + weekly.Id))).ShouldBe(1);
        }
        finally
        {
            await CleanUpAsync(admin);
        }
    }

    /// <summary>
    /// Design 8.19.8: a simulated month of agenda changes with review, preferences, the suppression list, the ceiling and
    /// the thresholds in play. Week 1 sends Monday's summary and the before-vote one is covered by it; week 2 declines Monday's
    /// on Sunday, so a bill moved from Tuesday to Thursday gets two before-vote summaries within the ceiling; in week 3 the only
    /// bill is held during review, so nothing goes; week 4 sends Monday's and Tuesday's and the third of the week meets the ceiling.
    /// </summary>
    [Fact]
    public async Task A_simulated_month_of_agenda_changes_keeps_review_preferences_suppression_the_ceiling_and_the_thresholds()
    {
        await Database.ResetMpMailAsync();
        var (moderator, admin) = await StaffAsync();
        await admin.SetFreshAsync("Digest:ThresholdMinimum", 1);
        var weeks = Enumerable.Range(40, 4).Select(ReasonsToComeSteps.MondayInWeeks).ToArray();
        try
        {
            var (member, _) = await Factory.MemberAsync();
            PreparedBill third;
            using (member)
            {
                third = await Database.PrepareBillAsync(member, moderator.Browser, AppealSteps.ThirdBill, "against", threshold: 1);
                await Database.PrepareBillAsync(member, moderator.Browser, AppealSteps.SecondBill, "for", threshold: 50);
            }

            await admin.IntroduceAsync();
            using var office = NewBrowser();
            async Task ChooseAsync(StandInMp mp, string frequency) =>
                (await office.SendAsync(HttpMethod.Put, MpMailRoutes.TokenOf(await Database.PreferencesTokenAsync(mp.Address)), new MpMailFrequencyRequest { Frequency = frequency }))
                    .StatusCode.ShouldBe(HttpStatusCode.OK);
            await ChooseAsync(MpSteps.Uosyte, "weekly");
            await ChooseAsync(MpSteps.Gluosnis, "before-vote");
            await ChooseAsync(MpSteps.Liepaitis, "stopped");
            (await admin.Browser.PostAsync(MpSendingAdminRoutes.Suppression, new SuppressRequest { Address = MpSteps.Berzinyte.Address, Statement = "Bandymas." }))
                .StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await admin.SetFreshAsync("Digest:Sending", "automatic");
            await admin.SetFreshAsync("Digest:MaxPerWeek", 2);

            async Task<IReadOnlyList<DigestRunInfo>> DueAsync(DateOnly day, int hour) => await Factory.RunDueAsync(MpSendingSteps.At(day, hour, 5));
            async Task StatementAsync(string route, Guid id, string statement) =>
                (await moderator.Browser.PostAsync(AppealRoutes.With(route, id), new StatementRequest { Statement = statement })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

            // Week 1: Thursday; Monday's summary sent; Wednesday's would be the same sitting, covered by Monday's.
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[0].AddDays(3), "adoption");
            await Database.PlanAsync(AppealSteps.SecondBill, weeks[0].AddDays(3), "adoption");
            var w1 = (await DueAsync(weeks[0], 7)).Of("weekly");
            w1.Status.ShouldBe("sent");
            (await DueAsync(weeks[0].AddDays(2), 12)).ShouldBeEmpty("covered by Monday's summary");

            // Week 2: Monday's declined on Sunday; the bill planned for Tuesday, then moved to Thursday.
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[1].AddDays(1), "adoption");
            var w2 = (await DueAsync(weeks[1].AddDays(-1), 7)).Of("weekly");
            w2.Status.ShouldBe("prepared");
            (await moderator.Browser.PostAsync(DigestRoutes.CancelOf(w2.Id), new CancelDigestRequest { Statement = "Bandymas: suvestinė atšaukiama mėnesio bandyme." }))
                .StatusCode.ShouldBe(HttpStatusCode.OK);
            // Monday morning: nothing weekly goes; Tuesday's before-vote summary is prepared (sent at noon).
            (await DueAsync(weeks[1], 7)).ShouldAllBe(r => r.Kind == "before-vote" && r.Status == "prepared", "declined on Sunday, nothing goes on Monday");
            var w2Tuesday = (await DueAsync(weeks[1], 12)).Of("before-vote");
            w2Tuesday.Status.ShouldBe("sent");
            w2Tuesday.Items.Select(i => i.BillNumber).ShouldBe([AppealSteps.ThirdBill], "a declined Monday covers nothing");
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[1].AddDays(3), "adoption");
            (await DueAsync(weeks[1].AddDays(2), 12)).Of("before-vote").Status.ShouldBe("sent");

            // Week 3: the only bill is held during review; nothing is left to go at Monday's time.
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[2].AddDays(3), "adoption");
            var w3 = (await DueAsync(weeks[2].AddDays(-1), 7)).Of("weekly");
            w3.Items.Select(i => i.BillNumber).ShouldBe([AppealSteps.ThirdBill]);
            await StatementAsync(AppealRoutes.HoldRecord, third.Id, "Bandymas: sulaikoma peržiūros metu.");
            (await DueAsync(weeks[2], 7)).Of("weekly").Status.ShouldBe("dropped");
            await StatementAsync(AppealRoutes.ReleaseRecord, third.Id, "Bandymas: siuntimas grąžinamas.");

            // Week 4: Monday's sent; a bill that reached its threshold after Monday's was prepared, and before Tuesday's sitting's
            // summary was (Sunday noon, 8.19.2), is added for Tuesday (sent); the first bill moves to Friday, and that third
            // summary of the week meets the ceiling of two for every MP who had both.
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[3].AddDays(1), "adoption");
            await Database.PlanAsync(AppealSteps.SecondBill, weeks[3].AddDays(3), "adoption");
            (await DueAsync(weeks[3].AddDays(-1), 7)).Of("weekly").Status.ShouldBe("prepared");
            var (late, _) = await Factory.MemberAsync();
            using (late)
            {
                await Database.PrepareBillAsync(late, moderator.Browser, AppealSteps.TaxBill, "for", threshold: 1);
            }

            await Database.PlanAsync(AppealSteps.TaxBill, weeks[3].AddDays(1), "adoption");
            (await DueAsync(weeks[3].AddDays(-1), 12)).Of("before-vote").Status.ShouldBe("prepared");
            (await DueAsync(weeks[3], 7)).Of("weekly").Status.ShouldBe("sent");
            var w4Tuesday = (await DueAsync(weeks[3], 12)).Of("before-vote");
            w4Tuesday.Items.Select(i => i.BillNumber).ShouldBe([AppealSteps.TaxBill], "the first bill was covered by Monday's summary for the same sitting");
            await Database.PlanAsync(AppealSteps.ThirdBill, weeks[3].AddDays(4), "adoption");
            var w4Friday = (await DueAsync(weeks[3].AddDays(3), 12)).Of("before-vote");
            w4Friday.Status.ShouldBe("sent");

            // Over the month: the thresholds, the choices, the suppression list and the ceiling held for every MP.
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_item i JOIN notify.digest_run r ON r.id = i.run_id WHERE i.bill_number = @b AND r.run_date >= @f",
                ("b", AppealSteps.SecondBill), ("f", weeks[0]))).ShouldBe(0, "a bill under its threshold is in no summary");
            var perWeek = await Database.ScalarAsync<long>(
                """
                SELECT coalesce(max(n), 0) FROM (
                    SELECT count(*) AS n FROM notify.digest_delivery d JOIN notify.digest_run r ON r.id = d.run_id
                    WHERE d.recipient = 'official' AND d.status = 'queued' AND r.run_date >= @f AND r.kind <> 'introduction'
                    GROUP BY d.seimas_person_id, date_trunc('week', r.run_date)) AS weekly
                """,
                ("f", weeks[0]));
            perWeek.ShouldBeLessThanOrEqualTo(2, "never over the ceiling");
            async Task<List<(string Kind, string Status)>> OfAsync(StandInMp mp)
            {
                var rows = new List<(string, string)>();
                await using var connection = new Npgsql.NpgsqlConnection(Database.AdminConnectionString);
                await connection.OpenAsync();
                await using var command = new Npgsql.NpgsqlCommand(
                    "SELECT r.kind, d.status FROM notify.digest_delivery d JOIN notify.digest_run r ON r.id = d.run_id WHERE d.seimas_person_id = @p AND d.recipient = 'official' AND r.status = 'sent' AND r.kind <> 'introduction' AND r.run_date >= @f",
                    connection);
                command.Parameters.AddWithValue("p", mp.SeimasPersonId);
                command.Parameters.AddWithValue("f", weeks[0]);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    rows.Add((reader.GetString(0), reader.GetString(1)));
                }

                return rows;
            }

            var uosyte = await OfAsync(MpSteps.Uosyte);
            uosyte.Where(r => r.Status == "queued").Select(r => r.Kind).Distinct().ShouldBe(["weekly"]);
            uosyte.Where(r => r.Kind == "before-vote").ShouldAllBe(r => r.Status == "skipped-preference");
            var gluosnis = await OfAsync(MpSteps.Gluosnis);
            gluosnis.Where(r => r.Status == "queued").Select(r => r.Kind).Distinct().ShouldBe(["before-vote"]);
            (await OfAsync(MpSteps.Liepaitis)).ShouldAllBe(r => r.Status == "skipped-preference");
            (await OfAsync(MpSteps.Berzinyte)).ShouldAllBe(r => r.Status == "suppressed");
            (await Database.MpMailAsync(MpSteps.Berzinyte.Address, "email.mp-digest")).ShouldBeEmpty();
            (await Database.MpMailAsync(MpSteps.Liepaitis.Address, "email.mp-digest")).ShouldBeEmpty();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery d JOIN notify.digest_run r ON r.id = d.run_id WHERE r.status IN ('cancelled', 'dropped') AND d.status = 'queued'"))
                .ShouldBe(0, "a declined or dropped summary sent nothing");
            var friday = await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_delivery WHERE run_id = @r AND status = 'skipped-ceiling'", ("r", w4Friday.Id));
            friday.ShouldBeGreaterThan(0, "the third summary of the week meets the ceiling for MPs who had two");
            (await Database.DeliveryAsync(w4Friday.Id, MpSteps.Gluosnis.SeimasPersonId)).ShouldBe("queued", "he had only one before-vote summary that week");
        }
        finally
        {
            await CleanUpAsync(admin);
            await Database.FreeBillAsync(AppealSteps.SecondBill);
            await Database.FreeBillAsync(AppealSteps.TaxBill);
        }
    }

    /// <summary>The web application with the trial switch <c>Digest:WithoutIntroduction</c>, its mail caught or not.</summary>
    private sealed class TrialSwitchFactory(DatabaseFixture database, bool withoutIntroduction, bool caught) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Digest:WithoutIntroduction", withoutIntroduction ? "true" : "false");
            builder.UseSetting("Email:Caught", caught ? "true" : "false");
        }
    }

    /// <summary>The web application where the data is invented (<c>Demo:Allowed</c>), with its mail caught or not.</summary>
    private sealed class InventedDataFactory(DatabaseFixture database, bool demo, bool caught) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Demo:Allowed", demo ? "true" : "false");
            builder.UseSetting("Email:Caught", caught ? "true" : "false");
        }
    }
}
