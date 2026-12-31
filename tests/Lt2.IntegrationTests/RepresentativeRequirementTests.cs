using System.Net;
using System.Text.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Comments;
using Lt2.Api.Contracts.Me;
using Lt2.Api.Contracts.Organisations;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 6.2, "Speaking for an organisation", over HTTP: from the day an administrator sets, what speaks for an organisation needs a
/// confirmed identity and a passkey session, taking back needs neither, "off" ends it at once; a representative's passkeys change only in a
/// passkey session or once the confirmed person was shown to be here again.
/// </summary>
public sealed class RepresentativeRequirementTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Setting = "Identity:RepresentativesFrom";
    private const string Bill = "XVP-9882";
    private const string InForce = "2026-01-01";
    private const string IdentityRequired = "representative.identity-required";
    private const string PasskeyRequired = "representative.passkey-required";

    private readonly List<IAsyncDisposable> _settings = [];
    private readonly List<IDisposable> _people = [];
    private TestBrowser _admin = null!;

    private Lt2Factory Host => IdentitySteps.Host(Database);

    public async ValueTask InitializeAsync()
    {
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

        _people.ForEach(p => p.Dispose());
        await Database.ExecuteAsync(
            """
            DELETE FROM identity.person_confirmation; DELETE FROM identity.person_confirmation_attempt;
            DELETE FROM appeals.confirmed_person;
            """);
        await Database.ClearStatementsAsync(Bill);
        await Database.FreeBillAsync(Bill);
        await Database.DeleteBillsAsync(Bill);
    }

    private async Task SetAsync(string key, object value) => _settings.Add(await _admin.WithSettingAsync(key, value));

    private async Task<(TestBrowser Browser, string Email)> MemberAsync()
    {
        var member = await Host.MemberAsync("Tomas Atstovas");
        _people.Add(member.Browser);
        return member;
    }

    private SoftwareAuthenticator Key()
    {
        var key = new SoftwareAuthenticator();
        _people.Add(key);
        return key;
    }

    private async Task<TestBrowser> CodeSessionAsync(string email)
    {
        var browser = await Host.CodeSessionAsync(email);
        _people.Add(browser);
        return browser;
    }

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

    private static async Task OkAsync(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

    private static Task<OrganisationManagementResponse> ManagementAsync(TestBrowser browser, string slug) =>
        browser.GetJsonAsync<OrganisationManagementResponse>(OrganisationRoutes.ManagementOf(slug));

    private Task AddBillAsync() => Database.ExecuteAsync(
        "INSERT INTO parliament.bill (id, number, title) VALUES (gen_random_uuid(), @b, 'Bandomoji pataisa organizacijų atstovams')", ("b", Bill));

    [Fact]
    public async Task Speaking_for_an_organisation_needs_a_confirmed_identity_then_a_passkey_and_taking_back_needs_neither()
    {
        await AddBillAsync();
        await Database.RefreshBillCardsAsync();
        var (member, _) = await MemberAsync();
        var (colleague, _) = await MemberAsync();
        var (newcomer, _) = await MemberAsync();
        var host = OrganisationSteps.NewHost();
        var organisation = await member.RegisterOrganisationAsync(website: "https://" + host);
        var slug = organisation.Slug;
        var statement = await member.PublishStatementAsync(Bill, slug, "for", "Asociacija pritaria pataisai.");
        var comment = await member.CommentOkAsync("statement", statement.Id, "Patikslinimas organizacijos vardu.");
        var other = await member.RegisterOrganisationAsync();
        async Task<string> InviteAsync() => (await (await member.PostAsync(OrganisationRoutes.InvitesOf(slug))).ReadAsync<InviteCreatedResponse>()).Token;
        await OkAsync(colleague.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = await InviteAsync() }));
        var invite = await InviteAsync();
        var colleagueId = (await ManagementAsync(member, slug)).Representatives.Single(r => !r.IsMe).Id;

        // Everything that speaks for the organisation, by somebody who could a moment ago.
        async Task RefusedAsync(string code)
        {
            var changed = new OrganisationRequest { Name = OrganisationSteps.NewName(), Website = "https://" + host };
            (string What, Func<Task<HttpResponseMessage>> Send)[] actions =
            [
                ("register", () => member.PostAsync(OrganisationRoutes.Organisations, new OrganisationRequest { Name = OrganisationSteps.NewName() })),
                ("change", () => member.SendAsync(HttpMethod.Put, OrganisationRoutes.Of(slug), changed)),
                ("code", () => member.PostAsync(OrganisationRoutes.ConfirmationCodeOf(slug), new ConfirmationCodeRequest { Address = "info@" + host })),
                ("confirm", () => member.PostAsync(OrganisationRoutes.ConfirmationOf(slug), new ConfirmationRequest { Code = "123456" })),
                ("invite", () => member.PostAsync(OrganisationRoutes.InvitesOf(slug))),
                ("remove", () => member.SendAsync(HttpMethod.Delete, OrganisationRoutes.RepresentativeOf(slug, colleagueId))),
                ("replace code", () => member.PostAsync(OrganisationRoutes.Of(slug) + "/invitation/replace")),
                ("statement", () => member.PutStatementAsync(Bill, slug, "against", "Asociacija persigalvojo.")),
                ("comment", () => member.CommentAsync("statement", statement.Id, "Dar vienas patikslinimas.")),
                ("edit comment", () => member.SendAsync(HttpMethod.Put, CommentRoutes.OneOf(comment), new CommentRequest { Text = "Pataisytas patikslinimas." })),
            ];
            foreach (var (what, send) in actions)
            {
                (await AnswerAsync(send())).ShouldBe((HttpStatusCode.Forbidden, code), what);
            }

            (await ManagementAsync(member, slug)).Refusal.ShouldBe(code);
            (await member.GetJsonAsync<List<MyBillOrganisationResponse>>(OrganisationRoutes.OnBillOf(Bill) + "/mine")).ShouldAllBe(o => o.Refusal == code);
            (await member.MyCommentsAsync(Bill)).Voices.Single(v => v.TargetId == statement.Id).Refusal.ShouldBe(code);
            (await member.MyIdentityAsync()).RepresentativeRefusal.ShouldBe(code);
        }

        await SetAsync(Setting, InForce);
        await RefusedAsync(IdentityRequired);
        (await AnswerAsync(newcomer.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = invite }))).ShouldBe((HttpStatusCode.Forbidden, IdentityRequired));
        using (var view = await newcomer.PostAsync(OrganisationRoutes.Invite, new InviteTokenRequest { Token = invite }))
        {
            (await view.ReadAsync<InviteResponse>()).Refusal.ShouldBe(IdentityRequired, "said before accepting");
        }

        await member.ConfirmIdentityAsync();
        await RefusedAsync(PasskeyRequired);
        (await ManagementAsync(newcomer, slug)).ShouldSatisfyAllConditions(m => m.IsRepresentative.ShouldBeFalse(), m => m.Refusal.ShouldBeNull(), m => m.RequiredFrom.ShouldBeNull());

        // The first passkey of an account that has none, and the session becomes its own.
        var key = Key();
        await OkAsync(member.AddPasskeyAsync(key));
        await OkAsync(member.PasskeySessionAsync(key));
        (await ManagementAsync(member, slug)).Refusal.ShouldBeNull();
        await member.PublishStatementAsync(Bill, slug, "against", "Asociacija persigalvojo.");
        await OkAsync(member.SendAsync(HttpMethod.Put, CommentRoutes.OneOf(comment), new CommentRequest { Text = "Pataisytas patikslinimas." }));
        await member.RegisterOrganisationAsync();
        await OkAsync(newcomer.SendAsync(HttpMethod.Get, OrganisationRoutes.Organisations));

        // Taking back, by a representative who meets nothing of it.
        await member.ConfirmByDomainAsync(Database, slug, host);
        (await ManagementAsync(colleague, slug)).Refusal.ShouldBe(IdentityRequired);
        await OkAsync(colleague.DeleteCommentAsync(comment));
        await OkAsync(colleague.SendAsync(HttpMethod.Delete, OrganisationRoutes.StatementOf(Bill, slug)));
        await OkAsync(colleague.PostAsync(OrganisationRoutes.Of(slug) + "/leave"));
        await OkAsync(member.PostAsync(OrganisationRoutes.Of(other.Slug) + "/close"));

        // "Off" ends it at once.
        await _admin.SetSettingAsync(Setting, "off");
        (await newcomer.MyIdentityAsync()).ShouldSatisfyAllConditions(m => m.RepresentativesFrom.ShouldBeNull(), m => m.RepresentativeRefusal.ShouldBeNull());
        await OkAsync(newcomer.PostAsync(OrganisationRoutes.AcceptInvite, new InviteTokenRequest { Token = invite }));
        await newcomer.PublishStatementAsync(Bill, slug, "for", "Asociacija vėl pritaria.");
    }

    [Fact]
    public async Task A_day_still_to_come_changes_nothing_but_every_representative_is_told_by_email()
    {
        var (member, email) = await MemberAsync();
        var (stranger, strangerEmail) = await MemberAsync();
        var organisation = await member.RegisterOrganisationAsync();
        var closed = await stranger.RegisterOrganisationAsync();
        await OkAsync(stranger.PostAsync(OrganisationRoutes.Of(closed.Slug) + "/close"));

        await SetAsync(Setting, "2099-02-01");

        (await Database.OrganisationNoticesAsync(email)).ShouldBe(["representatives-from"]);
        (await Database.ScalarAsync<string>("SELECT payload->>'from' FROM notify.outbox WHERE kind = 'email.organisation-notice' AND payload->>'to' = @to", ("to", email))).ShouldBe("2099-02-01");
        (await Database.OrganisationNoticesAsync(strangerEmail)).ShouldNotContain("representatives-from", "a closed organisation has nobody to tell");
        var management = await ManagementAsync(member, organisation.Slug);
        (management.Refusal, management.RequiredFrom).ShouldBe((null, new DateOnly(2099, 2, 1)));
        await member.RegisterOrganisationAsync();

        await _admin.SetSettingAsync(Setting, "2099-02-01");
        await _admin.SetSettingAsync(Setting, "off");
        (await Database.OrganisationNoticesAsync(email)).Count(n => n == "representatives-from").ShouldBe(1, "the same day again and \"off\" tell nobody");
    }

    private static Task<(HttpStatusCode Status, string? Code)> ChangeAsync(TestBrowser administrator, string key, object value) => AnswerAsync(administrator.SendAsync(
        HttpMethod.Put, ApiRoutes.Admin.SettingByKey(key), new UpdateSettingRequest { Value = JsonSerializer.SerializeToElement(value) }));

    [Fact]
    public async Task The_day_and_confirming_are_kept_together()
    {
        (await ChangeAsync(_admin, Setting, "vasario 1 d.")).ShouldBe((HttpStatusCode.BadRequest, "setting.invalid"));
        await SetAsync(Setting, "2099-02-01");
        (await ChangeAsync(_admin, "Identity:Enabled", false)).ShouldBe((HttpStatusCode.Conflict, "setting.identity-in-use"));
        await _admin.SetSettingAsync(Setting, "off");
        await _admin.SetSettingAsync("Identity:Enabled", false);
        (await ChangeAsync(_admin, Setting, "2099-02-01")).ShouldBe((HttpStatusCode.Conflict, "setting.needs-identity"));
        await _admin.SetSettingAsync("Identity:Enabled", true);
    }

    /// <summary>A representative with a confirmed identity and a passkey, the requirement in force; the code session is somebody's with the mailbox alone.</summary>
    private async Task<(TestBrowser Passkey, TestBrowser Code, SoftwareAuthenticator Key, string Email, string Person)> RepresentativeAsync(bool byHand = false)
    {
        var (member, email) = await MemberAsync();
        await member.RegisterOrganisationAsync();
        var person = byHand ? await ConfirmByHandAsync(email) : await member.ConfirmIdentityAsync();
        var key = Key();
        await OkAsync(member.AddPasskeyAsync(key));
        await OkAsync(member.PasskeySessionAsync(key));
        await SetAsync(Setting, InForce);
        return (member, await CodeSessionAsync(email), key, email, person);
    }

    [Fact]
    public async Task A_mailbox_alone_changes_neither_the_passkeys_nor_the_person_of_a_representative()
    {
        var (passkey, code, _, _, _) = await RepresentativeAsync();
        (await code.MeAsync()).PasskeyChange.ShouldBe("locked");
        (await AnswerAsync(code.AddPasskeyAsync(Key()))).ShouldBe((HttpStatusCode.Forbidden, PasskeyRequired));

        await OkAsync(code.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine));
        (await AnswerAsync(code.PostAsync(IdentityRoutes.Start, new IdentityStartRequest()))).ShouldBe((HttpStatusCode.Forbidden, PasskeyRequired));
        (await AnswerAsync(code.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = "passkey" }))).ShouldBe((HttpStatusCode.Conflict, "identity.confirm-first"));

        (await passkey.MeAsync()).PasskeyChange.ShouldBeNull();
        await passkey.ConfirmIdentityAsync();
        await OkAsync(passkey.AddPasskeyAsync(Key()));
        (await passkey.MeAsync()).PasskeyCount.ShouldBe(2, "in a passkey session one is added beside the other");
        (await AnswerAsync(passkey.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = "passkey" }))).ShouldBe((HttpStatusCode.Conflict, "identity.nothing-to-prove"));
        (await AnswerAsync(passkey.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = "passkey-code" }))).Status.ShouldBe(HttpStatusCode.BadRequest);

        // Somebody who represents nobody adds a passkey as before.
        var (member, _) = await MemberAsync();
        await OkAsync(member.AddPasskeyAsync(Key()));
        await OkAsync(member.AddPasskeyAsync(Key()));
    }

    [Fact]
    public async Task The_same_person_shown_again_replaces_a_lost_passkey_and_nobody_else_does()
    {
        var (passkey, code, old, email, person) = await RepresentativeAsync();
        (await AnswerAsync(code.CompleteIdentityAsync(await code.StartIdentityAsync("passkey"), IdentitySteps.NextPerson()))).ShouldBe((HttpStatusCode.Conflict, "identity.other-person"));
        (await AnswerAsync(code.AddPasskeyAsync(Key()))).Code.ShouldBe(PasskeyRequired);

        using (var shown = await code.CompleteIdentityAsync(await code.StartIdentityAsync("passkey"), person))
        {
            (await shown.ReadAsync<IdentityCompleteResponse>()).Purpose.ShouldBe("passkey");
        }

        (await code.MeAsync()).PasskeyChange.ShouldBe("replaces");
        (await AnswerAsync((await CodeSessionAsync(email)).AddPasskeyAsync(Key()))).Code.ShouldBe(PasskeyRequired, "only the session in which the person was shown");

        var lost = Key();
        await OkAsync(code.AddPasskeyAsync(lost));

        var me = await code.MeAsync();
        (me.PasskeyCount, me.PasskeySession, me.PasskeyChange).ShouldBe((1, true, null));
        await code.RegisterOrganisationAsync();
        (await passkey.Client.GetAsync(ApiRoutes.Me.Root)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "the old passkey's session ended");
        using var again = Host.NewBrowser();
        await (await again.SignInWithPasskeyAsync(old)).ShouldBeProblemAsync(HttpStatusCode.BadRequest, "passkey.invalid");
        await OkAsync(again.SignInWithPasskeyAsync(lost));
        using var notice = JsonDocument.Parse((await Database.LatestEmailAsync("email.account-notice", email))!);
        notice.RootElement.GetProperty("notice").GetString().ShouldBe("passkey-replaced");
        (await Database.ScalarAsync<string>("SELECT string_agg(details::text, '') FROM audit.event WHERE target = @u AND action = 'passkey.replaced'", ("u", (await Database.UserIdAsync(email)).ToString())))
            .ShouldNotBeNull().ShouldNotContain(person);
    }

    /// <summary>An administrator who saw the document confirms the account's person, an invented one; the person.</summary>
    private async Task<string> ConfirmByHandAsync(string email)
    {
        var person = IdentitySteps.NextPerson();
        await OkAsync(_admin.PostAsync(ApiRoutes.Admin.ConfirmIdentity, new ConfirmIdentityRequest { Email = email, PersonalCode = person }));
        return person;
    }

    /// <summary>
    /// What was handed out, proven or only started for one person replaces no passkey once another person is confirmed on the account,
    /// whichever way the first confirmation went.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_proof_a_code_and_a_start_end_with_the_confirmation_they_were_about(bool byHand)
    {
        var (passkey, proven, key, email, person) = await RepresentativeAsync(byHand);
        async Task<string> CodeForAsync(string who) =>
            (await (await _admin.PostAsync(ApiRoutes.Admin.PasskeyCode, new PasskeyCodeRequest { Email = email, PersonalCode = who })).ReadAsync<PasskeyCodeResponse>()).Code;
        Task<HttpResponseMessage> UseAsync(TestBrowser browser, string code) => browser.PostAsync(IdentityRoutes.PasskeyCode, new IdentityPasskeyCodeRequest { Code = code });
        await OkAsync(proven.CompleteIdentityAsync(await proven.StartIdentityAsync("passkey"), person));
        (await proven.MeAsync()).PasskeyChange.ShouldBe("replaces");
        var started = await CodeSessionAsync(email);
        var state = await started.StartIdentityAsync("passkey");
        var holder = await CodeSessionAsync(email);
        var code = await CodeForAsync(person);

        await OkAsync(byHand
            ? _admin.PostAsync(ApiRoutes.Admin.RemoveIdentity, new RemoveIdentityRequest { Email = email })
            : passkey.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine));
        var next = await ConfirmByHandAsync(email);

        (await proven.MeAsync()).PasskeyChange.ShouldBe("locked");
        (await AnswerAsync(proven.AddPasskeyAsync(Key()))).ShouldBe((HttpStatusCode.Forbidden, PasskeyRequired));
        (await AnswerAsync(UseAsync(holder, code))).ShouldBe((HttpStatusCode.BadRequest, "identity.passkey-code-invalid"));
        (await AnswerAsync(holder.AddPasskeyAsync(Key()))).ShouldBe((HttpStatusCode.Forbidden, PasskeyRequired));
        (await AnswerAsync(started.CompleteIdentityAsync(state, next))).ShouldBe((HttpStatusCode.BadRequest, "identity.attempt-invalid"));
        (await passkey.MeAsync()).PasskeyCount.ShouldBe(1);
        using (var again = Host.NewBrowser())
        {
            await OkAsync(again.SignInWithPasskeyAsync(key));
        }

        // The person confirmed now replaces it as ever.
        await OkAsync(UseAsync(holder, await CodeForAsync(next)));
        await OkAsync(holder.AddPasskeyAsync(Key()));
        (await holder.MeAsync()).PasskeyCount.ShouldBe(1);
    }

    /// <summary>
    /// Design 6.2: a start for replacing a lost passkey and the removal of the confirmation, at one moment: whichever is first, no start is
    /// left that could still replace a passkey.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_start_sent_while_the_confirmation_is_being_removed_is_ended_or_refused(bool startFirst)
    {
        const string Lock = "lt2.person-confirmations";
        var (passkey, code, _, email, person) = await RepresentativeAsync();
        Task<HttpResponseMessage> StartAsync() => code.PostAsync(IdentityRoutes.Start, new IdentityStartRequest { Purpose = "passkey" });
        Task<HttpResponseMessage> RemoveAsync() => passkey.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine);

        await using var held = await Database.HoldLockAsync(Lock);
        var first = startFirst ? StartAsync() : RemoveAsync();
        await Database.WaitingForLockAsync(Lock, first);
        var second = startFirst ? RemoveAsync() : StartAsync();
        await Database.WaitingForLockAsync(Lock, second, count: 2);
        await held.ReleaseAsync();

        await OkAsync(startFirst ? second : first);
        var starting = startFirst ? first : second;
        if (startFirst)
        {
            using var started = await starting;
            started.StatusCode.ShouldBe(HttpStatusCode.OK);
            var state = Uri.UnescapeDataString(new Uri((await started.ReadAsync<IdentityStartResponse>()).Url).Query["?state=".Length..]);
            await passkey.ConfirmIdentityAsync(person);
            (await AnswerAsync(code.CompleteIdentityAsync(state, person))).ShouldBe((HttpStatusCode.BadRequest, "identity.attempt-invalid"));
        }
        else
        {
            (await AnswerAsync(starting)).ShouldBe((HttpStatusCode.Conflict, "identity.confirm-first"));
        }

        (await Database.ScalarAsync<long>(
            "SELECT count(*) FROM identity.person_confirmation_attempt WHERE user_id = @u AND purpose = 'passkey' AND (used_at IS NULL OR proven_at IS NOT NULL OR session_id IS NOT NULL)",
            ("u", await Database.UserIdAsync(email)))).ShouldBe(0);
    }

    /// <summary>
    /// Design 6.2: the provider answers after the confirmation was removed and the same person confirmed again. The answer belongs to a
    /// recovery that ended with the first confirmation: it proves nothing, the passkeys stay, and a new recovery works.
    /// </summary>
    [Fact]
    public async Task An_answer_that_comes_after_the_confirmation_was_removed_proves_nothing_even_for_the_same_person()
    {
        var (passkey, code, key, _, person) = await RepresentativeAsync();
        var state = await code.StartIdentityAsync("passkey");
        var slow = IdentitySteps.HoldAnswer(person);
        var completing = code.CompleteIdentityAsync(state, person);
        await slow.Asked;

        await OkAsync(passkey.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine));
        await passkey.ConfirmIdentityAsync(person);
        slow.Release();

        (await AnswerAsync(completing)).ShouldBe((HttpStatusCode.BadRequest, "identity.attempt-invalid"));
        (await code.MeAsync()).PasskeyChange.ShouldBe("locked");
        (await AnswerAsync(code.AddPasskeyAsync(Key()))).ShouldBe((HttpStatusCode.Forbidden, PasskeyRequired));
        using (var again = Host.NewBrowser())
        {
            await OkAsync(again.SignInWithPasskeyAsync(key));
        }

        await OkAsync(code.CompleteIdentityAsync(await code.StartIdentityAsync("passkey"), person));
        await OkAsync(code.AddPasskeyAsync(Key()));
        (await code.MeAsync()).PasskeyCount.ShouldBe(1);
    }

    /// <summary>
    /// Design 6.2: two administrators at one moment, one setting the day, one switching confirming off. The changes go one after another,
    /// so the second is refused by what the first left, and only a day that was kept is told to the representatives.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_day_and_switching_confirming_off_sent_together_are_never_both_kept(bool dayFirst)
    {
        var (member, email) = await MemberAsync();
        await member.RegisterOrganisationAsync();
        using var second = await StaffMembers.ActiveAsync(Host, Database, "administrator");
        await SetAsync(Setting, "off"); // put back afterwards
        Task<(HttpStatusCode, string?)> DayAsync() => ChangeAsync(_admin, Setting, "2099-03-01");
        Task<(HttpStatusCode, string?)> OffAsync() => ChangeAsync(second.Browser, "Identity:Enabled", false);

        await using var held = await Database.HoldLockAsync("lt2.settings");
        var first = dayFirst ? DayAsync() : OffAsync();
        await Database.WaitingForLockAsync("lt2.settings", first);
        var other = dayFirst ? OffAsync() : DayAsync();
        await Database.WaitingForLockAsync("lt2.settings", other, count: 2);
        (first.IsCompleted, other.IsCompleted).ShouldBe((false, false), "each waits for its turn before it checks the other's setting");
        await held.ReleaseAsync();

        (await first).ShouldBe((HttpStatusCode.OK, null));
        (await other).ShouldBe((HttpStatusCode.Conflict, dayFirst ? "setting.identity-in-use" : "setting.needs-identity"));
        var settings = await _admin.GetJsonAsync<List<SettingResponse>>(ApiRoutes.Admin.Settings);
        (settings.Single(s => s.Key == Setting).Value.GetString(), settings.Single(s => s.Key == "Identity:Enabled").Value.GetBoolean())
            .ShouldBe(dayFirst ? ("2099-03-01", true) : ("off", false));
        (await Database.OrganisationNoticesAsync(email)).Count(n => n == "representatives-from").ShouldBe(dayFirst ? 1 : 0);
    }

    [Fact]
    public async Task A_proof_is_good_for_ten_minutes()
    {
        var (_, code, _, _, person) = await RepresentativeAsync();
        await OkAsync(code.CompleteIdentityAsync(await code.StartIdentityAsync("passkey"), person));
        await Database.ExecuteAsync("UPDATE identity.person_confirmation_attempt SET proven_at = proven_at - interval '10 minutes'");
        (await code.MeAsync()).PasskeyChange.ShouldBe("locked");
        (await AnswerAsync(code.AddPasskeyAsync(Key()))).Code.ShouldBe(PasskeyRequired);
    }

    [Fact]
    public async Task An_administrator_who_saw_the_document_gives_a_code_that_works_once_and_only_on_that_account()
    {
        var (_, code, _, email, person) = await RepresentativeAsync();
        Task<HttpResponseMessage> AskAsync(TestBrowser browser, string to, string who) =>
            browser.PostAsync(ApiRoutes.Admin.PasskeyCode, new PasskeyCodeRequest { Email = to, PersonalCode = who });
        Task<HttpResponseMessage> UseAsync(TestBrowser browser, string value) => browser.PostAsync(IdentityRoutes.PasskeyCode, new IdentityPasskeyCodeRequest { Code = value });
        async Task<string> CodeAsync() => (await (await AskAsync(_admin, email, person)).ReadAsync<PasskeyCodeResponse>()).Code;

        var (other, otherEmail) = await MemberAsync();
        (await AnswerAsync(AskAsync(_admin, email, IdentitySteps.NextPerson()))).ShouldBe((HttpStatusCode.Conflict, "identity.other-person"));
        (await AnswerAsync(AskAsync(_admin, email, "0"))).ShouldBe((HttpStatusCode.BadRequest, "identity.code-invalid"));
        (await AnswerAsync(AskAsync(_admin, otherEmail, person))).ShouldBe((HttpStatusCode.Conflict, "identity.account-not-confirmed"));
        (await AnswerAsync(AskAsync(_admin, TestData.Email(), person))).ShouldBe((HttpStatusCode.NotFound, "account.not-found"));
        (await AnswerAsync(AskAsync(other, email, person))).Status.ShouldBe(HttpStatusCode.Forbidden);

        var first = await CodeAsync();
        var second = await CodeAsync();
        (await AnswerAsync(UseAsync(code, first))).ShouldBe((HttpStatusCode.BadRequest, "identity.passkey-code-invalid"), "a new code replaces the old");
        (await AnswerAsync(UseAsync(other, second))).ShouldBe((HttpStatusCode.Conflict, "identity.nothing-to-prove"));
        await OkAsync(UseAsync(code, second));
        (await AnswerAsync(UseAsync(code, second))).ShouldBe((HttpStatusCode.BadRequest, "identity.passkey-code-invalid"));
        await OkAsync(code.AddPasskeyAsync(Key()));
        (await code.MeAsync()).PasskeyCount.ShouldBe(1);
        (await Database.ScalarAsync<string>("SELECT actor_role || coalesce(details::text, '') FROM audit.event WHERE target = @u AND action = 'identity.passkey-code' LIMIT 1", ("u", (await Database.UserIdAsync(email)).ToString())))
            .ShouldBe("administrator");
    }

    [Fact]
    public async Task Confirming_and_removing_are_told_to_the_person_by_email()
    {
        var (member, email) = await MemberAsync();
        async Task<string?> NoticeAsync()
        {
            using var notice = JsonDocument.Parse((await Database.LatestEmailAsync("email.account-notice", email))!);
            return notice.RootElement.GetProperty("notice").GetString();
        }

        await member.ConfirmIdentityAsync();
        (await NoticeAsync()).ShouldBe("identity-confirmed-self");
        await OkAsync(member.SendAsync(HttpMethod.Delete, IdentityRoutes.Mine));
        (await NoticeAsync()).ShouldBe("identity-removed-self");
    }

    [Fact]
    public async Task The_pages_show_the_step_in_place_of_what_it_opens()
    {
        var (member, _) = await MemberAsync();
        var organisation = await member.RegisterOrganisationAsync();
        await SetAsync(Setting, InForce);

        var register = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/organizacijos/nauja"));
        register.ShouldContain("Kad veiktumėte organizacijos vardu, patvirtinkite savo tapatybę.");
        register.ShouldContain("href=\"/paskyra/saugumas#identity&tikslas=%2Forganizacijos%2Fnauja\"");
        var profile = WebUtility.HtmlDecode(await member.Client.GetStringAsync("/o/" + organisation.Slug));
        profile.ShouldContain("manage-representing-identity");
        profile.ShouldNotContain("id=\"invite-create\"");
        profile.ShouldNotContain("id=\"edit-profile\"");
        profile.ShouldContain("id=\"close\"", customMessage: "closing stays");
    }
}
