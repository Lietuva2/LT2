using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16) over HTTP: a description made before the bill's Svarstymas, or before its adopted law was
/// published, is listed on "Tikrintini aprašymai" until a moderator corrects it or marks it "Patikrinta, netikslumų nėra".
/// Each test invents, in a sitting of the seed, a consideration-stage result for XVP-9891 and an adoption-stage result for
/// XVP-9892 with the act the Register lists for it, published 2026-09-24. The server's own checks:
/// <see cref="DescriptionCheckRunTests"/>.
/// </summary>
public sealed class DescriptionChecksTests(DatabaseFixture database) : DescriptionCheckData(database)
{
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
        historyPage.ShouldContain("aprašymas patikrintas (DI), netikslumų nerasta");

        // The other corrected: a changed text is a check too.
        await DescribeAsync(moderator, Considered, "Projektas keičia bandomojo įstatymo 2 straipsnį ir 3 straipsnį.");
        var after = await ListAsync();
        after.Bills.ShouldNotContain(b => b.Bill.Number == Considered || b.Bill.Number == Adopted);
        (await moderator.GetJsonAsync<ModerationCountsResponse>(AppealRoutes.ModerationCounts)).DescriptionChecks.ShouldBe(countedBefore);
    }

    /// <summary>
    /// Design 8.13: a description made from an earlier version of the bill links to that version until it was compared
    /// with a newer text; then the page has the bill's own address alone, and the history still has the old one.
    /// </summary>
    [Fact]
    public async Task An_earlier_version_of_the_bill_is_linked_only_until_the_description_was_compared_with_a_newer_text()
    {
        const string Earlier = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989101";
        const string Now = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989102";
        var moderator = (await ModeratorAsync()).Browser;
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = @n", ("u", Now), ("n", Considered));
        using (var described = await moderator.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(Considered),
            new ModeratorDescriptionRequest { Description = "Projektas keičia bandomojo įstatymo 2 straipsnį.", Statement = "Bandymas.", DescriptionUrl = Earlier }))
        {
            described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
        }

        await MadeEarlyAsync(Considered);
        await Database.ExecuteAsync(
            "UPDATE appeals.revision SET changed_at = timestamptz '2026-09-01 08:00:00+00' WHERE entity_id = (SELECT id FROM appeals.bill_record WHERE bill_number = @n)", ("n", Considered));
        using var visitor = NewBrowser();
        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeFalse();
        var before = await PageAsync();
        before.ShouldContain($"<a href=\"{Earlier}\" id=\"description-from\" target=\"_blank\" rel=\"external noopener\">Ankstesnė projekto redakcija</a>");
        before.ShouldContain($"<a href=\"{Now}\" target=\"_blank\" rel=\"external noopener\">Projekto tekstas</a>");

        using (var compared = await moderator.SendAsync(HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Considered), new DescriptionCheckRequest { Statement = "Palyginta su XVP-9891(2)." }))
        {
            compared.StatusCode.ShouldBe(HttpStatusCode.NoContent, await compared.Content.ReadAsStringAsync());
        }

        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeTrue();
        var after = await PageAsync();
        after.ShouldNotContain("id=\"description-from\"");
        after.ShouldNotContain(Earlier + "\"");
        after.ShouldContain($"<a href=\"{Now}\" target=\"_blank\" rel=\"external noopener\">Projekto tekstas</a>");
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Considered + "/istorija")).ShouldContain(Earlier);

        async Task<string> PageAsync() => WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Considered));
    }

    /// <summary>
    /// Design 8.13.3 (owner, 2026-12-30): a newer version of the bill puts its description on the list at once, before any Svarstymas,
    /// until it is compared; one made from the current version is not there.
    /// </summary>
    [Fact]
    public async Task A_description_is_listed_as_soon_as_the_bill_has_a_newer_version()
    {
        const string First = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989101";
        const string Second = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989102";
        var moderator = (await ModeratorAsync()).Browser;
        async Task<DescriptionCheckResponse?> RowAsync() =>
            (await moderator.GetJsonAsync<DescriptionChecksResponse>(AppealRoutes.DescriptionChecks)).Bills.SingleOrDefault(b => b.Bill.Number == Considered);

        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = 99405001");
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = @n", ("u", First), ("n", Considered));
        using (var described = await moderator.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(Considered),
            new ModeratorDescriptionRequest { Description = "Projektas keičia bandomojo įstatymo 2 straipsnį.", Statement = "Bandymas.", DescriptionUrl = First }))
        {
            described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
        }

        (await RowAsync()).ShouldBeNull("made from the current version");

        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u, version_changed_at = clock_timestamp() WHERE number = @n", ("u", Second), ("n", Considered));
        (await RowAsync()).ShouldNotBeNull().Checkpoint.ShouldBe(DescriptionCheckpoints.Version);
        WebUtility.HtmlDecode(await moderator.Client.GetStringAsync("/moderavimas?skiltis=tikrinti")).ShouldContain("Yra naujesnė projekto redakcija");

        using (var compared = await moderator.SendAsync(HttpMethod.Post, AppealRoutes.CheckDescriptionOf(Considered), new DescriptionCheckRequest { Statement = "Palyginta su XVP-9891(2)." }))
        {
            compared.StatusCode.ShouldBe(HttpStatusCode.NoContent, await compared.Content.ReadAsStringAsync());
        }

        (await RowAsync()).ShouldBeNull();
        using var visitor = NewBrowser();
        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeTrue();

        // The first version's address written another way is in the history, and asks for no other check.
        await RewriteAsync(First + "/");
        (await RowAsync()).ShouldBeNull("compared with the second version already");
        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeTrue();
        WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Considered + "/istorija")).ShouldContain(First + "/");

        // A third version is due a check of its own; the first one stays behind.
        const string Third = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989103";
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u, version_changed_at = clock_timestamp() WHERE number = @n", ("u", Third), ("n", Considered));
        (await RowAsync()).ShouldNotBeNull().Checkpoint.ShouldBe(DescriptionCheckpoints.Version);
        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeTrue();
        (await PageAsync()).ShouldNotContain(First);

        // Another document it is made from starts anew; the same one written with a slash does not, and is linked once.
        await RewriteAsync(Second);
        (await visitor.RecordAsync(Considered)).DescriptionCompared.ShouldBeFalse();
        (await PageAsync()).ShouldContain($"<a href=\"{Second}\" id=\"description-from\" target=\"_blank\" rel=\"external noopener\">Ankstesnė projekto redakcija</a>");
        await RewriteAsync(Third);
        await Database.ExecuteAsync("UPDATE parliament.bill SET e_seimas_url = @u WHERE number = @n", ("u", Third + "/"), ("n", Considered));
        (await RowAsync()).ShouldBeNull("the same document");
        var page = await PageAsync();
        page.ShouldContain($"<a href=\"{Third}\" id=\"description-from\" target=\"_blank\" rel=\"external noopener\">Projekto tekstas</a>");
        page.ShouldNotContain($"<a href=\"{Third}/\"");

        async Task RewriteAsync(string address)
        {
            using var rewritten = await moderator.SendAsync(HttpMethod.Put, AppealRoutes.BillDescriptionOf(Considered),
                new ModeratorDescriptionRequest { Description = "Projektas keičia bandomojo įstatymo 2 straipsnį.", Statement = "Bandymas.", DescriptionUrl = address });
            rewritten.StatusCode.ShouldBe(HttpStatusCode.NoContent, await rewritten.Content.ReadAsStringAsync());
        }

        async Task<string> PageAsync() => WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Considered));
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
