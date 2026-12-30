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

    private Lt2Factory Host => IdentitySteps.Host(Database);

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

    private static async Task RemoveAsync(TestBrowser browser) =>
        (await browser.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    [Fact]
    public async Task A_member_confirms_with_a_person_and_only_a_keyed_hash_of_the_person_is_kept()
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        var before = await member.MyIdentityAsync();
        (before.Offered, before.ConfirmedAt, before.Invented).ShouldBe((true, null, true));

        var person = IdentitySteps.NextPerson();
        await member.ConfirmIdentityAsync(person);

        (await member.MyIdentityAsync()).ConfirmedAt.ShouldNotBeNull();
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

        using var again = await member.PostAsync(IdentityRoutes.Start, new IdentityStartRequest());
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
        var person = IdentitySteps.NextPerson();
        await first.ConfirmIdentityAsync(person);

        using (var refused = await second.CompleteIdentityAsync(await second.StartIdentityAsync(), person))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.other-account");
        }

        (await second.MyIdentityAsync()).ConfirmedAt.ShouldBeNull();
        await RemoveAsync(first);
        await RemoveAsync(first);
        (await first.MyIdentityAsync()).ConfirmedAt.ShouldBeNull();
        (await first.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).VerificationLevel.ShouldBe("email");
        await second.ConfirmIdentityAsync(person);
    }

    [Fact]
    public async Task Someone_under_18_is_refused_and_nothing_is_kept_about_them()
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        using (var refused = await member.CompleteIdentityAsync(await member.StartIdentityAsync(), "9000"))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.underage");
        }

        (await ConfirmByHandAsync(_admin, email, "9000")).ShouldBe((HttpStatusCode.Conflict, "identity.underage"));
        await NothingKeptAsync(email);
        await member.ConfirmIdentityAsync();
    }

    /// <summary>Design 6.2: an administrator who saw the person's document confirms them, with the same rules, and takes back only that.</summary>
    [Fact]
    public async Task An_administrator_confirms_a_person_by_hand_and_takes_back_only_such_a_confirmation()
    {
        var (member, email) = await Host.MemberAsync();
        var (other, otherEmail) = await Host.MemberAsync();
        using var _m = member;
        using var _o = other;
        var person = IdentitySteps.NextPerson();
        await other.ConfirmIdentityAsync();

        (await ConfirmByHandAsync(_admin, email, "0")).ShouldBe((HttpStatusCode.BadRequest, "identity.code-invalid"));
        (await ConfirmByHandAsync(_admin, TestData.Email(), person)).ShouldBe((HttpStatusCode.NotFound, "account.not-found"));
        (await ConfirmByHandAsync(_admin, email, person)).ShouldBe((HttpStatusCode.NoContent, null));

        var mine = await member.MyIdentityAsync();
        (mine.ConfirmedAt is not null, mine.ByAdministrator).ShouldBe((true, true));
        (await member.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).VerificationLevel.ShouldBe("person");
        (await other.MyIdentityAsync()).ByAdministrator.ShouldBeFalse();
        (await NoticeAsync(email)).ShouldBe("identity-confirmed");
        (await Database.LatestEmailAsync("email.account-notice", email))!.ShouldNotContain(person, customMessage: "the email holds no code");
        var user = await Database.UserIdAsync(email);
        (await Database.ScalarAsync<string>("SELECT actor_role || coalesce(details::text, '') FROM audit.event WHERE target = @u AND action = 'identity.confirmed'", ("u", user.ToString())))
            .ShouldBe("administrator", "audited, without the address or the code");

        (await ConfirmByHandAsync(_admin, email, person)).ShouldBe((HttpStatusCode.Conflict, "identity.account-confirmed"));
        (await ConfirmByHandAsync(_admin, email, IdentitySteps.NextPerson())).ShouldBe((HttpStatusCode.Conflict, "identity.account-confirmed"));
        var (third, _) = await Host.MemberAsync();
        using (third)
        {
            using var taken = await third.CompleteIdentityAsync(await third.StartIdentityAsync(), person);
            await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.other-account");
        }

        (await RemoveByHandAsync(_admin, otherEmail)).ShouldBe((HttpStatusCode.Conflict, "identity.not-by-hand"));
        (await other.MyIdentityAsync()).ConfirmedAt.ShouldNotBeNull();
        (await RemoveByHandAsync(_admin, email)).ShouldBe((HttpStatusCode.NoContent, null));
        (await member.MyIdentityAsync()).ConfirmedAt.ShouldBeNull();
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
            (await ConfirmByHandAsync(browser, email, IdentitySteps.NextPerson())).Status.ShouldBe(status);
            (await RemoveByHandAsync(browser, email)).Status.ShouldBe(status);
        }

        await Database.ExecuteAsync(
            "UPDATE identity.session SET passkey_confirmed_at = now() - interval '30 minutes' WHERE user_id = @u", ("u", await Database.UserIdAsync(admin.Email)));
        (await ConfirmByHandAsync(admin.Browser, email, IdentitySteps.NextPerson())).ShouldBe((HttpStatusCode.Forbidden, "passkey.confirmation-required"));
        (await RemoveByHandAsync(admin.Browser, email)).ShouldBe((HttpStatusCode.Forbidden, "passkey.confirmation-required"));

        await SetAsync("Identity:Enabled", false);
        (await ConfirmByHandAsync(_admin, email, IdentitySteps.NextPerson())).ShouldBe((HttpStatusCode.Conflict, "identity.unavailable"));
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

        (await member.MyIdentityAsync()).ShouldSatisfyAllConditions(
            m => m.Offered.ShouldBeFalse(), m => m.Counting.ShouldBeTrue("counted whichever way they confirm"),
            m => m.OnlyByAdministrator.ShouldBeTrue("the page then says how, where it is needed"));
        (await ConfirmByHandAsync(admin, email, "1")).ShouldBe((HttpStatusCode.BadRequest, "identity.code-invalid"));
        (await ConfirmByHandAsync(admin, email, "18001010007")).ShouldBe((HttpStatusCode.NoContent, null));
        var mine = await member.MyIdentityAsync();
        (mine.Offered, mine.ByAdministrator).ShouldBe((false, true));
    }

    /// <summary>
    /// The counts' own list of the confirmed has no key to the account, so a confirmation sent while the account is being deleted waits
    /// for the deletion and then finds nobody. The deletion is stopped after it emptied that list, at the person's invitation codes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_confirmation_sent_while_the_account_is_being_deleted_leaves_nothing_behind(bool byHand)
    {
        var (member, email) = await Host.MemberAsync();
        using var _m = member;
        using var elsewhere = await Host.CodeSessionAsync(email);
        var user = await Database.UserIdAsync(email);
        var state = await elsewhere.StartIdentityAsync();
        var person = IdentitySteps.NextPerson();

        await using var held = await Database.HoldAsync("LOCK TABLE identity.invitation IN SHARE MODE");
        var deleting = member.SendAsync(HttpMethod.Delete, ApiRoutes.Me.Root);
        await Database.WaitingForTableAsync("identity.invitation", deleting);
        deleting.IsCompleted.ShouldBeFalse("the deletion is under way");
        var confirming = byHand ? ConfirmByHandAsync(_admin, email, person) : AnswerAsync(elsewhere.CompleteIdentityAsync(state, person));
        await Database.WaitingForLockAsync("lt2.person-confirmations", confirming);
        await held.ReleaseAsync();

        using (var deleted = await deleting)
        {
            deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent, await deleted.Content.ReadAsStringAsync());
        }

        (await confirming).ShouldBe(byHand ? (HttpStatusCode.NotFound, "account.not-found") : (HttpStatusCode.Unauthorized, "auth.required"));
        (await Database.ScalarAsync<long>(
            "SELECT (SELECT count(*) FROM identity.person_confirmation WHERE user_id = @u) + (SELECT count(*) FROM appeals.confirmed_person WHERE user_id = @u)",
            ("u", user))).ShouldBe(0);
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
        var state = await member.StartIdentityAsync();
        using (var elsewhere = await Host.CodeSessionAsync(email))
        {
            await (await elsewhere.CompleteIdentityAsync(state, IdentitySteps.NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        }

        var (stranger, _) = await Host.MemberAsync();
        using (stranger)
        {
            await (await stranger.CompleteIdentityAsync(state, IdentitySteps.NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        }

        await (await member.CompleteIdentityAsync(state, "ne asmuo")).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.not-confirmed");
        await (await member.CompleteIdentityAsync(state, IdentitySteps.NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");

        var late = await member.StartIdentityAsync();
        await Database.ExecuteAsync("UPDATE identity.person_confirmation_attempt SET expires_at = now() - interval '1 second' WHERE used_at IS NULL");
        await (await member.CompleteIdentityAsync(late, IdentitySteps.NextPerson())).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "identity.attempt-invalid");
        using var empty = await member.CompleteIdentityAsync("", "");
        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await member.MyIdentityAsync()).ConfirmedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Starting_is_limited_per_account_and_for_everyone_together()
    {
        await SetAsync("Identity:StartsPerAccount", 2);
        var (member, _) = await Host.MemberAsync();
        var (other, _) = await Host.MemberAsync();
        using var _m = member;
        using var _o = other;
        await member.StartIdentityAsync();
        await member.StartIdentityAsync();
        await (await member.PostAsync(IdentityRoutes.Start, new IdentityStartRequest())).ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "identity.limit");

        await other.StartIdentityAsync();
        await SetAsync("Identity:StartsPerDay", 3);
        await (await other.PostAsync(IdentityRoutes.Start, new IdentityStartRequest())).ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "identity.limit");
    }

    /// <summary>
    /// Design 6.2 (owner, 2026-12-29): "Profilis" invites to confirm, in the page the server renders too, while the person can and has not;
    /// not an MP's own account, which takes no side.
    /// </summary>
    [Fact]
    public async Task The_profile_invites_who_can_confirm_and_has_not_and_never_an_mps_own_account()
    {
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        (await member.MeAsync()).IdentityInvited.ShouldBeTrue();
        (await member.Client.GetStringAsync("/paskyra")).ShouldContain("id=\"identity-invite\"");

        await using (await _admin.WithSettingAsync("Identity:Enabled", false))
        {
            (await member.MeAsync()).IdentityInvited.ShouldBeFalse("it cannot be confirmed now");
        }

        await member.ConfirmIdentityAsync();
        (await member.MeAsync()).IdentityInvited.ShouldBeFalse();
        (await member.Client.GetStringAsync("/paskyra")).ShouldNotContain("identity-invite");
        (await member.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await member.MeAsync()).IdentityInvited.ShouldBeTrue("the confirmation was removed");

        // The shared host has no provider.
        var (elsewhere, _) = await Factory.MemberAsync();
        using var _e = elsewhere;
        (await elsewhere.MeAsync()).IdentityInvited.ShouldBeFalse();

        using var mp = await Host.MpAccountAsync(MpSteps.Uosyte);
        try
        {
            (await mp.Browser.MeAsync()).IdentityInvited.ShouldBeFalse();
            (await mp.Browser.Client.GetStringAsync("/paskyra")).ShouldNotContain("identity-invite");
        }
        finally
        {
            await mp.Browser.DeleteAccountAsync();
            // The account's last email goes to the official address (design 8.5.2), which the MP mail tests share.
            await Database.ExecuteAsync("DELETE FROM notify.outbox WHERE lower(payload->>'to') = lower(@a)", ("a", MpSteps.Uosyte.Address));
        }
    }

    [Fact]
    public async Task Nothing_is_offered_without_a_provider_or_while_the_setting_is_off_and_a_visitor_gets_nothing()
    {
        // The shared host has no provider: the setting alone offers nothing.
        var (member, _) = await Factory.MemberAsync();
        using var _m = member;
        (await member.MyIdentityAsync()).Offered.ShouldBeFalse();
        await (await member.PostAsync(IdentityRoutes.Start, new IdentityStartRequest())).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");
        await (await member.CompleteIdentityAsync("a", "1")).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");
        (await member.Client.GetAsync(IdentityRoutes.InventedPage)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await SetAsync("Identity:Enabled", false);
        var (trial, _) = await Host.MemberAsync();
        using var _t = trial;
        (await trial.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.Offered.ShouldBeFalse(), m => m.OnlyByAdministrator.ShouldBeFalse());
        await (await trial.PostAsync(IdentityRoutes.Start, new IdentityStartRequest())).ShouldBeProblemAsync(HttpStatusCode.Conflict, "identity.unavailable");

        using var visitor = Host.NewBrowser();
        (await visitor.Client.GetStringAsync("/privatumas")).ShouldNotContain("id=\"identity\"");
        (await visitor.Client.GetAsync(IdentityRoutes.Mine)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await visitor.PostAsync(IdentityRoutes.Start, new IdentityStartRequest())).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await visitor.CompleteIdentityAsync("a", "1")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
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
            await members[0].ConfirmIdentityAsync();
            await CountAsync();
            (await ConfirmedAsync()).ShouldBeNull("one alone waits");
            (await Database.ScalarAsync<int?>("SELECT confirmed_for FROM appeals.bill_record WHERE bill_number = @b", ("b", Bill))).ShouldBeNull("and is no number anywhere");

            await members[1].ConfirmIdentityAsync();
            await members[2].ConfirmIdentityAsync();
            (await ConfirmedAsync()).ShouldBeNull("nothing before the night's count");
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(3);
            (await members[0].SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await members[1].SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);

            await members[3].ConfirmIdentityAsync();
            await CountAsync();
            (await ConfirmedAsync()).ShouldBe(3, "one who joined changes nothing yet");
            var proposal = (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Bill))).Items.Single();
            (proposal.Supporters, proposal.Confirmed).ShouldBe((2, 2));

            var html = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill));
            html.ShouldContain("Iš jų patvirtinti asmenys: 3 ");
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
                await members[i].ConfirmIdentityAsync();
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
        var monday = ReasonsToComeSteps.MondayInWeeks(86); // no other test makes summaries there
        await Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'entry', now(), now())",
            ("b", Bill), ("d", monday.AddDays(3)));
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        try
        {
            var moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            await member.ConfirmIdentityAsync();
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

            await using var off = await _admin.WithSettingAsync("Identity:Enabled", false);
            (await visitor.RecordAsync(Bill)).Counts.AgainstConfirmed.ShouldBeNull("with confirming switched off no page says them");
            (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill)
                .AgainstConfirmed.ShouldBe(1, "but a summary already made keeps what it said");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 6.6: with confirming switched off, no number of confirmed persons is shown or counted: the accounts older than 30 days are
    /// said again, on the bill's page and in a summary made then. Removing one's confirmation stays possible.
    /// </summary>
    [Fact]
    public async Task Switching_confirming_off_takes_the_confirmed_numbers_off_the_bill_its_proposals_and_new_summaries()
    {
        await SetAsync("Identity:GroupMinimum", 1);
        await SetAsync("Digest:ThresholdMinimum", 1);
        await AddBillAsync();
        var monday = ReasonsToComeSteps.MondayInWeeks(76); // no other test makes summaries there
        await Database.ExecuteAsync(
            "INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'entry', now(), now())",
            ("b", Bill), ("d", monday.AddDays(3)));
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        using var visitor = Host.NewBrowser();
        async Task<(int? Side, int? Proposal, string Page)> ShownAsync() => (
            (await visitor.RecordAsync(Bill)).Counts.AgainstConfirmed,
            (await visitor.GetJsonAsync<BillProposalsResponse>(ParliamentRoutes.BillProposalsByNumber(Bill))).Items.Single().Confirmed,
            WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/seimas/" + Bill)));
        try
        {
            var moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            (await member.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);
            await member.ConfirmIdentityAsync();
            await CountAsync();
            var on = await ShownAsync();
            (on.Side, on.Proposal).ShouldBe((1, 1));
            on.Page.ShouldContain("Iš jų patvirtinti asmenys: 1 ");
            on.Page.ShouldContain("patvirtinti asmenys: 1");

            await using (await _admin.WithSettingAsync("Identity:Enabled", false))
            {
                async Task NoneAsync(string when)
                {
                    var off = await ShownAsync();
                    (off.Side, off.Proposal).ShouldBe((null, null), when);
                    off.Page.ShouldNotContain("patvirtinti asmenys", customMessage: when);
                    off.Page.ShouldContain("senesnės nei 30 d.", customMessage: when);
                }

                await NoneAsync("at once");
                await CountAsync();
                await NoneAsync("after the night");

                var local = monday.ToDateTime(new TimeOnly(7, 5));
                await using (var scope = Host.Services.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<IDigests>()
                        .RunDueAsync(new DateTimeOffset(local, Lt2.SharedKernel.VilniusTime.Zone.GetUtcOffset(local)), CancellationToken.None);
                }

                var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
                (item.Against, item.ForConfirmed, item.AgainstConfirmed).ShouldBe((1, null, null));
                var summary = WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
                summary.ShouldNotContain("patvirtintų asmenų");
                summary.ShouldContain("senesnės nei 30 d.");
            }

            (await ShownAsync()).Side.ShouldBe(1, "switched on again, the last count is said again");
            await using (await _admin.WithSettingAsync("Identity:Enabled", false))
            {
                await RemoveAsync(member);
                (await member.MyIdentityAsync()).ConfirmedAt.ShouldBeNull();
            }
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 6.6: the worker is another process than the one the switch is turned in, with a cache of its own. Its count and its summary
    /// follow the switch at once all the same, and a summary that went before keeps what it said.
    /// </summary>
    [Fact]
    public async Task A_worker_that_has_just_read_the_switch_neither_counts_nor_freezes_confirmed_numbers_once_it_is_off()
    {
        await SetAsync("Identity:GroupMinimum", 1);
        await SetAsync("Digest:ThresholdMinimum", 1);
        await SetAsync("Digest:ProposalMinimum", 1);
        await AddBillAsync();
        var (before, after) = (ReasonsToComeSteps.MondayInWeeks(78), ReasonsToComeSteps.MondayInWeeks(87)); // no other test makes summaries there
        Task PlanAsync(DateOnly monday) => Database.ExecuteAsync(
            """
            DELETE FROM parliament.planned_item WHERE bill_number = @b;
            INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source, first_seen, last_seen) VALUES (gen_random_uuid(), @b, @d, 'adoption', 'entry', now(), now());
            """,
            ("b", Bill), ("d", monday.AddDays(3)));
        var (member, _) = await Host.MemberAsync();
        var (second, _) = await Host.MemberAsync();
        using var _m = member;
        using var _s = second;
        using var visitor = Host.NewBrowser();
        await using var worker = Host.WithWebHostBuilder(_ => { });
        async Task WorkAsync(Func<IServiceProvider, Task> work)
        {
            await using var scope = worker.Services.CreateAsyncScope();
            await work(scope.ServiceProvider);
        }

        Task<bool> SwitchAsReadAsync(IServiceProvider services) =>
            services.GetRequiredService<Lt2.SharedKernel.ISettings>().GetAsync(Lt2.SharedKernel.SettingKeys.IdentityEnabled, TestContext.Current.CancellationToken);
        Task CountThereAsync() => WorkAsync(s => s.GetRequiredService<IAppealsMaintenance>().CountConfirmedAsync(TestContext.Current.CancellationToken));
        Task SummariseAsync(DateOnly monday)
        {
            var local = monday.ToDateTime(new TimeOnly(7, 5));
            return WorkAsync(s => s.GetRequiredService<IDigests>()
                .RunDueAsync(new DateTimeOffset(local, Lt2.SharedKernel.VilniusTime.Zone.GetUtcOffset(local)), TestContext.Current.CancellationToken));
        }

        async Task<(int Against, int? Confirmed, int? ProposalConfirmed)> SaidAsync(DateOnly monday)
        {
            var item = (await visitor.GetJsonAsync<List<DigestRunResponse>>(DigestRoutes.DigestOn(monday))).SelectMany(r => r.Items).Single(i => i.BillNumber == Bill);
            return (item.Against, item.AgainstConfirmed, item.Proposals.ShouldNotBeNull().Named.ShouldHaveSingleItem().Confirmed);
        }

        try
        {
            var moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            (await member.SendAsync(HttpMethod.Put, ParliamentRoutes.ProposalSupportOf(Bill, Proposal))).StatusCode.ShouldBe(HttpStatusCode.OK);
            await member.ConfirmIdentityAsync();
            await CountThereAsync();
            await PlanAsync(before);
            await SummariseAsync(before);
            (await SaidAsync(before)).ShouldBe((1, 1, 1));

            // Someone more to count, and the worker has just read that confirming is on.
            (await second.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await second.ConfirmIdentityAsync();
            await PlanAsync(after);
            await WorkAsync(async s => (await SwitchAsReadAsync(s)).ShouldBeTrue());
            await using (await _admin.WithSettingAsync("Identity:Enabled", false))
            {
                await WorkAsync(async s => (await SwitchAsReadAsync(s)).ShouldBeTrue("its cache still says on, or this test shows nothing"));
                await SummariseAsync(after);
                (await SaidAsync(after)).ShouldBe((2, null, null));
                WebUtility.HtmlDecode(await visitor.Client.GetStringAsync("/suvestines/" + after.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                    .ShouldContain("senesnės nei 30 d.");
                (await SaidAsync(before)).ShouldBe((1, 1, 1), "a summary already made keeps what it said");
            }

            // The count's own reading, from a cache that says on again.
            await WorkAsync(s => s.GetRequiredService<Lt2.SharedKernel.ISettings>().GetCommittedAsync(Lt2.SharedKernel.SettingKeys.IdentityEnabled, TestContext.Current.CancellationToken));
            await using (await _admin.WithSettingAsync("Identity:Enabled", false))
            {
                await WorkAsync(async s => (await SwitchAsReadAsync(s)).ShouldBeTrue("its cache still says on, or this test shows nothing"));
                await CountThereAsync();
                (await Database.ScalarAsync<int?>("SELECT confirmed_against FROM appeals.bill_record WHERE bill_number = @b", ("b", Bill))).ShouldBe(1, "nothing was counted anew");
            }

            await CountThereAsync();
            (await Database.ScalarAsync<int?>("SELECT confirmed_against FROM appeals.bill_record WHERE bill_number = @b", ("b", Bill))).ShouldBe(2, "on again, at once too");
        }
        finally
        {
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>
    /// Design 6.6: a prepared summary is still a preview. A bill closed since its preparation stays on the moderators' screen with the
    /// numbers it had then, but never with its confirmed persons: confirming may have been switched off since, or their minimum raised.
    /// </summary>
    [Fact]
    public async Task A_bill_closed_after_a_summary_was_prepared_is_shown_to_moderators_without_its_confirmed_persons()
    {
        await SetAsync("Identity:GroupMinimum", 1);
        await SetAsync("Digest:ThresholdMinimum", 1);
        await AddBillAsync();
        await Database.ForgetPreparedAsync();
        var (gone, coming) = (ReasonsToComeSteps.MondayInWeeks(88), ReasonsToComeSteps.MondayInWeeks(89)); // no other test makes summaries there
        async Task SummariesAsync(DateOnly sitting, DateTimeOffset at)
        {
            await Database.PlanAsync(Bill, sitting);
            await Host.RunDueAsync(at);
        }

        var (member, _) = await Host.MemberAsync();
        var (second, _) = await Host.MemberAsync();
        using var _m = member;
        using var _s = second;
        try
        {
            var moderator = (await StaffMembers.SharedAsync(Host, Database, "moderator")).Browser;
            async Task<DigestReviewItemResponse> ShownAsync(DateOnly monday) =>
                (await moderator.GetJsonAsync<DigestModerationResponse>(DigestRoutes.Moderation)).Runs.Single(r => r.RunDate == monday).Items.Single(i => i.BillNumber == Bill);
            await Database.PrepareBillAsync(member, moderator, Bill, "against", threshold: 1);
            await member.ConfirmIdentityAsync();
            await CountAsync();
            await SummariesAsync(gone.AddDays(3), MpSendingSteps.At(gone, 7, 5));
            (await second.TakeSideAsync(Bill, "against")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
            await second.ConfirmIdentityAsync();
            await CountAsync();
            await SummariesAsync(coming.AddDays(3), MpSendingSteps.At(coming.AddDays(-1), 7, 5));
            var open = await ShownAsync(coming);
            (open.Gone, open.Against, open.AgainstConfirmed).ShouldBe((false, 2, 2));

            await Database.ExecuteAsync(
                "UPDATE appeals.bill_record SET status = 'closed', closed_at = now(), closed_reason = 'withdrawn', closed_for = 0, closed_for_older_than30days = 0, closed_against = 2, closed_against_older_than30days = 0 WHERE bill_number = @b",
                ("b", Bill));
            async Task NotSaidAsync(string when)
            {
                var item = await ShownAsync(coming);
                (item.Gone, item.Against, item.ForConfirmed, item.AgainstConfirmed).ShouldBe((true, 2, null, null), when);
                (await ShownAsync(gone)).AgainstConfirmed.ShouldBe(1, "a summary that went keeps what it said");
            }

            await using (await _admin.WithSettingAsync("Identity:GroupMinimum", 50))
            {
                await NotSaidAsync("two are fewer than the minimum now");
            }

            await using (await _admin.WithSettingAsync("Identity:Enabled", false))
            {
                await NotSaidAsync("confirming is switched off");
            }
        }
        finally
        {
            await Database.ForgetPreparedAsync();
            await Database.ExecuteAsync("DELETE FROM parliament.planned_item WHERE bill_number = @b", ("b", Bill));
        }
    }

    /// <summary>Design 6.6: what the account's part says of the counting follows the setting, whichever way the person was confirmed.</summary>
    [Fact]
    public async Task The_account_is_told_whether_confirmed_persons_are_counted()
    {
        var (member, _) = await Host.MemberAsync();
        using var _m = member;
        await member.ConfirmIdentityAsync();
        (await member.MyIdentityAsync()).Counting.ShouldBeTrue();
        await using (await _admin.WithSettingAsync("Identity:Enabled", false))
        {
            var off = await member.MyIdentityAsync();
            (off.Counting, off.Offered, off.ConfirmedAt is null).ShouldBe((false, false, false));
        }
    }

    private async Task CountAsync()
    {
        await using var scope = Host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAppealsMaintenance>().CountConfirmedAsync(TestContext.Current.CancellationToken);
    }
}
