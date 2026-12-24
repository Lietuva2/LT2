using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Digests;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Parliament;
using Lt2.Appeals;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.2, "Confirming identity", and 6.6, the counts of confirmed persons, over HTTP with the invented provider: optional, one person to one account,
/// nothing kept but a keyed hash, removable; and beside each side the number of its confirmed persons, counted once a night, only from
/// <c>Identity:GroupMinimum</c>, with people joining and leaving the numbers in groups of as many.
/// </summary>
public sealed class IdentityConfirmationTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9881";
    private static readonly Guid Proposal = Guid.Parse("00000000-0000-4000-8000-000000009881");
    private static readonly Lock Gate = new();
    private static SharedFactory<IdentityFactory>? _host;
    private static int _person = 1000;

    /// <summary>The run's one host with the invented provider, its memory cache emptied for the test.</summary>
    private IdentityFactory Host
    {
        get
        {
            lock (Gate)
            {
                _host ??= new SharedFactory<IdentityFactory>(() => new IdentityFactory(Database));
            }

            return _host.Take();
        }
    }

    private readonly List<IAsyncDisposable> _settings = [];
    private TestBrowser _admin = null!;

    public async ValueTask InitializeAsync()
    {
        await CleanAsync();
        _admin = (await StaffMembers.SharedAsync(Host, Database, "administrator")).Browser;
        await SetAsync("Identity:Enabled", true);
        await SetAsync("Identity:StartsPerDay", 1000);
    }

    public async ValueTask DisposeAsync()
    {
        for (var i = _settings.Count - 1; i >= 0; i--)
        {
            await _settings[i].DisposeAsync();
        }

        await CleanAsync();
    }

    private async Task SetAsync(string key, object value) => _settings.Add(await _admin.WithSettingAsync(key, value));

    private async Task CleanAsync()
    {
        await Database.ExecuteAsync(
            """
            UPDATE identity.profile SET verification_level = 'email' WHERE user_id IN (SELECT user_id FROM identity.person_confirmation);
            DELETE FROM identity.person_confirmation; DELETE FROM identity.person_confirmation_attempt;
            DELETE FROM appeals.confirmed_person; DELETE FROM appeals.confirmed_state;
            """);
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
    }

    private async Task AddBillAsync()
    {
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @bill, 'Bandomoji pataisa su patvirtintais asmenimis');
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT @proposal, id, @bill, date '2026-11-02', 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/patvirtintas', false, 'Pavyzdinė asociacija' FROM parliament.bill WHERE number = @bill;
            INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
            VALUES (@proposal, 'Didesnė riba šeimoms', 'Kas keistųsi.', 'ai', now(), now());
            """,
            ("bill", Bill), ("proposal", Proposal));
        await Database.RefreshBillCardsAsync();
    }

    private static string NextPerson() => Interlocked.Increment(ref _person).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<string> StartAsync(TestBrowser browser)
    {
        using var response = await browser.PostAsync(IdentityRoutes.Start);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var url = new Uri((await response.ReadAsync<IdentityStartResponse>()).Url);
        url.GetLeftPart(UriPartial.Path).ShouldBe(Lt2Factory.Origin + "/paskyra/tapatybe/bandymas");
        return Uri.UnescapeDataString(url.Query["?state=".Length..]);
    }

    private static Task<HttpResponseMessage> CompleteAsync(TestBrowser browser, string state, string person) =>
        browser.PostAsync(IdentityRoutes.Complete, new IdentityCompleteRequest { State = state, Code = person });

    private static async Task ConfirmAsync(TestBrowser browser, string? person = null)
    {
        using var response = await CompleteAsync(browser, await StartAsync(browser), person ?? NextPerson());
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    private static async Task RemoveAsync(TestBrowser browser) =>
        (await browser.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    private static Task<IdentityConfirmationResponse> MineAsync(TestBrowser browser) => browser.GetJsonAsync<IdentityConfirmationResponse>(IdentityRoutes.Mine);

    [Fact]
    public async Task A_member_confirms_with_a_person_and_only_a_keyed_hash_of_the_person_is_kept()
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        var before = await MineAsync(member);
        (before.Offered, before.ConfirmedAt, before.Invented).ShouldBe((true, null, true));

        var person = NextPerson();
        await ConfirmAsync(member, person);

        (await MineAsync(member)).ConfirmedAt.ShouldNotBeNull();
        (await member.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).VerificationLevel.ShouldBe("person");
        var user = await Database.UserIdAsync(email);
        (await Database.ScalarAsync<int>("SELECT length(person_hash) FROM identity.person_confirmation WHERE user_id = @u", ("u", user))).ShouldBe(32);
        (await Database.ScalarAsync<string>("SELECT nonce || code_verifier FROM identity.person_confirmation_attempt WHERE user_id = @u", ("u", user)))
            .ShouldBe("", "a used attempt keeps none of its secrets");
        (await Database.ScalarAsync<string>("SELECT string_agg(action || coalesce(details::text, ''), ',') FROM audit.event WHERE target LIKE '%' || @u || '%' AND action LIKE 'identity.%'", ("u", user.ToString())))
            .ShouldBe("identity.confirmed", "the audit log says that, never who the person is");

        using (var export = JsonDocument.Parse(await member.Client.GetStringAsync(ApiRoutes.Me.Export)))
        {
            var part = export.RootElement.GetProperty("identityConfirmation");
            part.EnumerateObject().Select(p => p.Name).ShouldBe(["confirmedAt", "byAdministrator"], ignoreOrder: true);
        }

        using var again = await member.PostAsync(IdentityRoutes.Start);
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.confirmed-already");
        await member.DeleteAccountAsync();
        (await Database.ScalarAsync<long>(
            "SELECT (SELECT count(*) FROM identity.person_confirmation WHERE user_id = @u) + (SELECT count(*) FROM identity.person_confirmation_attempt WHERE user_id = @u) + (SELECT count(*) FROM appeals.confirmed_person WHERE user_id = @u)",
            ("u", user))).ShouldBe(0, "deleting the account deletes all of it");
    }

    [Fact]
    public async Task One_person_confirms_one_account_and_another_only_after_removing_the_first()
    {
        var (first, _) = await Host.MemberAsync();
        var (second, _) = await Host.MemberAsync();
        using var _f = first;
        using var _s = second;
        var person = NextPerson();
        await ConfirmAsync(first, person);

        using (var refused = await CompleteAsync(second, await StartAsync(second), person))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.other-account");
        }

        (await MineAsync(second)).ConfirmedAt.ShouldBeNull();
        await RemoveAsync(first);
        await RemoveAsync(first);
        (await MineAsync(first)).ConfirmedAt.ShouldBeNull();
        (await first.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).VerificationLevel.ShouldBe("email");
        await ConfirmAsync(second, person);
    }

    [Fact]
    public async Task Someone_under_18_is_refused_and_nothing_is_kept_about_them()
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        using (var refused = await CompleteAsync(member, await StartAsync(member), "9000"))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.underage");
        }

        (await ConfirmByHandAsync(_admin, email, "9000")).ShouldBe((HttpStatusCode.Conflict, "identity.underage"));
        await NothingKeptAsync(email);
        await ConfirmAsync(member);
    }

    /// <summary>Design 6.2: an administrator who saw the person's document confirms them, with the same rules, and takes back only that.</summary>
    [Fact]
    public async Task An_administrator_confirms_a_person_by_hand_and_takes_back_only_such_a_confirmation()
    {
        var (member, email) = await Host.MemberAsync();
        var (other, otherEmail) = await Host.MemberAsync();
        using var _m = member;
        using var _o = other;
        var person = NextPerson();
        await ConfirmAsync(other);

        (await ConfirmByHandAsync(_admin, email, "0")).ShouldBe((HttpStatusCode.BadRequest, "identity.code-invalid"));
        (await ConfirmByHandAsync(_admin, TestData.Email(), person)).ShouldBe((HttpStatusCode.NotFound, "account.not-found"));
        (await ConfirmByHandAsync(_admin, email, person)).ShouldBe((HttpStatusCode.NoContent, null));

        var mine = await MineAsync(member);
        (mine.ConfirmedAt is not null, mine.ByAdministrator).ShouldBe((true, true));
        (await member.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).VerificationLevel.ShouldBe("person");
        (await MineAsync(other)).ByAdministrator.ShouldBeFalse();
        (await NoticeAsync(email)).ShouldBe("identity-confirmed");
        (await Database.LatestEmailAsync("email.account-notice", email))!.ShouldNotContain(person, customMessage: "the email holds no code");
        var user = await Database.UserIdAsync(email);
        (await Database.ScalarAsync<string>("SELECT actor_role || coalesce(details::text, '') FROM audit.event WHERE target = @u AND action = 'identity.confirmed'", ("u", user.ToString())))
            .ShouldBe("administrator", "audited, without the address or the code");

        (await ConfirmByHandAsync(_admin, email, person)).ShouldBe((HttpStatusCode.Conflict, "identity.account-confirmed"));
        (await ConfirmByHandAsync(_admin, email, NextPerson())).ShouldBe((HttpStatusCode.Conflict, "identity.account-confirmed"));
        var (third, _) = await Host.MemberAsync();
        using (third)
        {
            using var taken = await CompleteAsync(third, await StartAsync(third), person);
            await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.other-account");
        }

        (await RemoveByHandAsync(_admin, otherEmail)).ShouldBe((HttpStatusCode.Conflict, "identity.not-by-hand"));
        (await MineAsync(other)).ConfirmedAt.ShouldNotBeNull();
        (await RemoveByHandAsync(_admin, email)).ShouldBe((HttpStatusCode.NoContent, null));
        (await MineAsync(member)).ConfirmedAt.ShouldBeNull();
        (await NoticeAsync(email)).ShouldBe("identity-removed");
        await NothingKeptAsync(email);
    }

    [Fact]
    public async Task Confirming_by_hand_is_an_administrators_with_a_fresh_passkey_and_only_while_confirming_is_on()
    {
        using var admin = await StaffMembers.ActiveAsync(Host, Database, "administrator");
        using var moderator = await StaffMembers.ActiveAsync(Host, Database, "moderator");
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        using var visitor = Host.NewBrowser();
        foreach (var (browser, status) in new[] { (moderator.Browser, HttpStatusCode.Forbidden), (member, HttpStatusCode.Forbidden), (visitor, HttpStatusCode.Unauthorized) })
        {
            (await ConfirmByHandAsync(browser, email, NextPerson())).Status.ShouldBe(status);
            (await RemoveByHandAsync(browser, email)).Status.ShouldBe(status);
        }

        await Database.ExecuteAsync(
            "UPDATE identity.session SET passkey_confirmed_at = now() - interval '30 minutes' WHERE user_id = @u", ("u", await Database.UserIdAsync(admin.Email)));
        (await ConfirmByHandAsync(admin.Browser, email, NextPerson())).ShouldBe((HttpStatusCode.Forbidden, "passkey.confirmation-required"));
        (await RemoveByHandAsync(admin.Browser, email)).ShouldBe((HttpStatusCode.Forbidden, "passkey.confirmation-required"));

        await SetAsync("Identity:Enabled", false);
        (await ConfirmByHandAsync(_admin, email, NextPerson())).ShouldBe((HttpStatusCode.Conflict, "identity.unavailable"));
        await NothingKeptAsync(email);
    }

    /// <summary>Without a provider (no contract yet) an administrator still confirms, with the code of the document: here of someone born in 1800.</summary>
    [Fact]
    public async Task Confirming_by_hand_needs_no_provider()
    {
        var admin = (await StaffMembers.SharedAsync(Factory, Database, "administrator")).Browser;
        await using var on = await admin.WithSettingAsync("Identity:Enabled", true);
        var (member, email) = await Factory.MemberAsync();
        using var _m = member;

        (await ConfirmByHandAsync(admin, email, "1")).ShouldBe((HttpStatusCode.BadRequest, "identity.code-invalid"));
        (await ConfirmByHandAsync(admin, email, "18001010007")).ShouldBe((HttpStatusCode.NoContent, null));
        var mine = await MineAsync(member);
        (mine.Offered, mine.ByAdministrator).ShouldBe((false, true));
    }

    private static Task<(HttpStatusCode Status, string? Code)> ConfirmByHandAsync(TestBrowser browser, string email, string code) =>
        AnswerAsync(browser.PostAsync(ApiRoutes.Admin.ConfirmIdentity, new ConfirmIdentityRequest { Email = email, PersonalCode = code }));

    private static Task<(HttpStatusCode Status, string? Code)> RemoveByHandAsync(TestBrowser browser, string email) =>
        AnswerAsync(browser.PostAsync(ApiRoutes.Admin.RemoveIdentity, new RemoveIdentityRequest { Email = email }));

    private static async Task<(HttpStatusCode Status, string? Code)> AnswerAsync(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        if (response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null);
    }

    private async Task<string?> NoticeAsync(string email)
    {
        using var notice = JsonDocument.Parse((await Database.LatestEmailAsync("email.account-notice", email))!);
        return notice.RootElement.GetProperty("notice").GetString();
    }

    private async Task NothingKeptAsync(string email) =>
        (await Database.ScalarAsync<long>(
            "SELECT (SELECT count(*) FROM identity.person_confirmation WHERE user_id = @u) + (SELECT count(*) FROM appeals.confirmed_person WHERE user_id = @u)",
            ("u", await Database.UserIdAsync(email)))).ShouldBe(0);

    [Fact]
    public async Task An_answer_counts_once_in_time_and_only_in_the_session_that_started()
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        var state = await StartAsync(member);
        using (var elsewhere = await Host.CodeSessionAsync(email))
        {
            await (await CompleteAsync(elsewhere, state, NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        }

        var (stranger, _) = await Host.MemberAsync();
        using (stranger)
        {
            await (await CompleteAsync(stranger, state, NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        }

        await (await CompleteAsync(member, state, "ne asmuo")).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.not-confirmed");
        await (await CompleteAsync(member, state, NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");

        var late = await StartAsync(member);
        await Database.ExecuteAsync("UPDATE identity.person_confirmation_attempt SET expires_at = now() - interval '1 second' WHERE used_at IS NULL");
        await (await CompleteAsync(member, late, NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        using var empty = await CompleteAsync(member, "", "");
        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MineAsync(member)).ConfirmedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Starting_is_limited_per_account_and_for_everyone_together()
    {
        await SetAsync("Identity:StartsPerAccount", 2);
        var (member, _) = await Host.MemberAsync();
        var (other, _) = await Host.MemberAsync();
        using var _m = member;
        using var _o = other;
        await StartAsync(member);
        await StartAsync(member);
        await (await member.PostAsync(IdentityRoutes.Start)).ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "identity.limit");

        await StartAsync(other);
        await SetAsync("Identity:StartsPerDay", 3);
        await (await other.PostAsync(IdentityRoutes.Start)).ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "identity.limit");
    }

    [Fact]
    public async Task Nothing_is_offered_without_a_provider_or_while_the_setting_is_off_and_a_visitor_gets_nothing()
    {
        // The shared host has no provider: the setting alone offers nothing.
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await MineAsync(member)).Offered.ShouldBeFalse();
        await (await member.PostAsync(IdentityRoutes.Start)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");
        await (await CompleteAsync(member, "a", "1")).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");
        (await member.Client.GetAsync(IdentityRoutes.InventedPage)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await SetAsync("Identity:Enabled", false);
        var (trial, _) = await Host.MemberAsync();
        using var _t = trial;
        (await MineAsync(trial)).Offered.ShouldBeFalse();
        await (await trial.PostAsync(IdentityRoutes.Start)).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");

        using var visitor = Host.NewBrowser();
        (await visitor.Client.GetStringAsync("/privatumas")).ShouldNotContain("id=\"identity\"");
        (await visitor.Client.GetAsync(IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await visitor.PostAsync(IdentityRoutes.Start)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await CompleteAsync(visitor, "a", "1")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await visitor.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await visitor.Client.GetAsync(IdentityRoutes.InventedPage)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_invented_page_is_a_plain_form_and_the_return_page_says_nothing_of_the_answer()
    {
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        var form = WebUtility.HtmlDecode(await member.Client.GetStringAsync(IdentityRoutes.InventedPage + "?state=pavyzdys-1"));
        form.ShouldContain("Tikra tapatybė netvirtinama.");
        form.ShouldContain("name=\"state\" value=\"pavyzdys-1\"");

        using var response = await member.Client.GetAsync(IdentityRoutes.ReturnPage + "?state=pavyzdys-1&code=slaptas-atsakymas");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var page = await response.Content.ReadAsStringAsync();
        var at = page.IndexOf("slaptas-atsakymas", StringComparison.Ordinal);
        at.ShouldBe(-1, at < 0 ? "" : page[Math.Max(0, at - 300)..Math.Min(page.Length, at + 50)]);
        page.ShouldContain("identity-checking");
        page.ShouldContain("action=\"/paskyra/tapatybe\"", customMessage: "the forms every page has still post back to it");
    }

    /// <summary>
    /// Design 6.6: the number of a side's confirmed persons follows nobody. It appears with the night's count, stays as it is while fewer
    /// than the minimum joined or left, and goes when the rest of the side is too small.
    /// </summary>
    [Fact]
    public async Task Confirmed_persons_are_counted_at_night_and_join_and_leave_the_numbers_in_groups()
    {
        await SetAsync("Identity:GroupMinimum", 2);
        await AddBillAsync();
        var members = new List<TestBrowser>();
        for (var i = 0; i < 8; i++)
        {
            members.Add((await Host.MemberAsync()).Browser);
            (await members[i].TakeSideAsync(Bill, "for")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var visitor = Host.NewBrowser();
        async Task<int?> ConfirmedAsync() => (await visitor.RecordAsync(Bill)).Counts.ForConfirmed;
        try
        {
            await ConfirmAsync(members[0]);
            await CountAsync();
            (await ConfirmedAsync()).ShouldBeNull("one alone waits");
            (await Database.ScalarAsync<int?>("SELECT confirmed_for FROM appeals.bill_record WHERE bill_number = @b", ("b", Bill))).ShouldBeNull("and is no number anywhere");

            await ConfirmAsync(members[1]);
            await ConfirmAsync(members[2]);
            (await ConfirmedAsync()).ShouldBeNull("nothing before the night's count");
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(3);
            (await members[0].SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await members[1].SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);

            await ConfirmAsync(members[3]);
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(3, "one who joined changes nothing yet");
            var proposal = (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Bill))).Items.Single();
            (proposal.Supporters, proposal.Confirmed).ShouldBe((2, 2));

            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill));
            html.ShouldContain("iš jų patvirtintų asmenų: 3");
            html.ShouldNotContain("senesnės nei 30 d.", customMessage: "one note under a number, never both");
            html.ShouldContain("2 palaiko · patvirtinti asmenys: 2");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/metodika")).ShouldContain("tik tada, kai jų yra bent 2");
            (await visitor.Client.GetStringAsync("/privatumas")).ShouldContain("id=\"identity\"", customMessage: "design 8.22.3: the notice says what confirming keeps");
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/projektai")).ShouldNotContain("patvirtintų asmenų", customMessage: "a list of bills says nothing of it");

            await RemoveAsync(members[0]);
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(3, "one who left changes nothing yet, with one more who joined");
            await RemoveAsync(members[3]);
            await RemoveAsync(members[1]);
            await CountAsync();
            (await ConfirmedAsync()).ShouldBeNull("two left together, and the one who stays is too few to say");

            foreach (var i in new[] { 0, 1, 3, 4, 5, 6 })
            {
                await ConfirmAsync(members[i]);
            }

            await CountAsync();
            (await ConfirmedAsync()).ShouldBeNull("seven of eight: the one who has not confirmed would show by subtraction");
            (await members[7].SendAsync(HttpMethod.Delete, AppealRoutes.PositionOf(Bill))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(7, "all of the side");
        }
        finally
        {
            members.ForEach(m => m.Dispose());
        }
    }

    [Fact]
    public async Task A_closed_record_keeps_its_confirmed_numbers_and_a_summary_and_the_statistics_say_them()
    {
        await SetAsync("Identity:GroupMinimum", 1);
        await SetAsync("Digest:ThresholdMinimum", 1);
        await AddBillAsync();
        var monday = ReasonsToComeSteps.MondayInWeeks(74); // no other test makes summaries there
        await Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'agenda', now(), now())",
            ("b", Bill), ("d", monday.AddDays(3)));
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        try
        {
            var moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            await ConfirmAsync(member);
            await CountAsync();

            var local = monday.ToDateTime(new TimeOnly(7, 5));
            await using (var scope = Host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<IDigests>()
                    .RunDueAsync(new DateTimeOffset(local, Lt2.SharedKernel.VilniusTime.Zone.GetUtcOffset(local)), CancellationToken.None);
            }

            using var visitor = Host.NewBrowser();
            var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
            (item.ForConfirmed, item.AgainstConfirmed).ShouldBe((null, 1));
            var summary = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            summary.ShouldContain("iš jų patvirtintų asmenų: 1");
            var figures = summary[summary.IndexOf("/seimas/" + Bill, StringComparison.Ordinal)..];
            figures[..figures.IndexOf("split", StringComparison.Ordinal)].ShouldNotContain("senesnės nei 30 d.", customMessage: "nor on the side with too few to say");

            await Database.ExecuteAsync(
                "UPDATE appeals.bill_record SET status = 'closed', closed_at = now(), closed_reason = 'withdrawn', closed_for = 0, closed_for_older_than30days = 0, closed_against = 1, closed_against_older_than30days = 0 WHERE bill_number = @b",
                ("b", Bill));
            await RemoveAsync(member);
            await CountAsync();
            (await visitor.RecordAsync(Bill)).Counts.AgainstConfirmed.ShouldBe(1, "a closed record's numbers stay, as its counts do");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    private async Task CountAsync()
    {
        await using var scope = Host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAppealsMaintenance>().CountConfirmedAsync(TestContext.Current.CancellationToken);
    }

    private sealed class IdentityFactory(DatabaseFixture database) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Demo:Allowed", "true");
            builder.UseSetting("Identity:InventedProvider", "true");
        }
    }
}
