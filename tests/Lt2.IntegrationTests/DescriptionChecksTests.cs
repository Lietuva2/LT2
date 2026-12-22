using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16) over HTTP: a description made before the bill's Svarstymas, or before its adopted law was
/// published, is listed on "Tikrintini aprašymai" until a moderator corrects it or marks it "Patikrinta, netikslumų nėra".
/// Each test invents, in a sitting of the seed, a consideration-stage result for XVP-9891 and an adoption-stage result for
/// XVP-9892 with the act the Register lists for it, published 2026-09-24.
/// </summary>
public sealed class DescriptionChecksTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Considered = "XVP-9891";
    private const string Adopted = "XVP-9892";

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), 'XVP-9891', 'Bandomojo įstatymo Nr. I-9891 2 straipsnio pakeitimo įstatymo projektas'),
                (gen_random_uuid(), 'XVP-9892', 'Pavyzdinio įstatymo Nr. I-9892 4 straipsnio pakeitimo įstatymo projektas');
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT 99405101, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-9891'), NULL, 'Svarstymas', 'Svarstymas', NULL, true;
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT 99405102, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-9892'), NULL, 'Priėmimas', 'Priėmimas', NULL, true;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats) VALUES
                (99405001, 99405101, (SELECT id FROM parliament.bill WHERE number = 'XVP-9891'), timestamptz '2026-09-15 09:41:00+00',
                 'Pritarta – dėl pritarimo po svarstymo', NULL, 'StageResult', 'Consideration', true, false, NULL, NULL, NULL, NULL, 141),
                (99405002, 99405102, (SELECT id FROM parliament.bill WHERE number = 'XVP-9892'), timestamptz '2026-09-17 09:41:00+00',
                 'Pritarta – dėl šio įstatymo priėmimo', NULL, 'StageResult', 'Adoption', true, false, NULL, NULL, NULL, NULL, 141);
            INSERT INTO parliament.vote_bill (vote_id, bill_id)
            SELECT 99405001, id FROM parliament.bill WHERE number = 'XVP-9891'
            UNION ALL SELECT 99405002, id FROM parliament.bill WHERE number = 'XVP-9892';
            INSERT INTO parliament.legal_act (id, number, kind, title, adopted_on, published_on, tar_code, in_force_on, in_force_note, repealed_on, url) VALUES
                ('lt2test9892', 'XV-9892', 'Įstatymas', 'Lietuvos Respublikos pavyzdinio įstatymo Nr. I-9892 4 straipsnio pakeitimo įstatymas',
                 date '2026-09-17', date '2026-09-24', '2026-99892', date '2027-01-01', NULL, NULL, 'https://e-tar.lt/portal/lt/legalAct/lt2test9892');
            """);
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.FreeBillAsync(Considered);
        await Database.FreeBillAsync(Adopted);
        await Database.ExecuteAsync("DELETE FROM parliament.legal_act WHERE id = 'lt2test9892'");
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id IN (99405001, 99405002)");
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_item WHERE id IN (99405101, 99405102)");
        await Database.DeleteBillsAsync("XVP-989%");
    }

    private static async Task DescribeAsync(TestBrowser moderator, string number, string text)
    {
        using var described = await moderator.SendAsync(
            HttpMethod.Put, AppealRoutes.BillDescriptionOf(number), new ModeratorDescriptionRequest { Description = text, Statement = "Bandymas." });
        described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
    }

    /// <summary>Puts the description's day before both points, as if it had been written early in September.</summary>
    private Task MadeEarlyAsync(string number) =>
        Database.ExecuteAsync("UPDATE appeals.bill_record SET description_at = timestamptz '2026-09-01 08:00:00+00' WHERE bill_number = @n", ("n", number));

    [Fact]
    public async Task Only_an_active_moderator_in_a_passkey_session_sees_the_list()
    {
        using var stranger = NewBrowser();
        (await stranger.Client.GetAsync(AppealRoutes.DescriptionChecks)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        using (var refused = await member.Client.GetAsync(AppealRoutes.DescriptionChecks))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        var list = await (await ModeratorAsync()).Browser.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks);
        list.Total.ShouldBeGreaterThanOrEqualTo(list.Bills.Count);
    }

    [Fact]
    public async Task A_description_made_before_the_svarstymas_or_the_published_law_is_listed_until_checked_or_corrected()
    {
        var moderator = (await ModeratorAsync()).Browser;
        async Task<DescriptionChecksResponse> ListAsync() => await moderator.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks);

        // Written now, after both points: nothing to check.
        await DescribeAsync(moderator, Considered, "Projektas keičia bandomojo įstatymo 2 straipsnį.");
        await DescribeAsync(moderator, Adopted, "Projektas keičia pavyzdinio įstatymo 4 straipsnį. Įstatymas įsigaliotų 2026 m. gruodžio 1 d.");
        (await ListAsync()).Bills.ShouldNotContain(b => b.Bill.Number == Considered || b.Bill.Number == Adopted);
        var countedBefore = (await moderator.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).DescriptionChecks;

        // Written early in September: both due, the longest waiting first.
        await MadeEarlyAsync(Considered);
        await MadeEarlyAsync(Adopted);
        var list = await ListAsync();
        var considered = list.Bills.Single(b => b.Bill.Number == Considered);
        (considered.Checkpoint, considered.Since, considered.ActNumber, considered.Finished)
            .ShouldBe((DescriptionCheckpoints.Consideration, DateTimeOffset.Parse("2026-09-15T09:41:00Z", System.Globalization.CultureInfo.InvariantCulture), (string?)null, false));
        considered.Unread.ShouldBeNull("only an AI text nobody has read carries the numbers");
        var adopted = list.Bills.Single(b => b.Bill.Number == Adopted);
        (adopted.Checkpoint, adopted.Since, adopted.ActKind, adopted.ActNumber, adopted.ActUrl)
            .ShouldBe((DescriptionCheckpoints.Act, DateTimeOffset.Parse("2026-09-23T21:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "Įstatymas", "XV-9892", "https://e-tar.lt/portal/lt/legalAct/lt2test9892"));
        adopted.DescriptionSource.ShouldBe(DescriptionSources.Moderator);
        adopted.DescribedAt.ShouldBe(DateTimeOffset.Parse("2026-09-01T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        list.Bills.ToList().FindIndex(b => b.Bill.Number == Considered).ShouldBeLessThan(list.Bills.ToList().FindIndex(b => b.Bill.Number == Adopted));
        (await moderator.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).DescriptionChecks.ShouldBe(countedBefore + 2);

        // Nothing wrong in the adopted one: marked checked, its text, label and day stay, and the history says so.
        using (var noStatement = await moderator.SendAsync(HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Adopted), new DescriptionCheckRequest { Statement = " " }))
        {
            await noStatement.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "validation");
        }

        using (var checkedOk = await moderator.SendAsync(
            HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Adopted), new DescriptionCheckRequest { Statement = "Palyginta su TAR paskelbtu įstatymu Nr. XV-9892; netikslumų nerasta.", WrittenByAi = true }))
        {
            checkedOk.StatusCode.ShouldBe(HttpStatusCode.NoContent, await checkedOk.Content.ReadAsStringAsync());
        }

        using var visitor = NewBrowser();
        var record = await visitor.RecordAsync(Adopted);
        (record.DescriptionSource, record.DescriptionAt).ShouldBe((DescriptionSources.Moderator, DateTimeOffset.Parse("2026-09-01T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture)));
        record.DescriptionCheckedAt.ShouldNotBeNull();
        var history = await visitor.GetJsonAsync<List<DescriptionRevisionResponse>>(AppealRoutes.HistoryOf(Adopted));
        var check = history[^1];
        (check.Checked, check.TextChanged, check.Statement).ShouldBe((DescriptionCheckers.Ai, false, "Palyginta su TAR paskelbtu įstatymu Nr. XV-9892; netikslumų nerasta."));
        var page = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Adopted));
        page.ShouldContain("id=\"description-checked\"");
        var historyPage = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Adopted + "/istorija"));
        historyPage.ShouldContain("aprašymas patikrintas (DI agentas), netikslumų nerasta");

        // The other corrected: a changed text is a check too.
        await DescribeAsync(moderator, Considered, "Projektas keičia bandomojo įstatymo 2 straipsnį ir 3 straipsnį.");
        var after = await ListAsync();
        after.Bills.ShouldNotContain(b => b.Bill.Number == Considered || b.Bill.Number == Adopted);
        (await moderator.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).DescriptionChecks.ShouldBe(countedBefore);
    }

    /// <summary>
    /// The register lists an act some days after its publication: a description looked at in between was not compared with the
    /// act, so it is due once the site has read the act, and the row still names the publication day.
    /// </summary>
    [Fact]
    public async Task A_description_checked_after_publication_but_before_the_site_read_the_act_is_listed()
    {
        var moderator = (await ModeratorAsync()).Browser;
        await DescribeAsync(moderator, Adopted, "Projektas keičia pavyzdinio įstatymo 4 straipsnį.");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET description_at = timestamptz '2026-09-25 08:00:00+00' WHERE bill_number = @n", ("n", Adopted));
        async Task<DescriptionCheckResponse?> RowAsync() =>
            (await moderator.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks)).Bills.SingleOrDefault(b => b.Bill.Number == Adopted);

        await Database.ExecuteAsync("UPDATE parliament.legal_act SET published_read_at = timestamptz '2026-09-26 10:00:00+00' WHERE id = 'lt2test9892'");
        var row = (await RowAsync()).ShouldNotBeNull();
        (row.Checkpoint, row.Since).ShouldBe((DescriptionCheckpoints.Act, DateTimeOffset.Parse("2026-09-23T21:00:00Z", System.Globalization.CultureInfo.InvariantCulture)));

        using (var checkedOk = await moderator.SendAsync(
            HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Adopted), new DescriptionCheckRequest { Statement = "Palyginta su TAR paskelbtu įstatymu Nr. XV-9892." }))
        {
            checkedOk.StatusCode.ShouldBe(HttpStatusCode.NoContent, await checkedOk.Content.ReadAsStringAsync());
        }

        (await RowAsync()).ShouldBeNull();
    }

    /// <summary>
    /// Owner, 2026-12-22: an AI text nobody has read is listed after the descriptions that may be out of date, a finished bill's
    /// too, until a moderator confirms it. One that may be out of date is listed once, for that.
    /// </summary>
    [Fact]
    public async Task An_AI_text_nobody_has_read_is_listed_after_the_outdated_ones_until_confirmed_on_a_closed_record_too()
    {
        var moderator = (await ModeratorAsync()).Browser;
        async Task<List<DescriptionCheckResponse>> ListAsync() => [.. (await moderator.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks)).Bills];
        await DescribeAsync(moderator, Considered, "Projektas keičia bandomojo įstatymo 2 straipsnį.");
        await DescribeAsync(moderator, Adopted, "Projektas keičia pavyzdinio įstatymo 4 straipsnį.");
        await Database.ExecuteAsync("UPDATE appeals.bill_record SET description_source = 'ai' WHERE bill_number = ANY(@b)", ("b", new[] { Considered, Adopted }));
        await MadeEarlyAsync(Considered);

        var list = await ListAsync();
        list.Single(b => b.Bill.Number == Considered).Checkpoint.ShouldBe(DescriptionCheckpoints.Consideration, "once, for the newer text");
        var unread = list.Single(b => b.Bill.Number == Adopted);
        (unread.Checkpoint, unread.Since, unread.Finished).ShouldBe((DescriptionCheckpoints.Unread, (DateTimeOffset?)null, true));
        list.FindIndex(b => b.Unread is not null).ShouldBeGreaterThan(list.FindLastIndex(b => b.Unread is null), "every outdated one before the unread");

        using (var confirmed = await moderator.PostAsync(AppealRoutes.ConfirmDescriptionOf(Adopted), new ModerationRequest()))
        {
            confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await confirmed.Content.ReadAsStringAsync());
        }

        (await ListAsync()).ShouldNotContain(b => b.Bill.Number == Adopted);
        (await moderator.RecordAsync(Adopted)).DescriptionSource.ShouldBe(DescriptionSources.AiDraft);
    }

    [Fact]
    public async Task A_bill_without_a_description_cannot_be_marked_checked()
    {
        var moderator = (await ModeratorAsync()).Browser;
        using var refused = await moderator.SendAsync(
            HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Considered), new DescriptionCheckRequest { Statement = "Palyginta su naujausia redakcija." });
        await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "moderation.wrong-state");
    }
}
