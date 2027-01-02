using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Digests;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lt2.IntegrationTests;

/// <summary>
/// A configured AI provider for the summary and check jobs that never leaves the process: it records what it was given and
/// answers a fixed summary per bill, or "accurate" for a check (or the answer a test sets).
/// </summary>
public sealed class SummaryAssistant : IAiAssistant
{
    public ConcurrentQueue<DraftSource> Asked { get; } = new();

    public ConcurrentDictionary<string, string> Answers { get; } = new(StringComparer.Ordinal);

    /// <summary>The answers to a request that holds the bill's comparison version, before <see cref="Answers"/>.</summary>
    public ConcurrentDictionary<string, string> AnswersWithComparison { get; } = new(StringComparer.Ordinal);

    /// <summary>What happens while the provider is answering on a bill, once, by bill.</summary>
    public ConcurrentDictionary<string, Func<Task>> WhileAnswering { get; } = new(StringComparer.Ordinal);

    public bool IsConfigured => true;

    /// <summary>The model this fake says it asked.</summary>
    public const string Model = "fake-model";

    /// <summary>The fake's summary of a bill; the marker lets tests find it anywhere it might leak.</summary>
    public static string Summary(string bill) => $"Projektas {bill} keičia rinkliavų nustatymo tvarką (DI santraukos bandymas).";

    /// <summary>
    /// The fake's readable title of a bill (design 8.13.1): the answer is this, an empty line, the summary and
    /// <see cref="Tail"/>.
    /// </summary>
    public static string Title(string bill) => $"Keičiama rinkliavų nustatymo tvarka ({bill})";

    /// <summary>The fake's public statement on a bill (design 8.13), a list as the prompts allow.</summary>
    public static string Statement(string bill) => $"Perskaitytas aiškinamasis raštas ({bill}). Praleista:\n- Vyriausybės argumentai už projektą";

    /// <summary>What follows the summary in the fake's answer: the document it rests on (from 1) and the statement.</summary>
    public static string Tail(string bill, int source = 1) => $"\n\nŠaltinis: {source}\nPaaiškinimas:\n{Statement(bill)}";

    public async Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken)
    {
        Asked.Enqueue(request);
        if (WhileAnswering.TryRemove(request.BillNumber, out var happens))
        {
            await happens();
        }

        return new AiAnswer(
            (request.Documents.Any(d => d.Kind == BillDocumentKinds.Comparison) && AnswersWithComparison.TryGetValue(request.BillNumber, out var answer))
                || Answers.TryGetValue(request.BillNumber, out answer)
                ? answer
                : Title(request.BillNumber) + "\n\n" + Summary(request.BillNumber) + Tail(request.BillNumber),
            Model);
    }

    /// <summary>The bills given to judge for "Aktualus" (design 8.13.4), a request each.</summary>
    public ConcurrentQueue<BroadInterestSource> Judged { get; } = new();

    /// <summary>The reasons of the bills the fake marks, by bill; every other bill is a "no".</summary>
    public ConcurrentDictionary<string, string> Interesting { get; } = new(StringComparer.Ordinal);

    public Task<Result<AiAnswer>> JudgeBroadInterestAsync(BroadInterestSource request, CancellationToken cancellationToken)
    {
        Judged.Enqueue(request);
        return Task.FromResult<Result<AiAnswer>>(new AiAnswer(string.Join("\n", request.Bills.Select((b, i) =>
            Interesting.TryGetValue(b.BillNumber, out var reason) ? $"{i + 1}: yes – {reason}" : $"{i + 1}: no")), Model));
    }

    /// <summary>The requests to tag bills (design 8.13.5).</summary>
    public ConcurrentQueue<BillTagsSource> Tagged { get; } = new();

    /// <summary>The tags of the bills the fake knows, as the provider writes them, by bill; it says nothing of the others.</summary>
    public ConcurrentDictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);

    public Task<Result<AiAnswer>> TagBillsAsync(BillTagsSource request, CancellationToken cancellationToken)
    {
        Tagged.Enqueue(request);
        return Task.FromResult<Result<AiAnswer>>(new AiAnswer(string.Join("\n", request.Bills.Select((b, i) => Tags.TryGetValue(b.BillNumber, out var tags) ? $"{i + 1}: {tags}" : "")), Model));
    }

    /// <summary>The descriptions given for a check (design 8.13.3).</summary>
    public ConcurrentQueue<DescriptionCheckSource> Checked { get; } = new();

    /// <summary>The answer to a check, by bill: what the test makes of the question; without one, "accurate".</summary>
    public ConcurrentDictionary<string, Func<Task<Result<string>>>> CheckAnswers { get; } = new(StringComparer.Ordinal);

    public async Task<Result<AiAnswer>> CheckDescriptionAsync(DescriptionCheckSource request, CancellationToken cancellationToken)
    {
        Checked.Enqueue(request);
        var given = CheckAnswers.TryGetValue(request.BillNumber, out var answer) ? await answer() : "<verdict>accurate</verdict>";
        return given.IsSuccess ? new AiAnswer(given.Value, Model) : given.Error!;
    }
}

/// <summary>The newest official texts a test gives (design 8.13.3): by bill after Svarstymas, by act id after publication; none means "unavailable".</summary>
public sealed class FakeNewestTexts : INewestBillTexts
{
    public ConcurrentDictionary<string, NewestBillText> Texts { get; } = new(StringComparer.Ordinal);

    /// <summary>What happens while a bill's text after Svarstymas is read, by bill.</summary>
    public ConcurrentDictionary<string, Func<Task>> WhileRead { get; } = new(StringComparer.Ordinal);

    public bool CanReadConsidered => true;

    public bool CanReadActs => true;

    public async Task<NewestBillText?> ReadConsideredAsync(string billNumber, CancellationToken cancellationToken)
    {
        if (WhileRead.TryGetValue(billNumber, out var happens))
        {
            await happens();
        }

        return Texts.GetValueOrDefault(billNumber);
    }

    public Task<NewestBillText?> ReadActAsync(string actId, CancellationToken cancellationToken) => Task.FromResult(Texts.GetValueOrDefault(actId));
}

/// <summary>A reader of the bills' official documents that serves what a test gives it: null for a bill means "unavailable".</summary>
public sealed class FakeBillTexts(DatabaseFixture database) : IBillTextSource
{
    public ConcurrentDictionary<string, IReadOnlyList<BillDocument>?> Texts { get; } = new(StringComparer.Ordinal);

    public bool CanRead => true;

    /// <summary>What happens while a bill's documents are read, once, by bill.</summary>
    public ConcurrentDictionary<string, Func<Task>> WhileReading { get; } = new(StringComparer.Ordinal);

    /// <summary>The documents a test gives, read for the bill's version as it was before <see cref="WhileReading"/>.</summary>
    public async Task<BillReading> ReadAsync(string billNumber, CancellationToken cancellationToken)
    {
        var address = WithoutAddress.ContainsKey(billNumber) ? null : await AddressAsync(billNumber);
        if (WhileReading.TryRemove(billNumber, out var happens))
        {
            await happens();
        }

        return new BillReading(address, Texts.GetValueOrDefault(billNumber) ?? []);
    }

    /// <summary>The bill's address as the Seimas data gave it, when it names a document that can be read; otherwise its invented text's.</summary>
    public async Task<string> AddressAsync(string bill) =>
        await database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = @b", ("b", bill)) is { } given
            && BillTextAddresses.BillDocumentId(given) is not null ? given : Text(bill).Address!;

    /// <summary>The bills' comparison versions, read only when the first answer was "not enough"; every other bill has none.</summary>
    public ConcurrentDictionary<string, BillDocument> Comparisons { get; } = new(StringComparer.Ordinal);

    public Task<BillDocument?> ReadComparisonAsync(string billNumber, string? address, CancellationToken cancellationToken)
    {
        ComparedFor.Enqueue((billNumber, address));
        return Task.FromResult(Comparisons.GetValueOrDefault(billNumber));
    }

    /// <summary>The bills' explanatory notes, for the authors' keywords (design 8.13.5); every other bill has none.</summary>
    public ConcurrentDictionary<string, BillNote> Notes { get; } = new(StringComparer.Ordinal);

    public Task<BillNote?> ReadNoteAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult(Notes.GetValueOrDefault(billNumber));

    /// <summary>The bills' packages as their pages list them; the page of every other bill cannot be read.</summary>
    public ConcurrentDictionary<string, IReadOnlyList<string>> Packages { get; } = new(StringComparer.Ordinal);

    /// <summary>The bills whose packages were asked for.</summary>
    public ConcurrentQueue<string> PackagesAsked { get; } = new();

    public Task<IReadOnlyList<string>?> ReadPackageAsync(string billNumber, CancellationToken cancellationToken)
    {
        PackagesAsked.Enqueue(billNumber);
        return Task.FromResult(Packages.GetValueOrDefault(billNumber));
    }

    /// <summary>The bills' versions whose comparison versions were asked for.</summary>
    public ConcurrentQueue<(string Bill, string? Address)> ComparedFor { get; } = new();

    /// <summary>The bills whose text has no known address; every other bill has one.</summary>
    public ConcurrentDictionary<string, bool> WithoutAddress { get; } = new(StringComparer.Ordinal);

    /// <summary>A bill's comparison version, its changes marked (design 8.13).</summary>
    public static BillDocument Comparison(string bill) =>
        new(BillDocumentKinds.Comparison,
            $"Lyginamasis variantas ({bill}). Rinkliavos dydį nustato [-ministras-] [+savivaldybės taryba+].",
            $"https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/lyginamasis-{bill}");

    public static BillDocument Note(string bill) =>
        new(BillDocumentKinds.ExplanatoryNote,
            $"Aiškinamasis raštas ({bill}). Projektu siūloma leisti savivaldybėms nustatyti rinkliavų dydį pagal sąnaudas.",
            $"https://e-seimas.lrs.lt/bandymas/{bill}");

    /// <summary>A bill's own text, read after its explanatory note (design 8.13).</summary>
    public static BillDocument Text(string bill) =>
        new(BillDocumentKinds.BillText,
            $"Projekto tekstas ({bill}). 1 straipsnis. Rinkliavos dydį nustato savivaldybės taryba pagal sąnaudas.",
            $"https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pavyzdys-{bill}");
}

/// <summary>The web application with a fake provider and fake text sources in place of the "not configured" and "unavailable" ones.</summary>
public sealed class SummaryFactory(DatabaseFixture database) : Lt2Factory(database)
{
    private static readonly Lock Gate = new();
    private static SummaryFactory? _shared;

    /// <summary>One for the whole run, like <see cref="ApiTest.Factory"/>: a host per test was slow. The tests count what the
    /// fakes were asked from where they started and clear what they set.</summary>
    public static SummaryFactory Shared(DatabaseFixture database)
    {
        lock (Gate)
        {
            return _shared ??= new SummaryFactory(database);
        }
    }

    public SummaryAssistant Assistant { get; } = new();

    public FakeBillTexts TextSource { get; } = new(database);

    public FakeNewestTexts Newest { get; } = new();

    /// <summary>The documents the fake source serves, by bill.</summary>
    public ConcurrentDictionary<string, IReadOnlyList<BillDocument>?> Texts => TextSource.Texts;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAiAssistant>();
            services.AddSingleton<IAiAssistant>(Assistant);
            services.RemoveAll<IBillTextSource>();
            services.AddSingleton<IBillTextSource>(TextSource);
            services.RemoveAll<INewestBillTexts>();
            services.AddSingleton<INewestBillTexts>(Newest);
        });
    }
}

/// <summary>
/// Design 8.13 over HTTP and the job: the description and its AI summary. With no provider and no reader nothing offers or
/// promises a summary and every other path works; with fakes (no test calls a real provider or reads e-seimas) the job
/// fills descriptions in the stated order, keeps the daily number, waits seven days after an unavailable or insufficient
/// text, never writes over a person's text or a removed one, and audits without the text. A reported summary reaches the
/// queue and is confirmed, corrected or removed; visitors and members see the label and the report control and nothing of
/// the moderators'; summaries to MPs carry no description.
/// </summary>
public sealed class DescriptionSummaryTests(DatabaseFixture database) : ApiTest(database)
{
    private static readonly string[] Bills = [AppealSteps.TaxBill, AppealSteps.SecondBill, AppealSteps.ThirdBill];
    private static readonly TimeZoneInfo Vilnius = Lt2.SharedKernel.VilniusTime.Zone;

    private SummaryFactory Summaries => SummaryFactory.Shared(Database);

    /// <summary>
    /// The three bills without records, plans, followers, asks or earlier tries; the job then sees only what the test sets up
    /// (other classes' followers would put a bill on "Projektai be aprašymo", its queue).
    /// </summary>
    private async Task FreshAsync()
    {
        foreach (var bill in Bills)
        {
            await Database.FreeBillAsync(bill);
            await Database.UnfollowBillAsync(bill);
        }

        await Database.ExecuteAsync("DELETE FROM appeals.description_ask WHERE bill_number = ANY(@b)", ("b", Bills));
        await Database.ExecuteAsync("DELETE FROM appeals.summary_attempt");
        await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = ANY(@b)", ("b", Bills));
    }

    private static async Task<SummaryRun> RunAsync(Lt2Factory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDescriptionSummaries>().RunAsync(CancellationToken.None);
    }

    private Task PlanAsync(string bill, DateOnly date) =>
        Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'entry', now(), now())",
            ("b", bill), ("d", date));

    private static DateOnly Today => ReasonsToComeSteps.VilniusToday();

    /// <summary>The job's audit entries for a bill with the system as the actor and the model named, ever: the audit log is
    /// never cleared, so a test counts from where it started.</summary>
    private Task<long> SummariesAuditedAsync(string bill) =>
        Database.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'description.summary.made' AND target = @t AND actor_user_id IS NULL AND actor_role = 'system' AND details->>'model' = @m",
            ("t", "bill:" + bill), ("m", SummaryAssistant.Model));

    /// <summary>
    /// Pretends the job's tries happened <paramref name="days"/> Vilnius days earlier (its daily number and waits move with
    /// them): calendar days in Vilnius, not 24 hours, so a try at 23:30 on the night the clocks go back is on the day before.
    /// </summary>
    private Task AgeAttemptsAsync(int days) =>
        Database.ExecuteAsync(
            """
            UPDATE appeals.summary_attempt
               SET tried_at = ((tried_at AT TIME ZONE 'Europe/Vilnius') - make_interval(days => @d)) AT TIME ZONE 'Europe/Vilnius',
                   retry_after = ((retry_after AT TIME ZONE 'Europe/Vilnius') - make_interval(days => @d)) AT TIME ZONE 'Europe/Vilnius'
            """,
            ("d", days));

    [Fact]
    public async Task Without_a_reader_or_a_provider_nothing_offers_or_promises_a_summary_and_every_other_path_works()
    {
        await FreshAsync();
        var run = await RunAsync(Factory);
        run.ShouldBe(new SummaryRun("no-reader", 0, 0));
        (await RunAsync(Factory)).ShouldBe(new SummaryRun("no-reader", 0, 0), "and so again on the next run");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.bill_record WHERE bill_number = ANY(@b)", ("b", Bills))).ShouldBe(0, "nothing was made");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.summary_attempt")).ShouldBe(0);

        using var visitor = NewBrowser();
        (await visitor.GetJsonAsync<AppealRulesResponse>(AppealRoutes.Rules)).AiSummaries.ShouldBeFalse();
        var method = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/metodika"));
        method.ShouldContain("id=\"descriptions\"");
        method.ShouldContain("Sukurta DI · žmonių neperžiūrėta", customMessage: "the labels are explained");
        method.ShouldNotContain("id=\"ai-summaries\"", customMessage: "nothing promises a summary");
        method.ShouldContain("src/Modules/Lt2.Appeals/Ai/description-draft.prompt.md", customMessage: "the page names every public prompt (8.13)");
        method.ShouldContain("src/Modules/Lt2.Appeals/Ai/description-summary.prompt.md", customMessage: "the page names every public prompt (8.13)");
        method.ShouldContain("src/Modules/Lt2.Appeals/Ai/description-check.prompt.md", customMessage: "the page names every public prompt (8.13)");
        method.ShouldContain("src/Modules/Lt2.Appeals/Ai/broad-interest.prompt.md", customMessage: "the page names every public prompt (8.13.4)");
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.SecondBill));
        page.ShouldContain("Šio projekto aprašymo dar nėra.");
        page.ShouldNotContain("santrauk", Case.Insensitive);

        // A moderator still writes a description, and a member still takes a side.
        using var moderator = await StaffMembers.SharedAsync(Factory, Database, "moderator");
        var (member, _) = await Factory.MemberAsync("Giedrė Slapta");
        using var _m = member;
        var prepared = await Database.PrepareBillAsync(member, moderator.Browser, AppealSteps.SecondBill, "for");
        (await visitor.RecordAsync(AppealSteps.SecondBill)).DescriptionSource.ShouldBe("moderator");
        prepared.Number.ShouldBe(AppealSteps.SecondBill);
    }

    [Fact]
    public async Task With_a_provider_and_texts_the_job_fills_descriptions_those_people_want_first_then_planned_within_the_daily_number()
    {
        await FreshAsync();
        using var admin = await StaffMembers.SharedAsync(Summaries, Database, "administrator");
        await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 2);
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill)];
            }

            // XVP-0533 has a participant, so it is on "Projektai be aprašymo"; nobody touched the others: XVP-0618 is planned, XVP-0412
            // is not.
            await PlanAsync(AppealSteps.ThirdBill, Today.AddDays(3));
            var (member, _) = await Summaries.MemberAsync("Giedrė Slapta");
            using var _m = member;
            (await member.TakeSideAsync(AppealSteps.SecondBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            using var visitor = Summaries.NewBrowser();
            (await visitor.GetJsonAsync<AppealRulesResponse>(AppealRoutes.Rules)).AiSummaries.ShouldBeTrue();
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/metodika")).ShouldContain("id=\"ai-summaries\"");

            // The class's other tests summarise the same bill, in an order that changes with the folder the tests run from.
            var auditedBefore = await SummariesAuditedAsync(AppealSteps.SecondBill);
            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 2, 2));
            Summaries.Assistant.Asked.Skip(asked).Select(a => a.BillNumber).ShouldBe([AppealSteps.SecondBill, AppealSteps.ThirdBill], "the bill people want first, then the planned one");

            // Only the number, the title and the official text went to the provider, with the job's own prompt (decided
            // by the owner on 2026-11-14), not the moderator's draft prompt.
            var sent = Summaries.Assistant.Asked.Skip(asked).First();
            (sent.BillNumber, sent.BillTitle, sent.Purpose).ShouldBe((AppealSteps.SecondBill, "Vietinių rinkliavų įstatymo pataisa", DraftPurpose.Summary));
            sent.Documents.ShouldBe([FakeBillTexts.Note(AppealSteps.SecondBill)]);
            Summaries.Assistant.Asked.Skip(asked).ShouldAllBe(a => a.Purpose == DraftPurpose.Summary);

            var made = await visitor.RecordAsync(AppealSteps.SecondBill);
            made.Description.ShouldBe(SummaryAssistant.Summary(AppealSteps.SecondBill));
            made.DescriptionSource.ShouldBe("ai");
            made.PlainTitle.ShouldBe(SummaryAssistant.Title(AppealSteps.SecondBill), "the job stores the title with the description");
            (await Database.ScalarAsync<string>("SELECT plain_title FROM appeals.bill_card WHERE bill_number = @n", ("n", AppealSteps.SecondBill)))
                .ShouldBe(SummaryAssistant.Title(AppealSteps.SecondBill), "and the bill's search card holds it (design 8.12.5)");
            made.DescriptionUrl.ShouldBe(FakeBillTexts.Note(AppealSteps.SecondBill).Address);
            made.DescriptionAt.ShouldNotBeNull().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-5));
            var madeHistory = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(AppealSteps.SecondBill))).ShouldHaveSingleItem();
            madeHistory.NewText.ShouldBe(SummaryAssistant.Summary(AppealSteps.SecondBill));
            (madeHistory.TextChanged, madeHistory.TitleChanged, madeHistory.OldTitle, madeHistory.NewTitle)
                .ShouldBe((true, true, (string?)null, SummaryAssistant.Title(AppealSteps.SecondBill)), "one entry holds both");
            (madeHistory.UrlChanged, madeHistory.NewUrl, madeHistory.Confirmed, madeHistory.Statement)
                .ShouldBe((true, FakeBillTexts.Note(AppealSteps.SecondBill).Address, false, SummaryAssistant.Statement(AppealSteps.SecondBill)), "with the address and the answer's statement (design 8.13)");
            (await visitor.RecordAsync(AppealSteps.TaxBill)).Description.ShouldBeEmpty("the daily number was reached");

            // Audited with the system as the actor: the bill and the model, never the text.
            (await SummariesAuditedAsync(AppealSteps.SecondBill)).ShouldBe(auditedBefore + 1);
            (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'description.summary.made' AND coalesce(details::text, '') LIKE '%santraukos bandymas%'")).ShouldBe(0);

            // The same day nothing more is asked; the next day the last bill gets its summary.
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 0, 0));
            await AgeAttemptsAsync(1);
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 1, 1));
            (await visitor.RecordAsync(AppealSteps.TaxBill)).DescriptionSource.ShouldBe("ai");
            (await visitor.RecordAsync(AppealSteps.SecondBill)).Counts.For.ShouldBe(1, "the side taken before stays on the record the summary joined");

            // 0 switches the job off.
            await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 0);
            await FreshAsync();
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("off", 0, 0));
            (await visitor.GetJsonAsync<AppealRulesResponse>(AppealRoutes.Rules)).AiSummaries.ShouldBeFalse();
        }
        finally
        {
            await admin.Browser.ResetSettingAsync("Ai:SummariesPerDay");
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Owner, 2026-12-22: "Projektai be aprašymo" is the job's queue. The bill the most members asked about comes first, a
    /// finished one too (its record is then closed, with the AI text), before one that is only planned; both leave the list for
    /// "Tikrintini aprašymai", and the asks stay until a person confirms.
    /// </summary>
    [Fact]
    public async Task Bills_members_asked_about_are_described_first_a_finished_one_too_and_go_to_the_list_of_texts_to_read()
    {
        const long finalVote = 99406001;
        async Task CleanAsync()
        {
            await FreshAsync();
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @id", ("id", finalVote));
        }

        await CleanAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        try
        {
            await Database.ExecuteAsync(
                """
                INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
                SELECT @id, agenda_item_id, bill_id, held_at + interval '7 days', 'Priėmimas', type, 'StageResult', 'Adoption', false, true, "for", against, abstain, voted, seats
                FROM parliament.vote WHERE id = 99100102;
                INSERT INTO parliament.vote_bill (vote_id, bill_id) SELECT id, bill_id FROM parliament.vote WHERE id = @id ON CONFLICT DO NOTHING;
                """,
                ("id", finalVote));
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill)];
            }

            // A finished bill nobody asked about is left alone; the planned one nobody touched is taken.
            await PlanAsync(AppealSteps.SecondBill, Today.AddDays(1));
            Summaries.Texts[AppealSteps.TaxBill] = null;
            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).Made.ShouldBe(1);
            Summaries.Assistant.Asked.Skip(asked).Select(a => a.BillNumber).ShouldBe([AppealSteps.SecondBill]);
            await Database.FreeBillAsync(AppealSteps.SecondBill);
            await Database.ExecuteAsync("DELETE FROM appeals.summary_attempt");

            var (member, _) = await Summaries.MemberAsync(consent: false);
            using var _m = member;
            using (var ask = await member.SendAsync(HttpMethod.Put, AppealRoutes.DescriptionAskOf(AppealSteps.ThirdBill)))
            {
                ask.StatusCode.ShouldBe(HttpStatusCode.NoContent, await ask.Content.ReadAsStringAsync());
            }

            asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).Made.ShouldBe(2);
            Summaries.Assistant.Asked.Skip(asked).Select(a => a.BillNumber).ShouldBe([AppealSteps.ThirdBill, AppealSteps.SecondBill], "the asked one first, though finished and not planned");

            var made = await moderator.Browser.RecordAsync(AppealSteps.ThirdBill);
            (made.Status, made.DescriptionSource, made.Description).ShouldBe(("closed", "ai", SummaryAssistant.Summary(AppealSteps.ThirdBill)));
            (await moderator.Browser.GetJsonAsync<UndescribedBillsResponse>(AppealRoutes.Undescribed)).Bills.ShouldNotContain(b => b.Bill.Number == AppealSteps.ThirdBill);
            var unread = (await moderator.Browser.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks)).Bills
                .Where(b => b.Checkpoint == DescriptionCheckpoints.Unread && Bills.Contains(b.Bill.Number)).ToList();
            unread.Select(b => (b.Bill.Number, b.Finished, b.Unread!.Asks)).ShouldBe([(AppealSteps.ThirdBill, true, 1), (AppealSteps.SecondBill, false, 0)], "the asked one first");

            using (var confirmed = await moderator.Browser.PostAsync(AppealRoutes.ConfirmDescriptionOf(AppealSteps.ThirdBill), new ModerationRequest()))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await confirmed.Content.ReadAsStringAsync());
            }

            (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.description_ask WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe(0, "a person's word answers the asks");
        }
        finally
        {
            Summaries.Texts.Clear();
            await CleanAsync();
        }
    }

    [Fact]
    public async Task An_unavailable_or_insufficient_text_is_tried_again_only_after_seven_days_and_nothing_is_stored()
    {
        await FreshAsync();
        try
        {
            Summaries.Texts[AppealSteps.SecondBill] = null;
            Summaries.Texts[AppealSteps.ThirdBill] = [FakeBillTexts.Note(AppealSteps.ThirdBill)];
            Summaries.Assistant.Answers[AppealSteps.ThirdBill] = "„Iš pateikto teksto neaišku, ką projektas keičia.“";
            Summaries.Texts[AppealSteps.TaxBill] = [new BillDocument(BillDocumentKinds.ExplanatoryNote, new string('a', 200_001), "https://e-seimas.lrs.lt/bandymas/ilgas")];

            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 1, 0));
            Summaries.Assistant.Asked.Skip(asked).Select(a => a.BillNumber).ShouldBe([AppealSteps.ThirdBill], "an unavailable or over-long text is never sent");
            (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.bill_record WHERE bill_number = ANY(@b)", ("b", Bills))).ShouldBe(0, "nothing stored, no record made");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.SecondBill))).ShouldBe("unavailable");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe("insufficient");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.TaxBill))).ShouldBe("unavailable");

            // Six days later: still waiting. Seven days: tried again.
            Summaries.Texts[AppealSteps.SecondBill] = [FakeBillTexts.Note(AppealSteps.SecondBill)];
            await AgeAttemptsAsync(6);
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 0, 0));
            await AgeAttemptsAsync(1);
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 2, 1));
            (await Database.ScalarAsync<string>("SELECT description_source FROM appeals.bill_record WHERE bill_number = @b", ("b", AppealSteps.SecondBill))).ShouldBe("ai");
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.Assistant.Answers.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task When_the_texts_are_not_enough_the_comparison_version_is_read_and_the_assistant_is_asked_once_more()
    {
        await FreshAsync();
        const string NotEnough = "Iš pateikto teksto neaišku, ką projektas keičia.";
        using var admin = await StaffMembers.SharedAsync(Summaries, Database, "administrator");
        await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 5);
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
                Summaries.TextSource.Comparisons[bill] = FakeBillTexts.Comparison(bill);
            }

            // The first bill's texts are enough; the second's only with the comparison version, which its answer names; the third's not even then.
            foreach (var bill in new[] { AppealSteps.SecondBill, AppealSteps.ThirdBill })
            {
                Summaries.Assistant.Answers[bill] = NotEnough;
            }

            Summaries.Assistant.AnswersWithComparison[AppealSteps.SecondBill] =
                SummaryAssistant.Title(AppealSteps.SecondBill) + "\n\n" + SummaryAssistant.Summary(AppealSteps.SecondBill) + SummaryAssistant.Tail(AppealSteps.SecondBill, source: 3);

            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 3, 2), "a bill counts once in the daily number");

            string[] first = [BillDocumentKinds.ExplanatoryNote, BillDocumentKinds.BillText];
            string[][] KindsSent(string bill) =>
                [.. Summaries.Assistant.Asked.Skip(asked).Where(a => a.BillNumber == bill).Select(a => a.Documents.Select(d => d.Kind).ToArray())];
            KindsSent(AppealSteps.TaxBill).ShouldBe([first], "enough: the comparison version is not read");
            KindsSent(AppealSteps.SecondBill).ShouldBe([first, [.. first, BillDocumentKinds.Comparison]]);
            KindsSent(AppealSteps.ThirdBill).ShouldBe([first, [.. first, BillDocumentKinds.Comparison]]);

            using var visitor = Summaries.NewBrowser();
            var made = await visitor.RecordAsync(AppealSteps.SecondBill);
            made.Description.ShouldBe(SummaryAssistant.Summary(AppealSteps.SecondBill));
            made.DescriptionUrl.ShouldBe(await Summaries.TextSource.AddressAsync(AppealSteps.SecondBill), "the bill's text, whose changes the comparison version shows");
            (await visitor.RecordAsync(AppealSteps.ThirdBill)).Description.ShouldBeEmpty();
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe("insufficient");
        }
        finally
        {
            await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 30);
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task A_description_that_lacked_the_comparison_version_is_made_again_with_it_and_stands_when_that_gives_none()
    {
        await FreshAsync();
        using var admin = await StaffMembers.SharedAsync(Summaries, Database, "administrator");
        await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 5);
        static string Answer(string bill, string description) => SummaryAssistant.Title(bill) + "\n\n" + description + SummaryAssistant.Tail(bill);
        static string First(string bill) => $"Projektas {bill} pakeistų vieną nuostatą.";
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
                Summaries.Assistant.Answers[bill] = Answer(bill, First(bill)) + "\nLyginamasis variantas: reikia";
            }

            // The first bill has a comparison version, the second's gives no usable answer, the third has none.
            Summaries.TextSource.Comparisons[AppealSteps.TaxBill] = FakeBillTexts.Comparison(AppealSteps.TaxBill);
            Summaries.TextSource.Comparisons[AppealSteps.SecondBill] = FakeBillTexts.Comparison(AppealSteps.SecondBill);
            Summaries.Assistant.AnswersWithComparison[AppealSteps.TaxBill] = Answer(AppealSteps.TaxBill, SummaryAssistant.Summary(AppealSteps.TaxBill));
            Summaries.Assistant.AnswersWithComparison[AppealSteps.SecondBill] = "Netinkamas atsakymas";

            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 3, 3), "a bill counts once in the daily number");
            Summaries.Assistant.Asked.Skip(asked).Count(a => a.BillNumber == AppealSteps.TaxBill).ShouldBe(2);
            Summaries.Assistant.Asked.Skip(asked).Count(a => a.BillNumber == AppealSteps.SecondBill).ShouldBe(2);
            Summaries.Assistant.Asked.Skip(asked).Count(a => a.BillNumber == AppealSteps.ThirdBill).ShouldBe(1);

            using var visitor = Summaries.NewBrowser();
            (await visitor.RecordAsync(AppealSteps.TaxBill)).Description.ShouldBe(SummaryAssistant.Summary(AppealSteps.TaxBill));
            (await visitor.RecordAsync(AppealSteps.SecondBill)).Description.ShouldBe(First(AppealSteps.SecondBill));
            (await visitor.RecordAsync(AppealSteps.ThirdBill)).Description.ShouldBe(First(AppealSteps.ThirdBill));
        }
        finally
        {
            await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 30);
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13: the public note never says that the comparison version was missing, whichever answer is stored: the first one, when the
    /// second is not a description, or a second one that denies what it was sent. A note that names what was read stays as written.
    /// </summary>
    [Fact]
    public async Task The_public_note_never_says_that_a_document_was_missing()
    {
        await FreshAsync();
        using var admin = await StaffMembers.SharedAsync(Summaries, Database, "administrator");
        await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 5);
        const string Claim = "Perskaitytas projekto tekstas. Lyginamojo varianto nebuvo, todėl neatskirta, kurie žodžiai nauji.";
        const string Read = "Perskaitytas lyginamasis variantas. Praleista: Vyriausybės argumentai.";
        static string Answer(string bill, string statement) => SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + "\n\nŠaltinis: 1\nPaaiškinimas: " + statement;
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
                Summaries.TextSource.Comparisons[bill] = FakeBillTexts.Comparison(bill);
                Summaries.Assistant.Answers[bill] = Answer(bill, Claim) + "\nLyginamasis variantas: reikia";
            }

            Summaries.Assistant.AnswersWithComparison[AppealSteps.TaxBill] = "Netinkamas atsakymas";
            Summaries.Assistant.AnswersWithComparison[AppealSteps.SecondBill] = Answer(AppealSteps.SecondBill, "Lyginamasis variantas nepateiktas. Praleista: Vyriausybės argumentai.");
            Summaries.Assistant.AnswersWithComparison[AppealSteps.ThirdBill] = Answer(AppealSteps.ThirdBill, Read);

            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 3, 3), "a bill counts once in the daily number");

            (await StatementAsync(AppealSteps.TaxBill)).ShouldBe("Perskaitytas projekto tekstas.");
            (await StatementAsync(AppealSteps.SecondBill)).ShouldBe(
                "Perskaityta: aiškinamasis raštas, projekto tekstas, lyginamasis variantas. Praleista: Vyriausybės argumentai.");
            (await StatementAsync(AppealSteps.ThirdBill)).ShouldBe(Read);

            // A moderator's draft goes the same way.
            using var drafted = await admin.Browser.PostAsync(AppealRoutes.DescriptionDraftOf(AppealSteps.TaxBill), new DescriptionDraftRequest { SourceText = "" });
            (await drafted.ReadAsync<DescriptionDraftResponse>()).Statement.ShouldBe("Perskaitytas projekto tekstas.");
        }
        finally
        {
            await admin.Browser.SetSettingAsync("Ai:SummariesPerDay", 30);
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            await FreshAsync();
        }

        Task<string?> StatementAsync(string bill) => Database.ScalarAsync<string?>(
            "SELECT r.new_value FROM appeals.revision r JOIN appeals.bill_record b ON b.id = r.entity_id WHERE b.bill_number = @b AND r.field = 'statement'", ("b", bill));
    }

    /// <summary>
    /// Design 8.13: the bill's text that did not fit beside a long explanatory note is sent with the comparison version, in the note's place;
    /// each answer's number names a document of its own request.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_second_try_has_the_bill_s_text_the_first_had_no_room_for(bool answers)
    {
        var bill = AppealSteps.ThirdBill;
        await FreshAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        static string Answer(string bill, int source) => SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + SummaryAssistant.Tail(bill, source);
        try
        {
            Summaries.Texts[bill] =
            [
                FakeBillTexts.Note(bill) with { Text = new string('a', 140_000) },
                FakeBillTexts.Text(bill) with { Text = new string('b', 90_000) },
            ];
            Summaries.TextSource.Comparisons[bill] = FakeBillTexts.Comparison(bill) with { Text = new string('l', 50_000) };
            Summaries.Assistant.Answers[bill] = Answer(bill, 1) + "\nLyginamasis variantas: reikia";
            Summaries.Assistant.AnswersWithComparison[bill] = answers ? Answer(bill, 1) : "Netinkamas atsakymas";
            var address = answers ? FakeBillTexts.Text(bill).Address : FakeBillTexts.Note(bill).Address;

            var asked = Summaries.Assistant.Asked.Count;
            using (var drafted = await moderator.Browser.PostAsync(AppealRoutes.DescriptionDraftOf(bill), new DescriptionDraftRequest { SourceText = "" }))
            {
                (await drafted.ReadAsync<DescriptionDraftResponse>()).DescriptionUrl.ShouldBe(address);
            }

            (await RunAsync(Summaries)).Made.ShouldBe(1);
            (await moderator.Browser.RecordAsync(bill)).DescriptionUrl.ShouldBe(address);

            string[][] twice = [[BillDocumentKinds.ExplanatoryNote], [BillDocumentKinds.BillText, BillDocumentKinds.Comparison]];
            var requests = Summaries.Assistant.Asked.Skip(asked).Where(a => a.BillNumber == bill).ToList();
            requests.Select(a => a.Documents.Select(d => d.Kind).ToArray()).ShouldBe([.. twice, .. twice], "the draft's two requests and the job's");
            requests.ShouldAllBe(a => a.Documents.Sum(d => d.Text.Length) <= 200_000);
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task A_bill_without_an_address_is_tried_again_the_next_day_and_described_once_it_has_one()
    {
        await FreshAsync();
        try
        {
            Summaries.TextSource.WithoutAddress[AppealSteps.SecondBill] = true;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 0, 0));
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.SecondBill))).ShouldBe("no-address");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe("unavailable");

            Summaries.TextSource.WithoutAddress.Clear();
            Summaries.Texts[AppealSteps.SecondBill] = [FakeBillTexts.Note(AppealSteps.SecondBill)];
            Summaries.Texts[AppealSteps.ThirdBill] = [FakeBillTexts.Note(AppealSteps.ThirdBill)];
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 0, 0), "not the same day");
            await AgeAttemptsAsync(1);
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 1, 1), "the other bill's text was unavailable, so it waits seven days");
            (await Database.ScalarAsync<string>("SELECT description_source FROM appeals.bill_record WHERE bill_number = @b", ("b", AppealSteps.SecondBill))).ShouldBe("ai");
        }
        finally
        {
            Summaries.TextSource.WithoutAddress.Clear();
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task An_answer_without_a_valid_title_is_a_failure_and_stores_nothing()
    {
        await FreshAsync();
        try
        {
            Summaries.Texts[AppealSteps.SecondBill] = [FakeBillTexts.Note(AppealSteps.SecondBill)];
            Summaries.Texts[AppealSteps.ThirdBill] = [FakeBillTexts.Note(AppealSteps.ThirdBill)];
            Summaries.Texts[AppealSteps.TaxBill] = null;
            Summaries.Assistant.Answers[AppealSteps.SecondBill] = SummaryAssistant.Summary(AppealSteps.SecondBill);
            Summaries.Assistant.Answers[AppealSteps.ThirdBill] = new string('x', 91) + "\n\n" + SummaryAssistant.Summary(AppealSteps.ThirdBill) + SummaryAssistant.Tail(AppealSteps.ThirdBill);

            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 2, 0));
            (await Database.ScalarAsync<long>("SELECT count(*) FROM appeals.bill_record WHERE bill_number = ANY(@b)", ("b", Bills))).ShouldBe(0, "nothing stored, no record made");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.SecondBill))).ShouldBe("failed");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe("failed");
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.Assistant.Answers.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task The_job_never_writes_over_a_persons_text_or_a_removed_one()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill)];
            }

            // A moderator's own text on XVP-0533; an AI summary on XVP-0618 that a moderator then removes.
            using (var written = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(AppealSteps.SecondBill),
                new ModeratorDescriptionRequest { Description = AppealSteps.Description, Statement = "Bandymas." }))
            {
                written.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }

            Summaries.Texts[AppealSteps.TaxBill] = null;
            (await RunAsync(Summaries)).Made.ShouldBe(1);
            (await moderator.Browser.RecordAsync(AppealSteps.ThirdBill)).DescriptionSource.ShouldBe("ai");
            using (var removed = await moderator.Browser.PostAsync(AppealRoutes.RemoveDescriptionOf(AppealSteps.ThirdBill), new StatementRequest { Statement = "Santrauka klaidinga." }))
            {
                removed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await removed.Content.ReadAsStringAsync());
            }

            // A week later, with every text readable, the job writes neither.
            Summaries.Texts[AppealSteps.TaxBill] = [FakeBillTexts.Note(AppealSteps.TaxBill)];
            await AgeAttemptsAsync(8);
            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).ShouldBe(new SummaryRun("done", 1, 1));
            Summaries.Assistant.Asked.Skip(asked).Select(a => a.BillNumber).ShouldBe([AppealSteps.TaxBill]);
            var second = await moderator.Browser.RecordAsync(AppealSteps.SecondBill);
            (second.Description, second.DescriptionSource).ShouldBe((AppealSteps.Description, "moderator"));
            var third = await moderator.Browser.RecordAsync(AppealSteps.ThirdBill);
            (third.Description, third.DescriptionSource).ShouldBe(("", (string?)null));
        }
        finally
        {
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13 (owner, 2026-11-25): a description an AI agent wrote in a moderator's session is "ai" like a summary, but
    /// a person's revision stands behind it, so the job never writes over it.
    /// </summary>
    [Fact]
    public async Task The_job_never_writes_over_a_description_an_AI_agent_wrote_in_a_moderators_session()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        const string Agents = "Projektas leidžia savivaldybėms nustatyti vietinių rinkliavų dydį (agento tekstas).";
        try
        {
            using (var written = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(AppealSteps.SecondBill),
                new ModeratorDescriptionRequest { Description = Agents, Statement = "Parengta pagal aiškinamąjį raštą.", WrittenByAi = true }))
            {
                written.StatusCode.ShouldBe(HttpStatusCode.NoContent, await written.Content.ReadAsStringAsync());
            }

            (await moderator.Browser.RecordAsync(AppealSteps.SecondBill)).DescriptionSource.ShouldBe("ai");
            Summaries.Texts[AppealSteps.SecondBill] = [FakeBillTexts.Note(AppealSteps.SecondBill)];
            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).Made.ShouldBe(0);
            await AgeAttemptsAsync(8);
            (await RunAsync(Summaries)).Made.ShouldBe(0, "not a week later either");
            Summaries.Assistant.Asked.Skip(asked).ShouldNotContain(a => a.BillNumber == AppealSteps.SecondBill);

            var after = await moderator.Browser.RecordAsync(AppealSteps.SecondBill);
            (after.Description, after.DescriptionSource, after.DescriptionUrl).ShouldBe((Agents, "ai", (string?)null));
        }
        finally
        {
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 6.8, 8.13: writes to one bill's record are serialised. While a moderator's description is being saved on a
    /// record that exists, the job waits for it and then leaves the person's text alone, instead of writing over it.
    /// </summary>
    [Fact]
    public async Task The_job_waits_for_a_moderators_description_being_saved_and_does_not_write_over_it()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        const string Persons = "Moderatoriaus aprašymas, saugomas tuo pačiu metu kaip santrauka.";
        try
        {
            Summaries.Texts[AppealSteps.TaxBill] = null;
            Summaries.Texts[AppealSteps.SecondBill] = null;
            Summaries.Texts[AppealSteps.ThirdBill] = [FakeBillTexts.Note(AppealSteps.ThirdBill)];
            var record = await moderator.Browser.RecordIdAsync(AppealSteps.ThirdBill);

            // The moderator's save, as the service does it: under the bill's lock, not yet committed.
            await using var connection = new Npgsql.NpgsqlConnection(Database.AdminConnectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            async Task RunSqlAsync(string sql)
            {
#pragma warning disable CA2100 // Fixed SQL of the test.
                await using var command = new Npgsql.NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
                command.Parameters.AddWithValue("a", record);
                command.Parameters.AddWithValue("t", Persons);
                command.Parameters.AddWithValue("k", "lt2.appeal-bill:" + AppealSteps.ThirdBill);
                await command.ExecuteNonQueryAsync();
            }

            await RunSqlAsync("SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))");
            await RunSqlAsync("UPDATE appeals.bill_record SET description = @t, description_source = 'moderator', description_at = now() WHERE id = @a");
            await RunSqlAsync(
                "INSERT INTO appeals.revision (id, entity_kind, entity_id, field, old_value, new_value, changed_by_user_id, changed_at) VALUES (gen_random_uuid(), 'record', @a, 'description', NULL, @t, gen_random_uuid(), now())");

            var run = RunAsync(Summaries);

            // A request waiting for this bill's lock, not any lock in the cluster.
            Task<long> WaitingAsync() => Database.ScalarAsync<long>(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = hashtextextended(@k, 0)",
                ("k", "lt2.appeal-bill:" + AppealSteps.ThirdBill));
            for (var waited = 0; waited < 100 && await WaitingAsync() == 0; waited++)
            {
                await Task.Delay(100);
            }

            (await WaitingAsync()).ShouldBeGreaterThan(0, "the job waits for the moderator's save");
            await transaction.CommitAsync();
            (await run).Made.ShouldBe(0);

            var after = await moderator.Browser.RecordAsync(AppealSteps.ThirdBill);
            (after.Description, after.DescriptionSource).ShouldBe((Persons, "moderator"));
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", AppealSteps.ThirdBill))).ShouldBe("overtaken");
        }
        finally
        {
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13, "What is sent": when only the comparison version fits, the answer names it, and the description still has the address of
    /// the bill's version it was made from.
    /// </summary>
    [Fact]
    public async Task An_answer_from_the_comparison_version_alone_has_the_bill_s_address()
    {
        var bill = AppealSteps.ThirdBill;
        await FreshAsync();
        using var visitor = Summaries.NewBrowser();
        try
        {
            Summaries.Texts[bill] =
            [
                FakeBillTexts.Note(bill) with { Text = new string('a', 105_000) },
                FakeBillTexts.Text(bill) with { Text = new string('b', 85_000) },
            ];
            Summaries.TextSource.Comparisons[bill] = FakeBillTexts.Comparison(bill) with { Text = new string('l', 150_000) };
            Summaries.Assistant.Answers[bill] = "Iš pateikto teksto neaišku, ką projektas keičia.";
            Summaries.Assistant.AnswersWithComparison[bill] = SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + SummaryAssistant.Tail(bill, source: 1);
            var address = await Summaries.TextSource.AddressAsync(bill);

            (await RunAsync(Summaries)).Made.ShouldBe(1);

            Summaries.Assistant.Asked.Last(a => a.BillNumber == bill).Documents.ShouldHaveSingleItem().Kind.ShouldBe(BillDocumentKinds.Comparison);
            Summaries.TextSource.ComparedFor.Last().ShouldBe((bill, address), "the comparison version of the version read");
            (await visitor.RecordAsync(bill)).DescriptionUrl.ShouldBe(address);
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13, 8.13.3: a version of the bill that comes during a try was not read, whatever the try ended in: a description (also one that
    /// rests on the explanatory note, whose address tells no version), "not enough", an unusable answer, or no text at all. Nothing is stored
    /// and the wait of the old version's outcome does not hold for the new one: the next run reads the bill as it is now. So it is with the
    /// first address the Seimas data gives, which replaces none.
    /// </summary>
    [Theory]
    [InlineData("made", false)]
    [InlineData("insufficient", false)]
    [InlineData("failed", false)]
    [InlineData("unavailable", false)]
    [InlineData("made", true)]
    public async Task A_version_that_comes_during_a_try_is_read_on_the_next_run(string otherwise, bool first)
    {
        const string Second = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989112";
        var bill = AppealSteps.ThirdBill;
        await FreshAsync();
        var before = await Database.ScalarAsync<string>("SELECT e_seimas_url FROM parliament.bill WHERE number = @b", ("b", bill)) ?? "";
        using var visitor = Summaries.NewBrowser();
        try
        {
            if (otherwise != "unavailable")
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
            }

            if (otherwise is "insufficient" or "failed")
            {
                Summaries.Assistant.Answers[bill] = otherwise == "failed" ? "Be pavadinimo." : "Iš pateikto teksto neaišku, ką projektas keičia.";
            }

            // While the texts are read when the provider is never asked, or when the bill has no address yet.
            var during = otherwise == "unavailable" || first ? Summaries.TextSource.WhileReading : Summaries.Assistant.WhileAnswering;
            during[bill] = () => Database.ExecuteAsync(
                "UPDATE parliament.bill SET e_seimas_url = @u, version_changed_at = CASE WHEN @first THEN NULL ELSE clock_timestamp() END WHERE number = @b",
                ("u", Second), ("first", first), ("b", bill));
            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).Made.ShouldBe(0);
            (await visitor.RecordAsync(bill)).Description.ShouldBeEmpty();
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", bill))).ShouldBe("overtaken");

            // The next run tries again at once: with no version coming meanwhile it ends as it does, with the usual wait.
            (await RunAsync(Summaries)).Made.ShouldBe(otherwise == "made" ? 1 : 0);
            (Summaries.Assistant.Asked.Count - asked).ShouldBe(otherwise == "unavailable" ? 0 : 2);
            (await visitor.RecordAsync(bill)).DescriptionFromNote.ShouldBe(otherwise == "made");
            (await Database.ScalarAsync<string>("SELECT outcome FROM appeals.summary_attempt WHERE bill_number = @b", ("b", bill))).ShouldBe(otherwise);
            (await Database.ScalarAsync<int>("SELECT round(extract(epoch FROM retry_after - tried_at) / 86400)::int FROM appeals.summary_attempt WHERE bill_number = @b", ("b", bill)))
                .ShouldBe(otherwise == "failed" ? 1 : 7);
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u, version_changed_at = NULL WHERE number = @b", ("u", before), ("b", bill));
            Summaries.Assistant.WhileAnswering.Clear();
            Summaries.TextSource.WhileReading.Clear();
            Summaries.Assistant.Answers.Clear();
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task A_reported_summary_reaches_the_queue_and_is_confirmed_corrected_or_removed()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        var (member, _) = await Summaries.MemberAsync("Rūta Mockutė");
        using var _m = member;
        try
        {
            foreach (var bill in Bills)
            {
                Summaries.Texts[bill] = [FakeBillTexts.Note(bill)];
            }

            (await RunAsync(Summaries)).Made.ShouldBe(3);
            var records = new Dictionary<string, Guid>();
            foreach (var bill in Bills)
            {
                records[bill] = (await member.RecordAsync(bill)).Id!.Value;
            }

            // A member reports an error in the description; an argument cannot be reported as inaccurate.
            using (var reported = await member.PostAsync(AppealRoutes.Reports,
                new ReportRequest { TargetKind = "record", TargetId = records[AppealSteps.SecondBill], Ground = "inaccurate", Text = "Rinkliavų dydį nustato ne savivaldybės." }))
            {
                reported.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reported.Content.ReadAsStringAsync());
            }

            using (var wrongGround = await member.PostAsync(AppealRoutes.Reports,
                new ReportRequest { TargetKind = "reason", TargetId = Guid.NewGuid(), Ground = "inaccurate" }))
            {
                wrongGround.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            var queue = await moderator.Browser.GetJsonAsync<ModerationQueueResponse>(AppealRoutes.ModerationQueue);
            var item = queue.Records.Single(a => a.Id == records[AppealSteps.SecondBill]);
            (item.Description, item.DescriptionSource).ShouldBe((SummaryAssistant.Summary(AppealSteps.SecondBill), "ai"));
            item.Reports.ShouldHaveSingleItem().Ground.ShouldBe("inaccurate");

            // Only a moderator acts; a member is refused.
            using (var byMember = await member.PostAsync(AppealRoutes.ConfirmDescriptionOf(AppealSteps.SecondBill), new ModerationRequest()))
            {
                byMember.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            // Confirm: the text stays, the label becomes "Sukurta DI · taisė žmonės", the report closes, audited.
            using (var confirmed = await moderator.Browser.PostAsync(AppealRoutes.ConfirmDescriptionOf(AppealSteps.SecondBill), new ModerationRequest()))
            {
                confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await confirmed.Content.ReadAsStringAsync());
            }

            var confirmedNow = await member.RecordAsync(AppealSteps.SecondBill);
            (confirmedNow.Description, confirmedNow.DescriptionSource).ShouldBe((SummaryAssistant.Summary(AppealSteps.SecondBill), "ai-draft"));
            confirmedNow.DescriptionUrl.ShouldBe(FakeBillTexts.Note(AppealSteps.SecondBill).Address, "still the text it was made from");
            (await moderator.Browser.GetJsonAsync<ModerationQueueResponse>(AppealRoutes.ModerationQueue)).Records.ShouldNotContain(a => a.Id == records[AppealSteps.SecondBill]);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'moderation.record.confirm' AND target = @t", ("t", "record:" + records[AppealSteps.SecondBill]))).ShouldBe(1);
            using (var again = await moderator.Browser.PostAsync(AppealRoutes.ConfirmDescriptionOf(AppealSteps.SecondBill), new ModerationRequest()))
            {
                await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "moderation.wrong-state");
            }

            // Correct: a moderator's correction of an AI summary is "Sukurta DI · taisė žmonės" too. The form starts from the
            // address the job stored, so leaving the field alone keeps it (decided by the owner on 2026-11-14).
            var prefilled = (await moderator.Browser.ModerationBillAsync(AppealSteps.ThirdBill)).DescriptionUrl;
            prefilled.ShouldBe(FakeBillTexts.Note(AppealSteps.ThirdBill).Address);
            using (var corrected = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(AppealSteps.ThirdBill),
                new ModeratorDescriptionRequest { Description = "Projektas keičia atliekų tvarkymo rinkliavos nustatymą.", Statement = "Pataisyta pagal aiškinamąjį raštą.", DescriptionUrl = prefilled }))
            {
                corrected.StatusCode.ShouldBe(HttpStatusCode.NoContent, await corrected.Content.ReadAsStringAsync());
            }

            var correctedNow = await member.RecordAsync(AppealSteps.ThirdBill);
            correctedNow.DescriptionSource.ShouldBe("ai-draft");
            correctedNow.DescriptionUrl.ShouldBe(FakeBillTexts.Note(AppealSteps.ThirdBill).Address, "kept by leaving the field as it was filled");
            correctedNow.DescriptionFromNote.ShouldBeTrue("still the explanatory note");

            // Remove: a statement is required; the bill then says it has none and the history shows the removal.
            using (var noStatement = await moderator.Browser.PostAsync(AppealRoutes.RemoveDescriptionOf(AppealSteps.TaxBill), new StatementRequest()))
            {
                noStatement.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            using (var removed = await moderator.Browser.PostAsync(AppealRoutes.RemoveDescriptionOf(AppealSteps.TaxBill), new StatementRequest { Statement = "Santrauka klaidinga." }))
            {
                removed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await removed.Content.ReadAsStringAsync());
            }

            var removedNow = await member.RecordAsync(AppealSteps.TaxBill);
            (removedNow.Description, removedNow.DescriptionSource, removedNow.DescriptionUrl, removedNow.DescriptionAt).ShouldBe(("", (string?)null, (string?)null, (DateTimeOffset?)null));
            var history = await member.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(AppealSteps.TaxBill));
            (history[^1].OldText, history[^1].NewText).ShouldBe((SummaryAssistant.Summary(AppealSteps.TaxBill), (string?)null));
            WebUtility.HtmlDecode(await member.Client.GetStringAsync($"/seimas/{AppealSteps.TaxBill}/istorija")).ShouldContain("aprašymas pašalintas");
            using (var nothingLeft = await moderator.Browser.PostAsync(AppealRoutes.RemoveDescriptionOf(AppealSteps.TaxBill), new StatementRequest { Statement = "Dar kartą." }))
            {
                await nothingLeft.ShouldBeProblemAsync(HttpStatusCode.Conflict, "moderation.wrong-state");
            }

            using (var unknown = await moderator.Browser.PostAsync(AppealRoutes.RemoveDescriptionOf("XVP-9999"), new StatementRequest { Statement = "Bandymas." }))
            {
                unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            }
        }
        finally
        {
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task A_visitor_and_a_member_see_the_label_the_source_and_the_report_control_and_nothing_of_the_moderators()
    {
        await FreshAsync();
        try
        {
            Summaries.Texts[AppealSteps.SecondBill] = [FakeBillTexts.Note(AppealSteps.SecondBill)];
            (await RunAsync(Summaries)).Made.ShouldBe(1);

            using var visitor = Summaries.NewBrowser();
            var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + AppealSteps.SecondBill));
            page.ShouldContain(SummaryAssistant.Summary(AppealSteps.SecondBill));
            page.ShouldContain("Sukurta dirbtinio intelekto (DI) · žmonių neperžiūrėta");
            page.ShouldContain($"href=\"{FakeBillTexts.Note(AppealSteps.SecondBill).Address}\"");
            page.ShouldContain("id=\"description-made\"");
            page.ShouldContain("Pranešti apie klaidą");
            page.ShouldNotContain("id=\"moderate-");
            page.ShouldNotContain("Patvirtinti aprašymą");

            var (member, _) = await Summaries.MemberAsync("Giedrė Slapta");
            using var _m = member;
            var mine = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/seimas/" + AppealSteps.SecondBill));
            mine.ShouldContain("Sukurta dirbtinio intelekto (DI) · žmonių neperžiūrėta");
            mine.ShouldContain("id=\"report-appeal\"");
            mine.ShouldNotContain("id=\"moderate-");
            mine.ShouldNotContain("Patvirtinti aprašymą");
            mine.ShouldNotContain("Pašalinti aprašymą");
            (await member.Client.GetAsync(AppealRoutes.ModerationBillOf(AppealSteps.SecondBill))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await visitor.Client.GetAsync(AppealRoutes.ModerationBillOf(AppealSteps.SecondBill))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using (var byVisitor = await visitor.PostAsync(AppealRoutes.RemoveDescriptionOf(AppealSteps.SecondBill), new StatementRequest { Statement = "Bandymas." }))
            {
                byVisitor.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }
        }
        finally
        {
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13: the reader gives the explanatory note and the bill's text; the answer names the one the summary rests on,
    /// whose address is stored when it is an lrs.lt address, and its statement is the history's entry's.
    /// </summary>
    [Fact]
    public async Task The_job_stores_the_address_of_the_document_the_answer_names_and_its_statement_in_the_history()
    {
        await FreshAsync();
        try
        {
            var bill = AppealSteps.SecondBill;
            Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
            Summaries.Assistant.Answers[bill] = SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + SummaryAssistant.Tail(bill, source: 2);

            // A document read from outside lrs.lt gives no address, never a foreign one.
            var foreign = AppealSteps.ThirdBill;
            Summaries.Texts[foreign] = [new BillDocument(BillDocumentKinds.BillText, $"Projekto tekstas ({foreign}). Rinkliavos dydį nustato savivaldybė.", "https://pavyzdys.test/projektas")];

            var asked = Summaries.Assistant.Asked.Count;
            (await RunAsync(Summaries)).Made.ShouldBe(2);
            var sent = Summaries.Assistant.Asked.Skip(asked).Single(a => a.BillNumber == bill);
            sent.Documents.ShouldBe([FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)], "both documents, the explanatory note first, whole");
            sent.Purpose.ShouldBe(DraftPurpose.Summary);

            using var visitor = Summaries.NewBrowser();
            var made = await visitor.RecordAsync(bill);
            (made.Description, made.DescriptionSource).ShouldBe((SummaryAssistant.Summary(bill), "ai"));
            made.DescriptionUrl.ShouldBe(FakeBillTexts.Text(bill).Address, "the address of document 2, the one the answer named");
            made.DescriptionFromNote.ShouldBeFalse("a note was read too, but the description was not made from it");
            (await SourceLinksAsync(visitor, bill)).ShouldBe([(FakeBillTexts.Text(bill).Address!, "Ankstesnė projekto redakcija"), (await ESeimasAsync(visitor, bill), "Projekto tekstas")]);
            var first = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(bill))).ShouldHaveSingleItem();
            (first.TextChanged, first.UrlChanged, first.OldUrl, first.NewUrl, first.Confirmed, first.Statement)
                .ShouldBe((true, true, (string?)null, FakeBillTexts.Text(bill).Address, false, SummaryAssistant.Statement(bill)));
            var page = System.Text.RegularExpressions.Regex.Replace(WebUtility.HtmlDecode(await visitor.Client.GetStringAsync($"/seimas/{bill}/istorija")), @"\s+", " ");
            page.ShouldContain("<span class=\"label\">Paaiškinimas</span>");
            page.ShouldContain($"<p>Perskaitytas aiškinamasis raštas ({bill}). Praleista:</p>");
            page.ShouldContain($"<span>nenurodytas</span> → <a href=\"{FakeBillTexts.Text(bill).Address}\"");

            var other = await visitor.RecordAsync(foreign);
            (other.DescriptionSource, other.DescriptionUrl).ShouldBe(("ai", (string?)null));
            var otherEntry = (await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(foreign))).ShouldHaveSingleItem();
            (otherEntry.UrlChanged, otherEntry.Statement).ShouldBe((false, SummaryAssistant.Statement(foreign)));
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.Assistant.Answers.Clear();
            await FreshAsync();
        }
    }

    /// <summary>
    /// Design 8.13 (owner, 2026-12-30): the links beside a description are named by what they open. The job's and a moderator's draft's
    /// explanatory note is known by the address it was read at; an address of the same form nobody read stays "Oficialus tekstas".
    /// </summary>
    [Fact]
    public async Task A_description_made_from_the_explanatory_note_links_to_it_by_its_name()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.ActiveAsync(Summaries, Database, "moderator");
        using var visitor = Summaries.NewBrowser();
        try
        {
            var bill = AppealSteps.SecondBill;
            Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
            (await RunAsync(Summaries)).Made.ShouldBe(1);
            (await visitor.RecordAsync(bill)).DescriptionFromNote.ShouldBeTrue();
            (await SourceLinksAsync(visitor, bill)).ShouldBe([(FakeBillTexts.Note(bill).Address!, "Aiškinamasis raštas"), (await ESeimasAsync(visitor, bill), "Projekto tekstas")]);

            // A later draft reads the note of another version; the description, corrected, still rests on the first one.
            const string Other = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/bandymas-kitas-rastas";
            Summaries.Texts[bill] = [FakeBillTexts.Note(bill) with { Address = Other }, FakeBillTexts.Text(bill)];
            using (var again = await moderator.Browser.PostAsync(AppealRoutes.DescriptionDraftOf(bill), new DescriptionDraftRequest { SourceText = "" }))
            {
                (await again.ReadAsync<DescriptionDraftResponse>()).DescriptionUrl.ShouldBe(Other);
            }

            await WriteAsync(bill, FakeBillTexts.Note(bill).Address!);
            (await SourceLinksAsync(visitor, bill))[0].ShouldBe((FakeBillTexts.Note(bill).Address!, "Aiškinamasis raštas"));

            // A bill without a record: the draft reads the note, the description saved with its address is known to be made from it.
            var drafted = AppealSteps.ThirdBill;
            Summaries.Texts[drafted] = [FakeBillTexts.Note(drafted), FakeBillTexts.Text(drafted)];
            using var draft = await moderator.Browser.PostAsync(AppealRoutes.DescriptionDraftOf(drafted), new DescriptionDraftRequest { SourceText = "" });
            var address = (await draft.ReadAsync<DescriptionDraftResponse>()).DescriptionUrl.ShouldNotBeNull();
            await WriteAsync(drafted, address);
            (await SourceLinksAsync(visitor, drafted))[0].ShouldBe((address, "Aiškinamasis raštas"));

            // Another document of the same form, which may be a committee's conclusion.
            const string Conclusion = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/bandymas-isvada";
            await WriteAsync(drafted, Conclusion);
            (await SourceLinksAsync(visitor, drafted))[0].ShouldBe((Conclusion, "Oficialus tekstas, iš kurio parengta"));
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.Assistant.Answers.Clear();
            await FreshAsync();
        }

        async Task WriteAsync(string bill, string address)
        {
            using var written = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(bill),
                new ModeratorDescriptionRequest { Description = "Projektas keičia rinkliavos nustatymą.", Statement = "Bandymas.", DescriptionUrl = address });
            written.StatusCode.ShouldBe(HttpStatusCode.NoContent, await written.Content.ReadAsStringAsync());
        }
    }

    /// <summary>The Seimas's links in the small line beside the description, in order: address and name.</summary>
    private static async Task<List<(string Address, string Name)>> SourceLinksAsync(TestBrowser visitor, string bill)
    {
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + bill));
        var start = page.IndexOf("id=\"description-source\"", StringComparison.Ordinal);
        var line = page[start..page.IndexOf("</p>", start, StringComparison.Ordinal)];
        return System.Text.RegularExpressions.Regex.Matches(line, "<a href=\"(https:[^\"]+)\"[^>]*>([^<]+)</a>").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
    }

    private static async Task<string> ESeimasAsync(TestBrowser visitor, string bill) =>
        (await visitor.GetJsonAsync<Lt2.Api.Contracts.Parliament.BillResponse>(ParliamentRoutes.BillByNumber(bill))).ESeimasUrl.ShouldNotBeNull();

    /// <summary>
    /// Design 8.11.4, 8.13: where a reader exists, a moderator may ask for a draft with the source empty; the bill's documents
    /// as read are sent and the draft gives the address of the one it rests on (an lrs.lt one only). Pasted text has none;
    /// nothing readable is refused at the source field.
    /// </summary>
    [Fact]
    public async Task A_moderators_draft_from_the_documents_as_read_gives_the_address_of_the_one_it_rests_on()
    {
        await FreshAsync();
        using var moderator = await StaffMembers.ActiveAsync(Summaries, Database, "moderator");
        var browser = moderator.Browser;
        var bill = AppealSteps.ThirdBill;
        var route = AppealRoutes.DescriptionDraftOf(bill);
        async Task<DescriptionDraftResponse> DraftAsync(string source)
        {
            using var drafted = await browser.PostAsync(route, new DescriptionDraftRequest { SourceText = source });
            drafted.StatusCode.ShouldBe(HttpStatusCode.OK, await drafted.Content.ReadAsStringAsync());
            return await drafted.ReadAsync<DescriptionDraftResponse>();
        }

        try
        {
            (await browser.GetJsonAsync<AiStatusResponse>(AppealRoutes.Ai)).ShouldBe(new AiStatusResponse(true, ReadsOfficialTexts: true));
            Summaries.Texts[bill] = [FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)];
            Summaries.Assistant.Answers[bill] = SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + SummaryAssistant.Tail(bill, source: 2);

            var asked = Summaries.Assistant.Asked.Count;
            (await DraftAsync("")).ShouldBe(new DescriptionDraftResponse(
                SummaryAssistant.Summary(bill), SummaryAssistant.Title(bill), SummaryAssistant.Statement(bill), FakeBillTexts.Text(bill).Address));
            var sent = Summaries.Assistant.Asked.Skip(asked).ShouldHaveSingleItem();
            (sent.BillNumber, sent.Purpose).ShouldBe((bill, DraftPurpose.ModeratorDraft));
            sent.Documents.ShouldBe([FakeBillTexts.Note(bill), FakeBillTexts.Text(bill)]);

            Summaries.Assistant.Answers[bill] = SummaryAssistant.Title(bill) + "\n\n" + SummaryAssistant.Summary(bill) + SummaryAssistant.Tail(bill, source: 1);
            (await DraftAsync("  ")).DescriptionUrl.ShouldBe(FakeBillTexts.Note(bill).Address, "document 1 is the explanatory note");

            // Not enough: once more with the comparison version; never for a text the moderator pasted.
            const string NotEnough = "Iš pateikto teksto neaišku, ką projektas keičia.";
            Summaries.TextSource.Comparisons[bill] = FakeBillTexts.Comparison(bill);
            (Summaries.Assistant.AnswersWithComparison[bill], Summaries.Assistant.Answers[bill]) = (Summaries.Assistant.Answers[bill], NotEnough);
            (await DraftAsync("")).Draft.ShouldBe(SummaryAssistant.Summary(bill));
            Summaries.Assistant.Asked.Last().Documents.ShouldBe([FakeBillTexts.Note(bill), FakeBillTexts.Text(bill), FakeBillTexts.Comparison(bill)]);
            (await DraftAsync("Aiškinamasis raštas.")).Draft.ShouldBe(NotEnough);
            Summaries.Assistant.Answers[bill] = Summaries.Assistant.AnswersWithComparison[bill];

            // Pasted text is one document whose address nobody knows, even where a reader exists.
            const string Pasted = "Aiškinamasis raštas. Projektu siūloma leisti savivaldybėms nustatyti rinkliavų dydį.";
            var pasted = await DraftAsync(Pasted);
            (pasted.Statement, pasted.DescriptionUrl).ShouldBe((SummaryAssistant.Statement(bill), (string?)null));
            Summaries.Assistant.Asked.Last().Documents.ShouldBe([new BillDocument(BillDocumentKinds.Pasted, Pasted, null)]);

            // A document read from outside lrs.lt gives no address.
            Summaries.Texts[bill] = [new BillDocument(BillDocumentKinds.BillText, "Projekto tekstas.", "https://pavyzdys.test/projektas")];
            (await DraftAsync("")).DescriptionUrl.ShouldBeNull();

            // Nothing readable: refused at the source field, and the provider is not asked.
            var before = Summaries.Assistant.Asked.Count;
            foreach (var none in new IReadOnlyList<BillDocument>?[] { null, [], [new BillDocument(BillDocumentKinds.ExplanatoryNote, "  ", "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pavyzdys")] })
            {
                Summaries.Texts[bill] = none;
                using var refused = await browser.PostAsync(route, new DescriptionDraftRequest { SourceText = "" });
                await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "draft.source-unavailable");
                (await refused.ProblemAsync()).GetProperty("errors").TryGetProperty("sourceText", out _).ShouldBeTrue("the refusal names the field");
            }

            Summaries.Assistant.Asked.Count.ShouldBe(before);
        }
        finally
        {
            Summaries.Texts.Clear();
            Summaries.TextSource.Comparisons.Clear();
            Summaries.Assistant.AnswersWithComparison.Clear();
            Summaries.Assistant.Answers.Clear();
            await FreshAsync();
        }
    }

    [Fact]
    public async Task Summaries_to_MPs_and_their_public_copies_carry_the_readable_title_and_no_description()
    {
        await FreshAsync();
        using var admin = await StaffMembers.SharedAsync(Summaries, Database, "administrator");
        using var moderator = await StaffMembers.SharedAsync(Summaries, Database, "moderator");
        await admin.Browser.SetSettingAsync("Digest:ThresholdMinimum", 1);
        var monday = ReasonsToComeSteps.MondayInWeeks(11);
        try
        {
            Summaries.Texts[AppealSteps.ThirdBill] = [FakeBillTexts.Note(AppealSteps.ThirdBill)];
            (await RunAsync(Summaries)).Made.ShouldBe(1);
            var record = (await moderator.Browser.RecordAsync(AppealSteps.ThirdBill)).Id!.Value;
            using (var set = await moderator.Browser.SendAsync(HttpMethod.Put, AppealRoutes.With(AppealRoutes.RecordThreshold, record), new ModeratorThresholdRequest { Threshold = 1, Statement = "Bandymas." }))
            {
                set.StatusCode.ShouldBe(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync());
            }

            var (member, _) = await Summaries.MemberAsync("Giedrė Slapta");
            using var _m = member;
            (await member.TakeSideAsync(AppealSteps.ThirdBill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await PlanAsync(AppealSteps.ThirdBill, monday.AddDays(2));

            IReadOnlyList<DigestRunInfo> made;
            await using (var scope = Summaries.Services.CreateAsyncScope())
            {
                var local = monday.ToDateTime(new TimeOnly(7, 15));
                made = await scope.ServiceProvider.GetRequiredService<IDigests>().RunDueAsync(new DateTimeOffset(local, Vilnius.GetUtcOffset(local)), CancellationToken.None);
            }

            var weekly = made.Single(r => r.Kind == "weekly");
            weekly.Items.ShouldContain(i => i.BillNumber == AppealSteps.ThirdBill, "the bill is in the summary");

            // Neither the frozen snapshot, nor the public copy (API and page), nor what an MP would read holds the description.
            const string Marker = "santraukos bandymas";
            (await Database.ScalarAsync<long>("SELECT count(*) FROM notify.digest_item d WHERE row_to_json(d)::text ILIKE @m", ("m", "%" + Marker + "%"))).ShouldBe(0);
            using var stranger = Summaries.NewBrowser();
            using (var api = await stranger.Client.GetAsync(DigestRoutes.DigestOn(monday)))
            {
                (await api.Content.ReadAsStringAsync()).ShouldNotContain(Marker, Case.Insensitive);
            }

            var date = monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var html = WebUtility.HtmlDecode(await stranger.Client.GetStringAsync("/suvestines/" + date));
            html.ShouldContain(AppealSteps.ThirdBill);
            html.ShouldNotContain(Marker, Case.Insensitive);

            // Design 8.4, 8.13.1 (owner, 2026-12-30): the readable title leads, an AI one included, with the official one under it.
            var item = weekly.Items.Single(i => i.BillNumber == AppealSteps.ThirdBill);
            item.PlainTitle.ShouldBe(SummaryAssistant.Title(AppealSteps.ThirdBill));
            item.BillTitle.ShouldNotBe(item.PlainTitle);
            html.ShouldContain($"<h3><a href=\"/seimas/{AppealSteps.ThirdBill}\">{item.PlainTitle}</a></h3>");
            html.ShouldContain($"<p class=\"fine\">Oficialus pavadinimas: {item.BillTitle}</p>");
            var screen = await moderator.Browser.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation);
            var shown = System.Text.Json.JsonSerializer.Serialize(screen.Runs.Single(r => r.Id == weekly.Id));
            shown.ShouldContain(AppealSteps.ThirdBill);
            shown.ShouldNotContain(Marker, Case.Insensitive);
            screen.Runs.Single(r => r.Id == weekly.Id).Items.Single(i => i.BillNumber == AppealSteps.ThirdBill).PlainTitle.ShouldBe(item.PlainTitle);

            // While a report about the description is open, a summary has the official title alone; one that went keeps what it said.
            using (var reported = await member.PostAsync(AppealRoutes.Reports, new ReportRequest { TargetKind = "record", TargetId = record, Ground = "inaccurate", Text = "Netikslu." }))
            {
                reported.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reported.Content.ReadAsStringAsync());
            }

            await using var later = Summaries.Services.CreateAsyncScope();
            (await later.ServiceProvider.GetRequiredService<IDigestSource>().CandidateAsync(record, TestContext.Current.CancellationToken))!.PlainTitle.ShouldBeNull();
            (await stranger.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items)
                .Single(i => i.BillNumber == AppealSteps.ThirdBill).PlainTitle.ShouldBe(item.PlainTitle);
        }
        finally
        {
            await admin.Browser.ResetSettingAsync("Digest:ThresholdMinimum");
            Summaries.Texts.Clear();
            await FreshAsync();
        }
    }
}
