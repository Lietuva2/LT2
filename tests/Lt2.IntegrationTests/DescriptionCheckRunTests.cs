using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13.3, "The check job" (owner, 2026-12-22), with a fake provider and fake official texts: an accurate description is
/// marked checked; only the wrong places of an AI text change, with the old text in the history; a text a person wrote stays
/// and moderators read what looks wrong; the daily number, the waits, and nothing done without a reader or a provider.
/// </summary>
public sealed class DescriptionCheckRunTests(DatabaseFixture database) : DescriptionCheckData(database)
{
    private const string Text = "Projektas keičia pavyzdinio įstatymo 4 straipsnį.\n- Įstatymas įsigaliotų 2026 m. gruodžio 1 d.\n- Dydis būtų 800 eurų.";

    private const string Wrong =
        "<verdict>changes</verdict>\n<change>\n<where>description</where>\n<old>2026 m. gruodžio 1 d.</old>\n<new>2027 m. sausio 1 d.</new>\n<why>Įsigalioja 2027 m. sausio 1 d. (2 straipsnis)</why>\n</change>";

    private const string Corrected = "Projektas keičia pavyzdinio įstatymo 4 straipsnį.\n- Įstatymas įsigaliotų 2027 m. sausio 1 d.\n- Dydis būtų 800 eurų.";

    private static readonly NewestBillText Act = new("1 straipsnis. Pavyzdinio įstatymo 4 straipsnio pakeitimas.\n2 straipsnis. Įsigalioja 2027 m. sausio 1 d.", "XV-9892", new DateOnly(2026, 9, 24));

    private SummaryFactory Server => SummaryFactory.Shared(Database);

    private static async Task<DescriptionCheckRunResult> RunAsync(Lt2Factory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDescriptionCheckRun>().RunAsync(CancellationToken.None);
    }

    /// <summary>A description of early September, written by a moderator or, with <paramref name="source"/>, as if by the job.</summary>
    private async Task OutdatedAsync(TestBrowser moderator, string number, string source = "moderator")
    {
        await DescribeAsync(moderator, number, Text);
        await MadeEarlyAsync(number);
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET description_source = @s WHERE bill_number = @n", ("s", source), ("n", number));
    }

    private async Task<string?> OutcomeAsync(string number) =>
        await Database.ScalarAsync<string?>("SELECT max(outcome) FROM appeals.description_check_attempt WHERE bill_number = @n", ("n", number));

    private Task<long> AuditedAsync(string number, string outcome) =>
        Database.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'description.check.made' AND target = @t AND actor_user_id IS NULL AND actor_role = 'system' AND details->>'outcome' = @o",
            ("t", "bill:" + number), ("o", outcome));

    private static async Task<DescriptionCheckResponse?> RowAsync(TestBrowser moderator, string number) =>
        (await moderator.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks)).Bills.SingleOrDefault(b => b.Bill.Number == number);

    private void Forget()
    {
        Server.Newest.Texts.Clear();
        Server.Assistant.CheckAnswers.Clear();
    }

    private async Task WithAsync(Func<TestBrowser, Task> test)
    {
        try
        {
            using var moderator = await StaffMembers.ActiveAsync(Server, Database, "moderator");
            await test(moderator.Browser);
        }
        finally
        {
            Forget();
        }
    }

    [Fact]
    public Task An_accurate_description_is_marked_checked_and_leaves_the_list_with_the_text_compared_in_its_history() => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted);
        Server.Newest.Texts["lt2test9892"] = Act;
        var audited = await AuditedAsync(Adopted, "accurate");

        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1, Accurate: 1));

        var asked = Server.Assistant.Checked.Last();
        (asked.BillNumber, asked.Description, asked.ByPerson, asked.IsAct, asked.DocumentNumber, asked.Text).ShouldBe((Adopted, Text, true, true, "XV-9892", Act.Text));
        (await RowAsync(moderator, Adopted)).ShouldBeNull();
        using var visitor = Server.NewBrowser();
        var record = await visitor.RecordAsync(Adopted);
        (record.Description, record.DescriptionSource).ShouldBe((Text, "moderator"));
        record.DescriptionAt.ShouldBe(DateTimeOffset.Parse("2026-09-01T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        record.DescriptionCheckedAt.ShouldNotBeNull();
        var check = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(Adopted)))[^1];
        (check.Checked, check.TextChanged, check.Statement).ShouldBe(("ai", false,
            "Aprašymą automatiškai palygino DI; žmogus palyginimo neperžiūrėjo.\nPalygintas tekstas: Įstatymas Nr. XV-9892 (TAR, 2026-09-24).\nNetikslumų nerasta."));
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{Adopted}/istorija")).ShouldContain("aprašymas patikrintas (DI), netikslumų nerasta");
        (await AuditedAsync(Adopted, "accurate")).ShouldBe(audited + 1);

        (await RunAsync(Server)).Asked.ShouldBe(0, "answered: nothing is due");
    });

    [Fact]
    public Task Only_the_wrong_place_of_an_AI_text_is_corrected_and_the_old_text_stays_in_the_history() => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted, "ai");
        Server.Newest.Texts["lt2test9892"] = Act;
        Server.Assistant.CheckAnswers[Adopted] = () => Task.FromResult<Result<string>>(Wrong);

        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1, Corrected: 1));

        Server.Assistant.Checked.Last().ByPerson.ShouldBeFalse();
        using var visitor = Server.NewBrowser();
        var record = await visitor.RecordAsync(Adopted);
        (record.Description, record.DescriptionSource).ShouldBe((Corrected, "ai"));
        record.DescriptionAt!.Value.ShouldBeGreaterThan(DateTimeOffset.Parse("2026-12-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var change = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(Adopted)))[^1];
        (change.TextChanged, change.OldText, change.NewText).ShouldBe((true, Text, Corrected));
        change.Statement.ShouldBe(
            "Aprašymą automatiškai palygino ir pataisė DI; žmogus pataisymų neperžiūrėjo.\nPalygintas tekstas: Įstatymas Nr. XV-9892 (TAR, 2026-09-24).\nPakeista: Įsigalioja 2027 m. sausio 1 d. (2 straipsnis)");

        // It is still an AI text nobody has read, so a moderator finds it there, without a note.
        var row = (await RowAsync(moderator, Adopted)).ShouldNotBeNull();
        (row.Checkpoint, row.Note, row.Findings).ShouldBe(("unread", null, null));
    });

    [Theory]
    [InlineData("moderator")]
    [InlineData("ai-draft")]
    public Task A_text_a_person_wrote_or_confirmed_stays_and_moderators_read_what_looks_wrong(string source) => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted, source);
        Server.Newest.Texts["lt2test9892"] = Act;
        Server.Assistant.CheckAnswers[Adopted] = () => Task.FromResult<Result<string>>(Wrong);
        using var visitor = Server.NewBrowser();
        var before = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(Adopted))).Count;

        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1, Found: 1));

        var record = await visitor.RecordAsync(Adopted);
        (record.Description, record.DescriptionSource, record.DescriptionCheckedAt).ShouldBe((Text, source, null));
        (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(Adopted))).Count.ShouldBe(before, "nothing public happened");
        const string Findings = "„2026 m. gruodžio 1 d.“ → „2027 m. sausio 1 d.“: Įsigalioja 2027 m. sausio 1 d. (2 straipsnis)";
        var row = (await RowAsync(moderator, Adopted)).ShouldNotBeNull();
        (row.Checkpoint, row.Note, row.Findings).ShouldBe(("act", "found", Findings));
        var state = await moderator.GetJsonAsync<ModerationBillResponse>(AppealRoutes.ModerationBillOf(Adopted));
        (state.CheckNote, state.CheckFindings).ShouldBe(("found", Findings));
        (await visitor.Client.GetStringAsync("/seimas/" + Adopted)).ShouldNotContain("(2 straipsnis)", customMessage: "the findings are the moderators'");

        (await RunAsync(Server)).Asked.ShouldBe(0, "the answer stands until a person acts");

        // A moderator's correction answers it, and the note goes.
        await DescribeAsync(moderator, Adopted, Corrected);
        (await RowAsync(moderator, Adopted)).ShouldBeNull();
        (await moderator.GetJsonAsync<ModerationBillResponse>(AppealRoutes.ModerationBillOf(Adopted))).CheckNote.ShouldBeNull();
    });

    [Fact]
    public Task The_daily_number_is_the_checks_own_and_the_longest_waiting_goes_first() => WithAsync(async moderator =>
    {
        using var admin = await StaffMembers.SharedAsync(Server, Database, "administrator");
        await admin.Browser.SetSettingAsync("Ai:DescriptionChecksPerDay", 1);
        try
        {
            await OutdatedAsync(moderator, Adopted);
            await OutdatedAsync(moderator, Considered);
            Server.Newest.Texts["lt2test9892"] = Act;
            Server.Newest.Texts[Considered] = new NewestBillText("Projektas po svarstymo.", Considered + "(2)", new DateOnly(2026, 9, 14));

            (await RunAsync(Server)).Asked.ShouldBe(1);
            var asked = Server.Assistant.Checked.Last();
            (asked.BillNumber, asked.IsAct, asked.DocumentNumber).ShouldBe((Considered, false, Considered + "(2)"), "its result is older than the act");
            (await RunAsync(Server)).Asked.ShouldBe(0, "today's number is used");

            await Database.ExecuteAsync("UPDATE appeals.description_check_attempt SET tried_at = tried_at - interval '1 day'");
            (await RunAsync(Server)).Asked.ShouldBe(1, "tomorrow the next");
            Server.Assistant.Checked.Last().BillNumber.ShouldBe(Adopted);

            await admin.Browser.SetSettingAsync("Ai:DescriptionChecksPerDay", 0);
            (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("off"));
        }
        finally
        {
            await admin.Browser.ResetSettingAsync("Ai:DescriptionChecksPerDay");
        }
    });

    [Fact]
    public Task A_text_that_cannot_be_read_and_a_failed_answer_are_tried_again_a_day_later() => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted);
        (await RunAsync(Server)).Asked.ShouldBe(0);
        (await OutcomeAsync(Adopted)).ShouldBe("unavailable");

        Server.Newest.Texts["lt2test9892"] = Act;
        Server.Assistant.CheckAnswers[Adopted] = () => Task.FromResult<Result<string>>("Netikslumų nėra.");
        (await RunAsync(Server)).Asked.ShouldBe(0, "not before a day has passed");
        const string DayLater = "UPDATE appeals.description_check_attempt SET tried_at = tried_at - interval '25 hours', retry_after = retry_after - interval '25 hours'";
        await Database.ExecuteAsync(DayLater);
        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1));
        (await OutcomeAsync(Adopted)).ShouldBe("failed", "an answer not in the form is not used");
        (await RowAsync(moderator, Adopted)).ShouldNotBeNull().Note.ShouldBeNull();

        Server.Assistant.CheckAnswers.Clear();
        await Database.ExecuteAsync(DayLater);
        (await RunAsync(Server)).Accurate.ShouldBe(1);
    });

    [Fact]
    public Task What_the_job_cannot_decide_is_left_to_a_moderator_and_says_so() => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted, "ai");
        await OutdatedAsync(moderator, Considered, "ai");
        Server.Newest.Texts["lt2test9892"] = Act with { Text = new string('a', 100_001) };
        Server.Newest.Texts[Considered] = new NewestBillText("Projektas po svarstymo.", Considered, null);
        Server.Assistant.CheckAnswers[Considered] = () => Task.FromResult<Result<string>>("<verdict>unsure</verdict>");

        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1));

        (await OutcomeAsync(Adopted)).ShouldBe("too-long");
        (await OutcomeAsync(Considered)).ShouldBe("unsure");
        (await RowAsync(moderator, Adopted)).ShouldNotBeNull().Note.ShouldBe("undecided");
        (await RowAsync(moderator, Considered)).ShouldNotBeNull().Note.ShouldBe("undecided");
        await Database.ExecuteAsync("UPDATE appeals.description_check_attempt SET tried_at = tried_at - interval '30 days'");
        (await RunAsync(Server)).Asked.ShouldBe(0, "not repeated: neither the text nor the answer would change");
    });

    [Fact]
    public Task A_description_changed_while_the_provider_answered_keeps_the_person_s_words() => WithAsync(async moderator =>
    {
        await OutdatedAsync(moderator, Adopted, "ai");
        Server.Newest.Texts["lt2test9892"] = Act;
        Server.Assistant.CheckAnswers[Adopted] = async () =>
        {
            await DescribeAsync(moderator, Adopted, "Moderatoriaus parašytas aprašymas.");
            return Wrong;
        };

        (await RunAsync(Server)).ShouldBe(new DescriptionCheckRunResult("done", Asked: 1));

        var record = await moderator.RecordAsync(Adopted);
        (record.Description, record.DescriptionSource).ShouldBe(("Moderatoriaus parašytas aprašymas.", "ai-draft"), "a person rewrote an AI text");
        (await OutcomeAsync(Adopted)).ShouldBe("overtaken");
    });

    [Fact]
    public async Task Without_a_reader_nothing_is_checked_or_tried()
    {
        await OutdatedAsync((await ModeratorAsync()).Browser, Adopted);
        (await RunAsync(Factory)).ShouldBe(new DescriptionCheckRunResult("no-reader"));
        (await OutcomeAsync(Adopted)).ShouldBeNull();
    }
}
