using System.Net;
using System.Net.Http.Json;
using System.Text;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Audit;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram": the worker reads a debate's sitting stenogram from e-seimas (a stand-in
/// handler here: nothing calls e-seimas), finds the item's part by its bill and stage, asks the AI provider (a stand-in) and
/// saves the summaries by the system, never over summaries someone saved; an item it cannot find waits. XVP-0412's vote
/// 99100002 of the synthetic sitting 99001001, moved into the last 30 days for the test and put back after.
/// </summary>
public sealed class DebateSummaryReadingTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const long Vote = 99100002;
    private const long Item = 99010002;
    private const long Sitting = 99001001;
    private const string StenogramId = "00000000dddd11f1dddd000000009501";
    private const string Portal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + StenogramId;

    private const string OtherStenogramId = "00000000dddd11f1dddd000000009502";
    private const string OtherPortal = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + OtherStenogramId;
    private const string BillTitle = "Gyventojų pajamų mokesčio įstatymo pataisa Nr. XVP-0412 ( pateikimas, svarstymas ir priėmimas )";
    private const string WithoutTheBill =
        "<html><body><p>STENOGRAMA</p><p>15.00 val.</p><p>Kitas projektas Nr. XVP-9999 ( pateikimas )</p><p>X. Y. Kalba.</p></body></html>";

    private readonly Stenogram _stenogram = new();
    private readonly DebateAssistant _assistant = new();
    private DateTime _startsAt;
    private string? _stenogramUrl;

    public async ValueTask InitializeAsync()
    {
        _startsAt = await Database.ScalarAsync<DateTime>("SELECT starts_at FROM parliament.sitting WHERE id = @s", ("s", Sitting));
        _stenogramUrl = await Database.ScalarAsync<string?>("SELECT stenogram_url FROM parliament.sitting WHERE id = @s", ("s", Sitting));
        await ForgetAsync();
        await Database.ExecuteAsync(
            "UPDATE parliament.sitting SET starts_at = now() - interval '2 days', stenogram_url = @u WHERE id = @s", ("u", Portal), ("s", Sitting));
    }

    public async ValueTask DisposeAsync()
    {
        await ForgetAsync();
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = @at WHERE id = @s", ("at", _startsAt), ("s", Sitting));
        await Database.ExecuteAsync("UPDATE parliament.sitting SET stenogram_url = NULL WHERE id = @s", ("s", Sitting));
        if (_stenogramUrl is not null)
        {
            await Database.ExecuteAsync("UPDATE parliament.sitting SET stenogram_url = @u WHERE id = @s", ("u", _stenogramUrl), ("s", Sitting));
        }
    }

    [Fact]
    public async Task The_summaries_are_made_from_the_item_s_part_and_saved_by_the_system()
    {
        var since = await Database.ScalarAsync<DateTime>("SELECT clock_timestamp()");

        var outcome = (await RunAsync()).Single(o => o.VoteId == Vote);

        outcome.Status.ShouldBe(DebateSummaryStatuses.Saved);
        var asked = _assistant.Asked.ShouldHaveSingleItem();
        asked.Speakers.Count.ShouldBe(4);
        asked.Speakers[0].Name.ShouldBe("Laura Žukienė");
        asked.Stenogram.ShouldStartWith("10.30 val.\nGyventojų pajamų mokesčio įstatymo pataisa Nr. XVP-0412");
        asked.Stenogram.ShouldNotContain("Kitas projektas", Case.Sensitive, "only the item's part");
        (await Database.ScalarAsync<string>(
                "SELECT source || ' ' || stenogram_url || ' ' || coalesce(written_by::text, 'system') FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item)))
            .ShouldBe($"ai {Portal} system");
        (await Database.ScalarAsync<string>(
                "SELECT string_agg(speaker_key || '=' || coalesce(motive, '-') || ':' || text || coalesce(' > ' || replied_by || ':' || reply, ''), ' | ' ORDER BY speaker_key) FROM parliament.debate_speaker WHERE agenda_item_id = @i",
                ("i", Item)))
            .ShouldBe("mp:99000001=-:Klausė apie tarifą. > name:Laura Žukienė:Atsakė, kad tarifas nesikeičia. | mp:99000002=for:Motyvuodamas už sakė, kad pataisa reikalinga. | name:Laura Žukienė=-:Pristatė pataisą.");
        (await Database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'debate.summary.written' AND target = @t AND actor_user_id IS NULL AND occurred_at >= @since",
                ("t", "vote:" + Vote), ("since", since)))
            .ShouldBe(1, "audited by the system");

        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it has summaries");
        _assistant.Asked.Count.ShouldBe(1);
    }

    /// <summary>An item moved up from the afternoon's agenda stays listed under the afternoon's sitting, but the morning's stenogram holds it.</summary>
    [Fact]
    public async Task An_item_moved_to_another_sitting_of_the_day_is_found_in_that_sittings_stenogram()
    {
        _stenogram.Others[OtherStenogramId] = _stenogram.Html;
        _stenogram.Html = WithoutTheBill;
        await using var other = await OtherSittingAsync();

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);

        _assistant.Asked.ShouldHaveSingleItem().Stenogram.ShouldStartWith("10.30 val.\nGyventojų pajamų mokesčio įstatymo pataisa Nr. XVP-0412");
        (await Database.ScalarAsync<string>("SELECT stenogram_url FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item)))
            .ShouldBe(OtherPortal, "the page links the stenogram the summaries are from");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE address IN (@u, @o)", ("u", Portal), ("o", OtherPortal))).ShouldBe(0);
    }

    [Fact]
    public async Task An_item_in_its_own_sittings_stenogram_is_not_looked_for_in_the_days_others()
    {
        await using var other = await OtherSittingAsync();

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);

        _stenogram.Asked.ShouldBe(1);
        (await Database.ScalarAsync<string>("SELECT stenogram_url FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(Portal);
    }

    /// <summary>The unread stenogram may be the one that holds the item, so it is not said that the item has no part.</summary>
    [Fact]
    public async Task An_item_waits_when_another_stenogram_of_the_day_cannot_be_read()
    {
        _stenogram.Html = WithoutTheBill;
        await using var other = await OtherSittingAsync();

        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(ReadingProblems.FetchFailed);

        _assistant.Asked.ShouldBeEmpty();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0, "it is tried at the next run");
        (await Database.ScalarAsync<string>("SELECT string_agg(address || ' ' || code, ' ') FROM parliament.reading_problem WHERE address IN (@u, @o)", ("u", Portal), ("o", OtherPortal)))
            .ShouldBe($"{OtherPortal} {ReadingProblems.FetchFailed}");
    }

    /// <summary>
    /// Design 8.29.4: e-seimas may answer with an empty or cut-off document. That says nothing of who spoke, so nothing is settled and
    /// the item is read again at the next run, whether the document is its own sitting's or another's of the day.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("<html><body></body></html>")]
    [InlineData("<html><body><p>STENOGRAMA</p><p>10.30 val.</p><p>Gyventojų pajamų mokesčio įstatymo pataisa Nr. XVP-0412 ( priėmimas )</p></body></html>")]
    [InlineData("<html><body><p>STENOGRAMA</p><p>10.30 val.</p><p>Gyventojų pajamų mokesčio įstatymo pataisa Nr. XVP-0412 ( priėmimas )</p><p>PIRMININKĖ. Kviečiu L. Žuk")]
    public async Task An_item_waits_while_a_stenogram_is_not_whole_and_is_summarised_from_the_whole_one(string incomplete)
    {
        var whole = _stenogram.Html;
        async Task WaitsAsync(string portal)
        {
            var outcome = (await RunAsync()).Single(o => o.VoteId == Vote);
            (outcome.Status, outcome.Problem, outcome.Detail).ShouldBe((DebateSummaryStatuses.Waiting, (string?)ReadingProblems.FetchFailed, (string?)"incomplete"));
            _assistant.Asked.ShouldBeEmpty();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0, "it is tried at the next run");
            (await Database.ScalarAsync<string>("SELECT string_agg(address || ' ' || code || ' ' || detail, ', ') FROM parliament.reading_problem WHERE address = @u", ("u", portal)))
                .ShouldBe($"{portal} fetch-failed incomplete");
        }

        _stenogram.Html = incomplete;
        await WaitsAsync(Portal);
        using (var visitor = NewBrowser())
        {
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimo-duomenys")).ShouldContain("gautas ne visas dokumentas");
        }

        _stenogram.Html = WithoutTheBill;
        _stenogram.Others[OtherStenogramId] = incomplete;
        await using var other = await OtherSittingAsync();
        await WaitsAsync(OtherPortal);

        _stenogram.Others[OtherStenogramId] = whole;
        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);
        (await Database.ScalarAsync<string>("SELECT stenogram_url FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(OtherPortal);
    }

    [Fact]
    public async Task An_item_in_no_stenogram_of_the_day_is_noted_under_its_own_sittings()
    {
        _stenogram.Html = WithoutTheBill;
        _stenogram.Others[OtherStenogramId] = WithoutTheBill;
        await using var other = await OtherSittingAsync();
        await using var dayBefore = await OtherSittingAsync(99001998, "1 day", "00000000dddd11f1dddd000000009503"); // read, it would fail the stand-in

        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(ReadingProblems.NoPart);

        _stenogram.Asked.ShouldBe(2, "the day's two, not the day before's");
        (await Database.ScalarAsync<string>("SELECT string_agg(address || ' ' || code, ' ') FROM parliament.reading_problem WHERE address IN (@u, @o)", ("u", Portal), ("o", OtherPortal)))
            .ShouldBe($"{Portal} {ReadingProblems.NoPart}");
    }

    /// <summary>
    /// Design 8.29.4: a week's agenda approved or a minister's answers have no bill number, so the part is the one the first speech
    /// (10:30:05) began under, in whichever of the day's stenograms it stands.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_item_without_a_bill_number_is_found_by_when_its_first_speech_began(bool inAnotherSitting)
    {
        var billId = await WithoutABillAsync();
        try
        {
            const string earlier = "<html><body><p>STENOGRAMA</p><p>10.05 val.</p><p>Kitas klausimas</p><p>L. ŽUKIENĖ. Kalba apie kitą klausimą.</p></body></html>";
            var html = _stenogram.Html.Replace(BillTitle, "Seimo savaitės posėdžių darbotvarkės tvirtinimas", StringComparison.Ordinal);
            (_stenogram.Html, _stenogram.Others[OtherStenogramId]) = inAnotherSitting ? (earlier, html) : (html, earlier);
            await using var other = await OtherSittingAsync();

            (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);

            var asked = _assistant.Asked.ShouldHaveSingleItem().Stenogram;
            asked.ShouldStartWith("10.30 val.\nSeimo savaitės posėdžių darbotvarkės tvirtinimas");
            asked.ShouldNotContain("10.45 val.");
            (await Database.ScalarAsync<string>("SELECT stenogram_url FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item)))
                .ShouldBe(inAnotherSitting ? OtherPortal : Portal);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE address IN (@u, @o)", ("u", Portal), ("o", OtherPortal))).ShouldBe(0);
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.vote SET bill_id = @b WHERE id = @v", ("b", billId), ("v", Vote));
        }
    }

    /// <summary>The time alone settles nothing: a part nobody listed speaks in, or a bill's, is another item's, so the item has no part.</summary>
    [Theory]
    [InlineData("Seimo savaitės posėdžių darbotvarkės tvirtinimas", false)]
    [InlineData(BillTitle, true)]
    public async Task An_item_without_a_bill_number_is_noted_when_the_part_at_its_time_is_not_its_own(string title, bool spoke)
    {
        var billId = await WithoutABillAsync();
        try
        {
            _stenogram.Html = _stenogram.Html.Replace(BillTitle, title, StringComparison.Ordinal);
            if (!spoke)
            {
                _stenogram.Html = _stenogram.Html.Replace("L. ŽUKIENĖ", "R. MOCKUTĖ", StringComparison.Ordinal).Replace("M. ĄŽUOLAITIS", "A. KITAS", StringComparison.Ordinal);
            }

            (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(ReadingProblems.NoPart);

            _assistant.Asked.ShouldBeEmpty();
            (await Database.ScalarAsync<string>("SELECT outcome FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item)))
                .ShouldBe(DebateAttemptOutcomes.NoPart, "not that nobody spoke");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.vote SET bill_id = @b WHERE id = @v", ("b", billId), ("v", Vote));
        }
    }

    /// <summary>Two items of the same minute with the same speaker, one after the other or in two sittings: nothing says which is the item's, so neither is taken.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_item_without_a_bill_number_is_noted_when_two_parts_at_its_time_could_be_its_own(bool inAnotherSitting)
    {
        var billId = await WithoutABillAsync();
        try
        {
            const string twin = "<p>10.30 val.</p><p>Kitas klausimas</p><p>L. ŽUKIENĖ. Kalba apie kitą klausimą.</p>";
            var html = _stenogram.Html.Replace(BillTitle, "Seimo savaitės posėdžių darbotvarkės tvirtinimas", StringComparison.Ordinal);
            _stenogram.Html = inAnotherSitting ? html : html.Replace("<p>10.30 val.</p>", twin + "<p>10.30 val.</p>", StringComparison.Ordinal);
            _stenogram.Others[OtherStenogramId] = inAnotherSitting ? $"<html><body><p>STENOGRAMA</p>{twin}</body></html>" : WithoutTheBill;
            await using var other = await OtherSittingAsync();

            (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(ReadingProblems.NoPart);

            _assistant.Asked.ShouldBeEmpty();
            (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0);
            (await Database.ScalarAsync<string>("SELECT outcome FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item)))
                .ShouldBe(DebateAttemptOutcomes.NoPart, "tried again, and not that nobody spoke");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.vote SET bill_id = @b WHERE id = @v", ("b", billId), ("v", Vote));
        }
    }

    /// <summary>Design 8.29.1: people who had put their names down and were absent are not shown as having spoken.</summary>
    [Fact]
    public async Task An_item_nobody_listed_spoke_on_has_no_debate_and_is_not_asked_about_or_tried_again()
    {
        const long date = 99100097;
        _stenogram.Html = _stenogram.Html
            .Replace("L. ŽUKIENĖ (Finansų viceministrė). Teikiu įstatymo pataisą.", "PIRMININKĖ. Kviečiu L. Žukienę. Jos nėra.", StringComparison.Ordinal)
            .Replace("Pataisa yra reikalinga.", "Persigalvojau.", StringComparison.Ordinal);
        using var visitor = NewBrowser();
        async Task<VoteResponse> VoteAsync(long id) =>
            (await (await visitor.Client.GetAsync(ParliamentRoutes.VoteById(id))).Content.ReadFromJsonAsync<VoteResponse>()).ShouldNotBeNull();
        await Database.ExecuteAsync(
            "INSERT INTO parliament.vote SELECT (jsonb_populate_record(v, jsonb_build_object('id', @date, 'kind', 'Amendment', 'held_at', v.held_at - interval '1 minute'))).* FROM parliament.vote v WHERE v.id = @v",
            ("date", date), ("v", Vote));
        try
        {
            (await VoteAsync(Vote)).Debate.ShouldNotBeNull("until the stenogram is read they are shown as listed");
            (await VoteAsync(date)).DebateVote.ShouldNotBeNull();

            (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.NobodySpoke);

            _assistant.Asked.ShouldBeEmpty();
            (await Database.ScalarAsync<bool>(
                    "SELECT outcome = 'nobody-spoke' AND next_at IS NULL AND NOT asked_provider FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item)))
                .ShouldBeTrue();
            (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it left the queue");
            (await VoteAsync(Vote)).Debate.ShouldBeNull();
            (await VoteAsync(date)).DebateVote.ShouldBeNull("there is nothing to link to");
            (await (await visitor.Client.GetAsync($"/seimas/balsavimai/{Vote}")).Content.ReadAsStringAsync()).ShouldNotContain("id=\"debate\"");

            // Summaries someone wrote are shown whatever the reader found.
            await OlderSummariesAsync("moderator", "Klausė apie tarifą.");
            (await VoteAsync(Vote)).Debate.ShouldNotBeNull();
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = @date", ("date", date));
        }
    }

    [Fact]
    public async Task An_item_whose_sitting_has_no_stenogram_yet_waits_without_asking()
    {
        await Database.ExecuteAsync("UPDATE parliament.sitting SET stenogram_url = NULL WHERE id = @s", ("s", Sitting));

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Waiting);
        _assistant.Asked.ShouldBeEmpty();
        _stenogram.Asked.ShouldBe(0);
    }

    [Fact]
    public async Task An_item_the_stenogram_has_no_part_for_is_noted_and_waits_a_day()
    {
        _stenogram.Html = "<html><body><p>10.00 val.</p><p>Kitas projektas Nr. XVP-9999 ( pateikimas )</p><p>A. B. Kalba.</p></body></html>";

        var outcome = (await RunAsync()).Single(o => o.VoteId == Vote);

        (outcome.Status, outcome.Problem, outcome.Detail).ShouldBe((DebateSummaryStatuses.Failed, (string?)ReadingProblems.NoPart, (string?)"XVP-0412"));
        _assistant.Asked.ShouldBeEmpty();
        (await Database.ScalarAsync<string>("SELECT source || ' ' || code || ' ' || detail FROM parliament.reading_problem WHERE address = @u", ("u", Portal)))
            .ShouldBe("stenogram no-part XVP-0412");
        (await Database.ScalarAsync<bool>("SELECT next_at > now() + interval '23 hours' FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item))).ShouldBeTrue();
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it waits");
    }

    [Fact]
    public async Task A_provider_that_finds_no_debate_or_answers_otherwise_saves_nothing()
    {
        _assistant.Answer = "„Stenogramoje šio klausimo nerasta.“";
        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(DebateAttemptOutcomes.NotFound);
        (await Database.ScalarAsync<bool>("SELECT next_at > now() + interval '6 days' FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item))).ShouldBeTrue();

        await Database.ExecuteAsync("DELETE FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item));
        _assistant.Answer = "Štai santraukos.";
        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(DebateAttemptOutcomes.Failed);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0);
    }

    [Fact]
    public async Task Summaries_someone_saved_while_the_provider_answered_are_kept()
    {
        _assistant.Before = () => Database.ExecuteAsync(
            "INSERT INTO parliament.debate (agenda_item_id, stenogram_url, source, written_at) VALUES (@i, NULL, 'moderator', now())", ("i", Item));

        var outcome = (await RunAsync()).Single(o => o.VoteId == Vote);

        (outcome.Status, outcome.Detail).ShouldBe((DebateSummaryStatuses.Failed, (string?)"debate.exists"));
        (await Database.ScalarAsync<string>("SELECT source FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe("moderator");
    }

    [Fact]
    public async Task An_ais_older_summaries_with_a_question_and_no_answer_are_written_again_however_old()
    {
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '90 days', stenogram_url = NULL WHERE id = @s", ("s", Sitting));

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);

        (await Database.ScalarAsync<string>(
                "SELECT replied_by || ':' || reply FROM parliament.debate_speaker WHERE agenda_item_id = @i AND speaker_key = 'mp:99000001'", ("i", Item)))
            .ShouldBe("name:Laura Žukienė:Atsakė, kad tarifas nesikeičia.");
        (await Database.ScalarAsync<string>(
                "SELECT source || ' ' || coalesce(written_by::text, 'system') FROM parliament.debate WHERE agenda_item_id = @i AND written_at > now() - interval '1 hour'", ("i", Item)))
            .ShouldBe("ai system");
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "once");
        _assistant.Asked.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("ai-draft", "Klausė apie tarifą.")]
    [InlineData("moderator", "Klausė apie tarifą.")]
    [InlineData("ai", "Sakė, kad pritaria.")]
    public async Task Summaries_a_person_changed_or_without_a_question_are_not_written_again(string source, string text)
    {
        await OlderSummariesAsync(source, text);

        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote);
        _assistant.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task Older_summaries_stay_when_no_answer_is_found_and_the_second_try_is_the_last()
    {
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        _assistant.Answer = string.Join("\n\n", Enumerable.Range(1, 4).Select(n => $"[{n}]\nMotyvai: nenurodyta\nSantrauka: Klausė.\nAtsakė:\nAtsakymas:"));

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Failed);
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it waits a day");
        await Database.ExecuteAsync("UPDATE parliament.debate_attempt SET next_at = now() WHERE agenda_item_id = @i", ("i", Item));
        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Failed);

        (await Database.ScalarAsync<bool>("SELECT next_at IS NULL FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item))).ShouldBeTrue();
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote);
        _assistant.Asked.Count.ShouldBe(2);
        (await Database.ScalarAsync<string>("SELECT text FROM parliament.debate_speaker WHERE agenda_item_id = @i", ("i", Item))).ShouldBe("Klausė apie tarifą.");
    }

    [Fact]
    public async Task Older_summaries_someone_changed_while_the_provider_answered_are_kept()
    {
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        _assistant.Before = () => Database.ExecuteAsync(
            "UPDATE parliament.debate SET source = 'ai-draft', written_at = now() WHERE agenda_item_id = @i", ("i", Item));

        (await RunAsync()).Single(o => o.VoteId == Vote).Detail.ShouldBe("debate.exists");
        (await Database.ScalarAsync<string>("SELECT text FROM parliament.debate_speaker WHERE agenda_item_id = @i", ("i", Item))).ShouldBe("Klausė apie tarifą.");
    }

    /// <summary>Summaries a moderator removed stay removed: after a first rewrite that failed, and while the provider answers.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Older_summaries_a_moderator_removed_are_not_made_again(bool whileAnswering)
    {
        using var moderator = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        async Task RemoveAsync() => (await moderator.Browser.SendAsync(HttpMethod.Delete, ParliamentRoutes.VoteDebateOf(Vote))).IsSuccessStatusCode.ShouldBeTrue();
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        if (whileAnswering)
        {
            _assistant.Before = RemoveAsync;
        }
        else
        {
            _assistant.Answer = "„Stenogramoje šio klausimo nerasta.“";
        }

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Failed);
        if (!whileAnswering)
        {
            await RemoveAsync();
        }

        (_assistant.Answer, _assistant.Before) = (null, null);
        await Database.ExecuteAsync(
            "UPDATE parliament.debate_attempt SET next_at = next_at - interval '8 days', tried_at = tried_at - interval '8 days' WHERE agenda_item_id = @i", ("i", Item));
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote);
        _assistant.Asked.Count.ShouldBe(1);
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe(0);
        (await Database.ScalarAsync<string>("SELECT outcome || ' ' || asked_provider FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", Item)))
            .ShouldBe("removed true", "the ask still counts towards the day's");
    }

    [Fact]
    public async Task Summaries_a_person_wrote_and_a_moderator_removed_are_not_made_by_the_server()
    {
        await OlderSummariesAsync("moderator", "Klausė apie tarifą.");
        using var moderator = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        (await moderator.Browser.SendAsync(HttpMethod.Delete, ParliamentRoutes.VoteDebateOf(Vote))).IsSuccessStatusCode.ShouldBeTrue();

        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote);
        _assistant.Asked.ShouldBeEmpty();
    }

    /// <summary>Design 8.29.4: a stenogram that cannot be fetched is one of an older debate's two tries, and is not noted publicly.</summary>
    [Fact]
    public async Task A_stenogram_only_older_summaries_need_is_fetched_twice_at_most_and_its_failure_is_not_noted()
    {
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        _stenogram.Status = HttpStatusCode.NotFound; // not retried, so a request is a fetch

        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(ReadingProblems.FetchFailed);
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it waits a day");
        _stenogram.Asked.ShouldBe(1);
        for (var i = 0; i < 2; i++)
        {
            await Database.ExecuteAsync("UPDATE parliament.debate_attempt SET next_at = next_at - interval '1 day' WHERE agenda_item_id = @i", ("i", Item));
            await RunAsync();
        }

        _stenogram.Asked.ShouldBe(2);
        _assistant.Asked.ShouldBeEmpty();
        (await Database.ScalarAsync<string>("SELECT text FROM parliament.debate_speaker WHERE agenda_item_id = @i", ("i", Item))).ShouldBe("Klausė apie tarifą.");
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe(0);
    }

    /// <summary>Design 8.29.4, "The older debates": a debate from before the moderators' list's days is summarised too, and never listed.</summary>
    [Fact]
    public async Task A_debate_older_than_the_moderators_list_is_summarised_too()
    {
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '400 days' WHERE id = @s", ("s", Sitting));
        using var moderator = await StaffMembers.ActiveAsync(Factory, Database, "moderator");
        (await moderator.Browser.GetJsonAsync<DebateQueueResponse>(ParliamentRoutes.Debates)).Items.ShouldNotContain(i => i.VoteId == Vote);

        (await RunAsync()).Single(o => o.VoteId == Vote).Status.ShouldBe(DebateSummaryStatuses.Saved);

        (await Database.ScalarAsync<string>("SELECT source || ' ' || stenogram_url FROM parliament.debate WHERE agenda_item_id = @i", ("i", Item))).ShouldBe($"ai {Portal}");
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it has summaries");
    }

    /// <summary>The owner's choice (2027-01-02): only on bills still in the Seimas.</summary>
    [Fact]
    public async Task An_older_debate_on_a_finished_bill_or_on_no_bill_is_left_out()
    {
        const long adoption = 99100095;
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '400 days' WHERE id = @s", ("s", Sitting));
        var billId = await WithoutABillAsync();
        try
        {
            (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "no bill");
        }
        finally
        {
            await Database.ExecuteAsync("UPDATE parliament.vote SET bill_id = @b WHERE id = @v", ("b", billId), ("v", Vote));
        }

        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.vote SELECT (jsonb_populate_record(v, jsonb_build_object('id', @a, 'kind', 'StageResult', 'stage', 'Adoption', 'held_at', v.held_at - interval '1 minute'))).* FROM parliament.vote v WHERE v.id = @v;
            INSERT INTO parliament.vote_bill (vote_id, bill_id) VALUES (@a, @b);
            """,
            ("a", adoption), ("v", Vote), ("b", billId));
        try
        {
            (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote || o.VoteId == adoption, "the bill was adopted");
            _assistant.Asked.ShouldBeEmpty();
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.vote_bill WHERE vote_id = @a; DELETE FROM parliament.vote WHERE id = @a", ("a", adoption));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_older_debate_is_tried_twice_at_most_and_nothing_of_it_is_noted(bool unreadable)
    {
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '400 days' WHERE id = @s", ("s", Sitting));
        (_stenogram.Status, _stenogram.Html) = unreadable ? (HttpStatusCode.NotFound, _stenogram.Html) : (HttpStatusCode.OK, WithoutTheBill);

        (await RunAsync()).Single(o => o.VoteId == Vote).Problem.ShouldBe(unreadable ? ReadingProblems.FetchFailed : ReadingProblems.NoPart);
        (await RunAsync()).ShouldNotContain(o => o.VoteId == Vote, "it waits a day");
        for (var i = 0; i < 2; i++)
        {
            await Database.ExecuteAsync("UPDATE parliament.debate_attempt SET next_at = next_at - interval '1 day' WHERE agenda_item_id = @i", ("i", Item));
            await RunAsync();
        }

        _stenogram.Asked.ShouldBe(2);
        _assistant.Asked.ShouldBeEmpty();
        (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe(0);
    }

    /// <summary>While e-seimas does not answer, the older debates keep their two tries: after two stenograms that could not be read the run leaves the rest.</summary>
    [Fact]
    public async Task Older_debates_wait_for_the_next_run_once_two_stenograms_could_not_be_read()
    {
        (long Sitting, long Item, long Vote)[] earlier = [(99001999, 99010098, 99100098), (99001998, 99010097, 99100096)];
        await Database.ExecuteAsync("UPDATE parliament.sitting SET starts_at = now() - interval '400 days' WHERE id = @s", ("s", Sitting));
        _stenogram.Status = HttpStatusCode.NotFound; // not retried, so a request is a fetch
        await using var second = await OtherSittingAsync(earlier[0].Sitting, "1 day");
        await using var third = await OtherSittingAsync(earlier[1].Sitting, "2 days", "00000000dddd11f1dddd000000009503"); // read, it would fail the stand-in
        try
        {
            for (var i = 0; i < earlier.Length; i++)
            {
                await Database.ExecuteAsync(
                    """
                    INSERT INTO parliament.agenda_item SELECT (jsonb_populate_record(i, jsonb_build_object('id', @other, 'sitting_id', @sitting))).* FROM parliament.agenda_item i WHERE i.id = @i;
                    INSERT INTO parliament.vote SELECT (jsonb_populate_record(v, jsonb_build_object('id', @vote, 'agenda_item_id', @other, 'held_at', v.held_at - make_interval(days => @days)))).* FROM parliament.vote v WHERE v.id = @v;
                    INSERT INTO parliament.speech SELECT (jsonb_populate_record(s, jsonb_build_object('id', s.id + 900000000 + @days * 1000000, 'agenda_item_id', @other))).* FROM parliament.speech s WHERE s.agenda_item_id = @i;
                    """,
                    ("other", earlier[i].Item), ("sitting", earlier[i].Sitting), ("vote", earlier[i].Vote), ("days", i + 1), ("i", Item), ("v", Vote));
            }

            (await RunAsync()).Where(o => o.Problem is not null).Select(o => o.VoteId).ShouldBe([Vote, earlier[0].Vote]);

            _stenogram.Asked.ShouldBe(2);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate_attempt WHERE agenda_item_id = @i", ("i", earlier[1].Item))).ShouldBe(0);
        }
        finally
        {
            foreach (var e in earlier)
            {
                await Database.ExecuteAsync(
                    "DELETE FROM parliament.debate_attempt WHERE agenda_item_id = @i; DELETE FROM parliament.speech WHERE agenda_item_id = @i; DELETE FROM parliament.vote WHERE id = @v; DELETE FROM parliament.agenda_item WHERE id = @i",
                    ("i", e.Item), ("v", e.Vote));
            }
        }
    }

    /// <summary>A debate without summaries needs the same stenogram: its failed fetch is noted once, and the item waits for the next run.</summary>
    [Fact]
    public async Task A_stenogram_a_new_debate_needs_too_is_noted_when_it_cannot_be_fetched()
    {
        const long other = 99010099;
        const long otherVote = 99100099;
        await OlderSummariesAsync("ai", "Klausė apie tarifą.");
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.agenda_item SELECT (jsonb_populate_record(i, jsonb_build_object('id', @other))).* FROM parliament.agenda_item i WHERE i.id = @i;
            INSERT INTO parliament.vote SELECT (jsonb_populate_record(v, jsonb_build_object('id', @vote, 'agenda_item_id', @other))).* FROM parliament.vote v WHERE v.id = @v;
            INSERT INTO parliament.speech SELECT (jsonb_populate_record(s, jsonb_build_object('id', s.id + 900000000, 'agenda_item_id', @other))).* FROM parliament.speech s WHERE s.agenda_item_id = @i;
            """,
            ("other", other), ("vote", otherVote), ("i", Item), ("v", Vote));
        try
        {
            _stenogram.Status = HttpStatusCode.NotFound; // not retried, so a request is a fetch

            var outcomes = await RunAsync();

            outcomes.Where(o => o.VoteId is Vote or otherVote).ShouldAllBe(o => o.Problem == ReadingProblems.FetchFailed);
            outcomes.Count(o => o.VoteId is Vote or otherVote).ShouldBe(2);
            _stenogram.Asked.ShouldBe(1);
            (await Database.ScalarAsync<string>("SELECT string_agg(code, ' ') FROM parliament.reading_problem WHERE address = @u", ("u", Portal))).ShouldBe(ReadingProblems.FetchFailed);
            (await Database.ScalarAsync<long>("SELECT count(*) FROM parliament.debate_attempt WHERE agenda_item_id = @o", ("o", other))).ShouldBe(0, "a new debate is tried at the next run");
        }
        finally
        {
            await Database.ExecuteAsync(
                "DELETE FROM parliament.speech WHERE agenda_item_id = @o; DELETE FROM parliament.vote WHERE id = @v; DELETE FROM parliament.debate_attempt WHERE agenda_item_id = @o; DELETE FROM parliament.agenda_item WHERE id = @o",
                ("o", other), ("v", otherVote));
        }
    }

    [Fact]
    public async Task Without_e_seimas_or_a_provider_nothing_is_read()
    {
        (await RunAsync(eSeimas: null)).ShouldBeEmpty();
        (await RunAsync(configured: false)).ShouldBeEmpty();
        _stenogram.Asked.ShouldBe(0);
    }

    /// <summary>Summaries from before answers stood under their questions, with Jonas Petraitis's <paramref name="text"/>.</summary>
    private Task OlderSummariesAsync(string source, string text) => Database.ExecuteAsync(
        "INSERT INTO parliament.debate (agenda_item_id, stenogram_url, source, written_at) VALUES (@i, @u, @source, '2026-12-01T12:00:00.123456Z');"
        + " INSERT INTO parliament.debate_speaker (agenda_item_id, speaker_key, text) VALUES (@i, 'mp:99000001', @text)",
        ("i", Item), ("u", Portal), ("source", source), ("text", text));

    /// <summary>The vote with no bill, as an agenda's approval has; gives the bill to put back.</summary>
    private async Task<Guid> WithoutABillAsync()
    {
        var billId = await Database.ScalarAsync<Guid>("SELECT bill_id FROM parliament.vote WHERE id = @v", ("v", Vote));
        await Database.ExecuteAsync("UPDATE parliament.vote SET bill_id = NULL WHERE id = @v", ("v", Vote));
        return billId;
    }

    /// <summary>Another sitting of the same moment, or <paramref name="before"/> it, with a stenogram; removed when disposed.</summary>
    private async Task<IAsyncDisposable> OtherSittingAsync(long id = 99001999, string before = "0 days", string stenogramId = OtherStenogramId)
    {
        await Database.ExecuteAsync(
            "INSERT INTO parliament.sitting SELECT (jsonb_populate_record(s, jsonb_build_object('id', @o, 'starts_at', s.starts_at - @before::interval, 'stenogram_url', @u))).* FROM parliament.sitting s WHERE s.id = @s",
            ("o", id), ("before", before), ("u", "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/" + stenogramId), ("s", Sitting));
        return new Cleanup(() => Database.ExecuteAsync("DELETE FROM parliament.sitting WHERE id = @o", ("o", id)));
    }

    private sealed class Cleanup(Func<Task> remove) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await remove();
    }

    private async Task<IReadOnlyList<DebateSummaryOutcome>> RunAsync(string? eSeimas = "https://e-seimas.lrs.lt/", bool configured = true)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seimas:BaseAddress"] = "http://seimas-standin.test/sip/",
            ["ESeimas:BaseAddress"] = eSeimas,
            ["ESeimas:TimeoutSeconds"] = "2",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Critical));
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(Database.WorkerConnectionString).Build());
        services.AddAuditModule();
        services.AddParliamentModule();
        services.AddParliamentImport(configuration);
        _assistant.IsConfigured = configured;
        services.RemoveAll<IAiAssistant>();
        services.AddSingleton<IAiAssistant>(_assistant);
        services.AddHttpClient(Lt2.Parliament.Import.Agenda.AgendaDocumentReader.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _stenogram)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDebateSummaryRun>().RunAsync(CancellationToken.None);
    }

    private async Task ForgetAsync()
    {
        await Database.ExecuteAsync(
            "DELETE FROM parliament.debate_speaker WHERE agenda_item_id = @i; DELETE FROM parliament.debate WHERE agenda_item_id = @i; DELETE FROM parliament.debate_attempt WHERE agenda_item_id = @i",
            ("i", Item));
        await Database.ExecuteAsync("DELETE FROM parliament.reading_problem WHERE address IN (@u, @o)", ("u", Portal), ("o", OtherPortal));
    }

    /// <summary>The AI provider: the answer for the four synthetic speakers, or the one set.</summary>
    private sealed class DebateAssistant : IAiAssistant
    {
        public List<DebateSource> Asked { get; } = [];

        public bool IsConfigured { get; set; } = true;

        public string? Answer { get; set; }

        public Func<Task>? Before { get; set; }

        public Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not asked here");

        public async Task<Result<AiAnswer>> SummariseDebateAsync(DebateSource request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            if (Before is not null)
            {
                await Before();
            }

            return new AiAnswer(Answer ?? string.Join("\n\n", request.Speakers.Select((s, i) => $"[{i + 1}]\n" + s.Name switch
            {
                "Laura Žukienė" => "Motyvai: nenurodyta\nSantrauka: Pristatė pataisą.\nAtsakė:\nAtsakymas:",
                "Marius Ąžuolaitis" => "Motyvai: už\nSantrauka: Motyvuodamas už sakė, kad pataisa reikalinga.",
                "Jonas Petraitis" => "Motyvai: nenurodyta\nSantrauka: Klausė apie tarifą.\nAtsakė: 1\nAtsakymas: Atsakė, kad tarifas nesikeičia.",
                _ => "Motyvai: nenurodyta\nSantrauka:",
            })), "fake-model");
        }
    }

    /// <summary>e-seimas's text of the sitting's stenogram, and of the day's others by their ids (404 for one not set).</summary>
    private sealed class Stenogram : HttpMessageHandler
    {
        public string Html { get; set; } =
            "<html><body><p>STENOGRAMA</p><p>10.30 val.</p><p>" + BillTitle + "</p>"
            + "<p>L. ŽUKIENĖ (Finansų viceministrė). Teikiu įstatymo pataisą.</p><p>M. ĄŽUOLAITIS (RPF). Pataisa yra reikalinga.</p>"
            + "<p>10.45 val.</p><p>Kitas projektas Nr. XVP-9999 ( pateikimas )</p><p>X. Y. Kalba.</p></body></html>";

        public Dictionary<string, string> Others { get; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var address = request.RequestUri!.ToString();
            address.ShouldBeOneOf($"https://e-seimas.lrs.lt/rs/legalact/TAK/{StenogramId}/", $"https://e-seimas.lrs.lt/rs/legalact/TAK/{OtherStenogramId}/");
            var other = address.Contains(OtherStenogramId, StringComparison.Ordinal);
            var html = other ? Others.GetValueOrDefault(OtherStenogramId) : Html;
            return Task.FromResult(new HttpResponseMessage(html is null ? HttpStatusCode.NotFound : Status) { Content = new StringContent(html ?? "", Encoding.UTF8, "text/html") });
        }
    }
}
