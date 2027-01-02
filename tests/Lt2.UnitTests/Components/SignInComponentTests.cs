using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// The sign-in and signed-in pages show a note only when something happened, and then the localized text, never a
/// variable name. Rendered with bUnit against fake API clients, so no server or browser is needed.
/// </summary>
public sealed class SignInComponentTests : BunitContext
{
    private const string Email = "ruta.mockute@pavyzdys.test";

    private readonly FakeAuthApi _auth = new();
    private readonly FakeMeApi _me = new();
    private readonly BunitAuthorizationContext _authorization;
    private readonly ApiFake _profiles;
    private readonly HeaderName _header = new();

    public SignInComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        Services.AddSingleton<IAuthApi>(_auth);
        Services.AddSingleton<IMeApi>(_me);
        Services.AddSingleton<Lt2.Api.Contracts.Follows.IFollowsApi>(new NoFollowsApi());
        // The consent dialog tells the page's bill state (MyBillState); nothing of a bill is read on these pages.
        Services.AddSingleton(System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Appeals.IAppealsApi, ApiFake>());
        Services.AddSingleton(System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Appeals.IModerationApi, ApiFake>());

        // Design 8.24: how often emails come, beside the switches: the default.
        var frequency = System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Follows.INoticeFrequencyApi, ApiFake>();
        ((ApiFake)(object)frequency).On("GetAsync", ApiResult<Lt2.Api.Contracts.Follows.NoticeFrequencyResponse>.Ok(new("immediate")));
        Services.AddSingleton(frequency);

        // Design 8.34: phone notifications, offered and turned on nowhere.
        var phones = System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Follows.IPhoneNoticesApi, ApiFake>();
        ((ApiFake)(object)phones).On("GetAsync", ApiResult<Lt2.Api.Contracts.Follows.PhoneNoticesResponse>.Ok(new("key", [])));
        Services.AddSingleton(phones);

        // Design 6.2: confirming one's identity, not offered.
        var identity = System.Reflection.DispatchProxy.Create<IIdentityConfirmationApi, ApiFake>();
        ((ApiFake)(object)identity).On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new(false, null, false)));
        Services.AddSingleton(identity);

        // "Mano organizacijos" on the account page (design 8.14.14): none.
        var organisations = System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Organisations.IOrganisationsApi, ApiFake>();
        ((ApiFake)(object)organisations).On("GetMineAsync", Lt2.Api.Contracts.ApiResult<IReadOnlyList<Lt2.Api.Contracts.Organisations.MyOrganisationResponse>>.Ok([]));
        Services.AddSingleton(organisations);

        // Design 8.5: the account page's MP part asks nothing of an account with neither offer nor link.
        Services.AddSingleton(System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Mps.IMpApi, ApiFake>());

        // Design 8.19.4: and nothing of the summaries' choice, which only a linked account in a passkey session reads.
        Services.AddSingleton(System.Reflection.DispatchProxy.Create<Lt2.Api.Contracts.Digests.IMpMailApi, ApiFake>());

        // Design 8.25: the "Profilis" screen's "Apie mane" and "Viešas profilis": a member without a public profile.
        var profiles = System.Reflection.DispatchProxy.Create<IProfilesApi, ApiFake>();
        _profiles = (ApiFake)(object)profiles;
        Services.AddSingleton<IPageAccount>(_header);
        _profiles.On("GetMineAsync", ApiResult<MyProfileResponse>.Ok(Form));
        Services.AddSingleton(profiles);
        _authorization = AddAuthorization();
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    /// <summary>A signed-in browser whose account is <paramref name="account"/>.</summary>
    private void SignedIn(MeResponse account)
    {
        _me.Account = account;
        _authorization.SetAuthorized(account.Email);
    }

    [Fact]
    public void A_visitor_who_is_not_signed_in_does_not_cause_a_failed_request()
    {
        Render<SignInFlow>();
        _me.GetCalls.ShouldBe(0, "asking /api/v1/me would answer 401, which the browser logs as an error");
    }

    [Fact]
    public void While_only_prerendered_the_form_cannot_be_used()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var page = Render<SignInFlow>();

        page.Find("#email").HasAttribute("disabled").ShouldBeTrue();
        page.FindAll("form button[type=submit]").ShouldAllBe(b => b.HasAttribute("disabled"));
    }

    [Fact]
    public void Visitors_without_javascript_are_told_why_the_form_does_not_work()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var page = Render<SignInFlow>();

        var note = page.Find("noscript .note");
        note.TextContent.ShouldBe(Text("NoScript"));
        note.TextContent.ShouldContain("JavaScript");
        note.HasAttribute("role").ShouldBeFalse("it is static text, not an alert about something that happened");
    }

    [Fact]
    public void Once_interactive_the_form_can_be_used()
    {
        var page = Render<SignInFlow>();

        page.Find("#email").HasAttribute("disabled").ShouldBeFalse();
        page.FindAll("form button[type=submit]").ShouldAllBe(b => !b.HasAttribute("disabled"));
    }

    private string Text(string key)
    {
        var text = Services.GetRequiredService<IStringLocalizer<UiText>>()[key];
        text.ResourceNotFound.ShouldBeFalse(key);
        return text.Value;
    }

    [Fact]
    public void No_note_is_shown_before_anything_happened()
    {
        var page = Render<SignInFlow>();

        page.FindAll(".note[role]").ShouldBeEmpty();
        page.Markup.ShouldNotContain("_message");
        page.Markup.ShouldNotContain("_info");
    }

    [Fact]
    public void No_note_is_shown_on_the_code_step_either()
    {
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();
        page.Find("#code").ShouldNotBeNull();
        page.FindAll(".note[role]").ShouldBeEmpty();
    }

    private static readonly ApiProblem BotCheckRefused = new() { Status = 400, Code = "bot-check.failed", Detail = "Nepavyko patikrinti." };

    /// <summary>Design 6.4: the script's work starts when the form is shown, and its solution travels with the request.</summary>
    [Fact]
    public void A_code_request_carries_the_solution_the_script_prepared_while_the_form_was_shown()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        var asked = new List<RequestCodeRequest>();
        _auth.RequestCode = request => { asked.Add(request); return Task.FromResult(CodeSent); };
        var page = Render<SignInFlow>();
        module.VerifyInvoke("prepare");

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement("#code");
        asked.ShouldHaveSingleItem().BotCheck.ShouldBe("SOLVED");
        asked[0].Email.ShouldBe(Email);
        module.Invocations["prepare"].Count.ShouldBe(2, "and the next one is prepared at once, for asking again");
    }

    [Fact]
    public void On_a_trial_site_without_email_a_new_address_signed_in_loads_the_page_again_with_no_code_asked()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        _auth.RequestCode = _ => Task.FromResult(ApiResult<RequestCodeResponse>.Ok(new RequestCodeResponse(SignedIn: true, AccountChanged: false)));
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        var navigation = Services.GetRequiredService<BunitNavigationManager>();
        page.WaitForAssertion(() => navigation.History.ShouldHaveSingleItem().Options.ForceLoad.ShouldBeTrue("the new session's antiforgery token comes with the load"));
        page.FindAll("#code").ShouldBeEmpty("no code is asked for");
    }

    [Fact]
    public void A_pending_account_whose_address_is_not_proven_is_not_told_that_it_is()
    {
        SignedIn(FakeMeApi.Pending with { VerificationLevel = "none", EmailProven = false });
        var page = Render<SignInFlow>();

        page.Find("#complete-unproven").TextContent.ShouldContain(Text("Complete.Unproven.Before"), Case.Sensitive);
        page.Markup.ShouldNotContain(Text("Complete.Confirmed.After"));
        page.Find("#registration-steps .label").TextContent.ShouldBe("2 žingsnis iš 2", "no email to open");
    }

    [Fact]
    public void An_account_with_no_proven_address_and_no_passkey_is_told_on_every_screen_that_a_passkey_is_the_way_back_in()
    {
        var me = new MeResponse { Email = Email, RegistrationComplete = true, VerificationLevel = "none", Roles = ["member"] };

        var header = Render<AccountHeader>(p => p.Add(h => h.Me, me).Add(h => h.Current, AccountScreens.Profile));

        header.Find("#passkey-needed").TextContent.ShouldContain(Text("Hello.PasskeyNeeded"), Case.Sensitive);
        header.Find("#passkey-needed-link").GetAttribute("href").ShouldBe("/paskyra/saugumas#passkeys");
        Render<AccountHeader>(p => p.Add(h => h.Me, me with { PasskeyCount = 1 }).Add(h => h.Current, AccountScreens.Profile))
            .FindAll("#passkey-needed").ShouldBeEmpty("a passkey is there");
        Render<AccountHeader>(p => p.Add(h => h.Me, me with { VerificationLevel = "email", EmailProven = true }).Add(h => h.Current, AccountScreens.Profile))
            .FindAll("#passkey-needed").ShouldBeEmpty("codes reach a proven address");
        Render<AccountHeader>(p => p.Add(h => h.Me, me with { VerificationLevel = "person" }).Add(h => h.Current, AccountScreens.Profile))
            .FindAll("#passkey-needed").Count.ShouldBe(1, "a confirmed identity is no way back in");
    }

    [Fact]
    public void Asking_for_the_code_again_carries_a_solution_as_well()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        var asked = new List<RequestCodeRequest>();
        _auth.RequestCode = request => { asked.Add(request); return Task.FromResult(CodeSent); };
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();
        page.WaitForElement("#code");

        page.FindAll("button.linkish").Single(b => b.TextContent == Text("Code.Resend")).Click();

        page.WaitForAssertion(() => asked.Count.ShouldBe(2));
        asked.ShouldAllBe(r => r.BotCheck == "SOLVED");
    }

    [Fact]
    public void A_refusal_of_the_proof_alone_is_answered_once_more_with_a_new_one_without_a_word()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        var calls = 0;
        _auth.RequestCode = _ => Task.FromResult(++calls == 1 ? ApiResult<RequestCodeResponse>.Fail(BotCheckRefused) : CodeSent);
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement("#code");
        calls.ShouldBe(2);
        module.Invocations["take"].Count.ShouldBe(2, "the second try takes a new solution");
        page.FindAll(".note[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void A_proof_refused_twice_is_told_to_the_person_and_not_tried_a_third_time()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        var calls = 0;
        _auth.RequestCode = _ => { calls++; return Task.FromResult(ApiResult<RequestCodeResponse>.Fail(BotCheckRefused)); };
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(BotCheckRefused.Detail);
        calls.ShouldBe(2);
    }

    [Fact]
    public void Another_refusal_is_not_answered_with_a_second_try()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        module.Setup<string?>("take", _ => true).SetResult("SOLVED");
        var calls = 0;
        _auth.RequestCode = _ => { calls++; return Task.FromResult(ApiResult<RequestCodeResponse>.Fail(new ApiProblem { Status = 429, Code = "rate-limited", Detail = "Per daug." })); };
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement(".note[role=alert]");
        calls.ShouldBe(1);
    }

    [Fact]
    public void A_status_line_shows_only_when_the_work_takes_longer_than_a_moment_and_is_gone_afterwards()
    {
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetVoidResult();
        var take = module.Setup<string?>("take", _ => true);
        var asked = new List<RequestCodeRequest>();
        _auth.RequestCode = request => { asked.Add(request); return Task.FromResult(CodeSent); };
        var page = Render<SignInFlow>();
        page.FindAll(".note--quiet").ShouldBeEmpty("nothing is said before the button is pressed");

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.Find(".note--quiet").TextContent.ShouldBe(Text("BotCheck.Working")), TimeSpan.FromSeconds(3));
        asked.ShouldBeEmpty("the request waits for the work");
        take.SetResult("LATE");

        page.WaitForElement("#code");
        asked.ShouldHaveSingleItem().BotCheck.ShouldBe("LATE");
        page.FindAll(".note--quiet").ShouldBeEmpty();
    }

    [Fact]
    public void Without_the_script_the_request_goes_without_a_solution_and_the_servers_refusal_is_what_the_person_reads()
    {
        // The module cannot be loaded (blocked, old browser): no solution, no crash.
        var module = JSInterop.SetupModule("./js/lt2-botcheck.js");
        module.SetupVoid("prepare", _ => true).SetException(new Microsoft.JSInterop.JSException("no crypto.subtle"));
        module.Setup<string?>("take", _ => true).SetException(new Microsoft.JSInterop.JSException("no crypto.subtle"));
        var asked = new List<RequestCodeRequest>();
        _auth.RequestCode = request => { asked.Add(request); return Task.FromResult(ApiResult<RequestCodeResponse>.Fail(BotCheckRefused)); };
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(BotCheckRefused.Detail);
        asked.ShouldAllBe(r => r.BotCheck == null);
    }

    [Fact]
    public void A_request_that_cannot_reach_the_server_shows_the_network_error()
    {
        _auth.RequestCode = _ => throw new HttpRequestException("offline");
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        var note = page.WaitForElement(".note[role=alert]");
        note.TextContent.ShouldBe(Text("Error.Network"));
        page.FindAll(".note--quiet").ShouldBeEmpty();
    }

    [Fact]
    public void A_refused_request_shows_the_servers_explanation()
    {
        const string detail = "Per daug bandymų. Palaukite ir bandykite vėliau.";
        _auth.RequestCode = _ => Task.FromResult(ApiResult<RequestCodeResponse>.Fail(new ApiProblem { Status = 429, Code = "rate-limited", Detail = detail }));
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(detail);
    }

    [Fact]
    public void Resending_the_code_confirms_it_quietly()
    {
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.FindAll("button.linkish")[0].Click();

        page.WaitForElement(".note--quiet").TextContent.ShouldBe(Text("Code.Resent"));
        page.FindAll(".note[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    public void The_signed_in_page_shows_no_note_until_an_action_fails()
    {
        _me.Sessions =
        [
            new SessionResponse { Id = Guid.NewGuid(), Method = "otp", IsCurrent = true },
            new SessionResponse { Id = Guid.NewGuid(), Method = "otp", IsCurrent = false },
        ];
        SignedIn(FakeMeApi.Member);
        var page = Render<AccountSecurity>();
        page.WaitForElement("#hello-title").TextContent.ShouldBe("Sveiki, Rūta M.!");
        page.FindAll(".note[role]").ShouldBeEmpty();
        page.Markup.ShouldNotContain("_message");

        _me.EndSession = _ => throw new HttpRequestException("offline");
        page.Find(".rows__side button").Click();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(Text("Error.Network"));
    }

    /// <summary>Design 6.2: one form for both, so it asks for the address alone and never says which of the two it is.</summary>
    [Fact]
    public void The_one_form_asks_only_for_the_address_and_says_a_new_account_needs_a_code_at_the_last_step()
    {
        var page = Render<SignInFlow>();

        page.Find("#form-title").TextContent.ShouldBe("Prisijunkite arba registruokitės");
        page.FindAll("form input").ShouldHaveSingleItem().Id.ShouldBe("email");
        page.Find("button[type=submit]").TextContent.ShouldBe("Tęsti");
        page.Find("#invitation-needed").TextContent.ShouldBe(Text("Invitation.Later"));
        page.FindAll("#registration-steps").ShouldBeEmpty("a member who signs in takes no such steps");
    }

    [Fact]
    public void While_registering_needs_no_invitation_the_form_says_nothing_of_one()
    {
        _auth.InvitationRequired = false;
        Render<SignInFlow>().Markup.ShouldNotContain("kviet", Case.Insensitive);
    }

    [Fact]
    public void The_code_step_is_the_same_for_everyone_and_says_what_is_left_without_an_account()
    {
        var page = Render<SignInFlow>(p => p.Add(f => f.Email, Email));

        page.Find("#form-title").TextContent.ShouldBe("Kodas iš laiško");
        page.Markup.ShouldContain("r•••@pavyzdys.test");
        page.Find("#code-next").TextContent.ShouldBe(Text("Code.Next"));
        page.FindAll("#registration-steps").ShouldBeEmpty("a numbered step would tell whose address it is");
        page.FindAll("#code-official-address").ShouldBeEmpty();
        page.Find("#code-change-email").GetAttribute("href").ShouldBe("/prisijungti");
        page.Find("#code-change-email").GetAttribute("data-enhance-nav").ShouldBe("false");
        _auth.Asked.ShouldBeEmpty("the page's own form has asked for the code already");
    }

    [Fact]
    public void An_address_at_the_Seimas_is_told_that_a_link_may_come_in_place_of_the_code()
    {
        var page = Render<SignInFlow>(p => p.Add(f => f.Email, "jonas.petraitis@lrs.lt"));
        page.Find("#code-official-address").TextContent.ShouldBe(Text("Code.OfficialAddress"));
    }

    [Fact]
    public void The_sign_in_pages_passkey_part_is_only_the_passkey()
    {
        var page = Render<SignInFlow>(p => p.Add(f => f.PasskeyOnly, true));

        page.FindAll("form").ShouldBeEmpty();
        page.FindAll("#email").ShouldBeEmpty();
        page.FindAll("button").ShouldHaveSingleItem().TextContent.ShouldBe(Text("SignIn.Passkey"));
    }

    /// <summary>Design 6.2: the passkey picked in the offer the sign-in page makes as it opens signs in with nothing more to press.</summary>
    [Fact]
    public void A_passkey_picked_as_the_page_opens_signs_in_at_once()
    {
        var module = JSInterop.SetupModule("./js/passkeys.js");
        var offered = module.Setup<string?>("offered");
        _me.Account = FakeMeApi.Member;
        var navigation = Services.GetRequiredService<BunitNavigationManager>();
        var page = Render<SignInFlow>(p => p.Add(f => f.PasskeyOnly, true));
        page.Find("#passkey-button").HasAttribute("disabled").ShouldBeFalse("the button works while the offer waits");
        navigation.History.ShouldBeEmpty();

        offered.SetResult("{\"id\":\"x\"}");

        page.WaitForAssertion(() => navigation.History.ShouldHaveSingleItem().Options.ForceLoad.ShouldBeTrue());
        new Uri(navigation.Uri).AbsolutePath.ShouldBe("/");
        module.VerifyNotInvoke("get");
    }

    /// <summary>Design 6.2: a passkey picked after the page was left is another visit's; the page that is gone does nothing with it.</summary>
    [Fact]
    public async Task A_page_that_was_left_signs_nobody_in()
    {
        var module = JSInterop.SetupModule("./js/passkeys.js");
        var offered = module.Setup<string?>("offered");
        var signIns = 0;
        _auth.PasskeySignIn = () =>
        {
            signIns++;
            return Task.FromResult(ApiResult<SignInResponse>.Ok(new SignInResponse(false)));
        };
        Render<SignInFlow>(p => p.Add(f => f.PasskeyOnly, true));
        module.VerifyInvoke("offered", 1);

        await DisposeComponentsAsync();
        offered.SetResult("{\"id\":\"x\"}");
        await Task.Delay(100); // longer than the page would take to sign in

        signIns.ShouldBe(0);
        Services.GetRequiredService<BunitNavigationManager>().History.ShouldBeEmpty();
    }

    /// <summary>
    /// Design 6.2, 8.21: activating a staff role ends the sessions of the passkeys it removes, and the header gets the staff menu:
    /// the list and the server's part of the page are read again, and the message stays.
    /// </summary>
    [Fact]
    public void Activating_a_staff_role_reads_the_sessions_and_the_page_again()
    {
        SignedIn(FakeMeApi.Member with { AwaitingActivation = true });
        var own = new SessionResponse { Id = Guid.NewGuid(), Device = "Chrome", Method = "passkey", IsCurrent = true };
        var other = own with { Id = Guid.NewGuid(), Device = "Firefox", IsCurrent = false };
        _me.Sessions = [own, other];
        _me.Activate = _ =>
        {
            _me.Account = _me.Account! with { AwaitingActivation = false, ActiveStaffRoles = ["moderator"] };
            _me.Sessions = [own];
            return Task.FromResult(ApiResult.Ok());
        };
        var navigation = Services.GetRequiredService<BunitNavigationManager>();
        var page = Render<AccountSecurity>();
        page.Markup.ShouldContain("Firefox");

        page.Find("#activation-code").Input("ABCD-EFGH-JKMN-PQRS");
        page.Find("form:has(#activation-code)").Submit();

        page.WaitForAssertion(() => page.FindAll("#activation-code").ShouldBeEmpty());
        page.Markup.ShouldNotContain("Firefox");
        page.Markup.ShouldContain("Chrome");
        page.Markup.ShouldContain(Text("Activation.Done"));
        navigation.History.ShouldHaveSingleItem("the page's own part is read again").Uri.ShouldBe(navigation.Uri);
    }

    /// <summary>Design 8.21: without a display name the greeting and the header show the address, so both follow a changed one.</summary>
    [Theory]
    [InlineData(null, "ruta.nauja@pavyzdys.test")]
    [InlineData("Rūta M.", "Rūta M.")]
    public void A_changed_address_is_in_the_greeting_and_the_header_unless_the_account_has_a_name(string? name, string shown)
    {
        SignedIn(FakeMeApi.Member with { DisplayName = name, PasskeyCount = 1, PasskeySession = true, PasskeyProvesEmailChange = true });
        var page = Render<AccountSecurity>();
        page.WaitForElement("#email-change-open").Click();
        page.Find("#email-new").Input("ruta.nauja@pavyzdys.test");
        page.Find("#email-change-form").Submit();
        page.WaitForElement("#email-code").Input("123456");
        page.Find("#email-confirm-form").Submit();

        page.WaitForAssertion(() => _header.Names.ShouldBe([shown]));
        page.Find("#hello-title").TextContent.ShouldBe($"Sveiki, {shown}!");
    }

    /// <summary>
    /// Design 6.2: the offer's challenge ends after five minutes or when another tab asks for one; the person has chosen the
    /// passkey, so the page asks for it again itself, once, and only then says that it did not work.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_picked_passkey_refused_for_its_old_challenge_is_asked_for_again_once(bool works)
    {
        const string invalid = "Prieigos rakto patikrinti nepavyko.";
        var module = JSInterop.SetupModule("./js/passkeys.js");
        module.Setup<string?>("offered").SetResult("{\"id\":\"old\"}");
        module.Setup<bool>("isSupported").SetResult(true);
        module.Setup<string>("get", _ => true).SetResult("{\"id\":\"new\"}");
        var signIns = 0;
        _auth.PasskeySignIn = () => Task.FromResult(++signIns > 1 && works
            ? ApiResult<SignInResponse>.Ok(new SignInResponse(false))
            : ApiResult<SignInResponse>.Fail(new ApiProblem { Status = 400, Code = "passkey.invalid", Detail = invalid }));
        _me.Account = FakeMeApi.Member;
        var navigation = Services.GetRequiredService<BunitNavigationManager>();

        var page = Render<SignInFlow>(p => p.Add(f => f.PasskeyOnly, true));

        if (works)
        {
            page.WaitForAssertion(() => navigation.History.ShouldHaveSingleItem());
            page.FindAll(".note[role=alert]").ShouldBeEmpty();
        }
        else
        {
            page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(invalid);
            navigation.History.ShouldBeEmpty();
        }

        signIns.ShouldBe(2);
        module.VerifyInvoke("get", 1);
    }

    [Fact]
    public void A_links_code_goes_with_the_request_and_when_the_code_is_asked_for_again()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", "lt2.invitation-code").SetResult("ABCD-EFGH");
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();
        page.WaitForElement("#code");
        page.FindAll("button.linkish").Single(b => b.TextContent == Text("Code.Resend")).Click();

        page.WaitForAssertion(() => _auth.Asked.Count.ShouldBe(2));
        _auth.Asked.ShouldAllBe(r => r.InvitationCode == "ABCD-EFGH");
    }

    /// <summary>A link's code longer than any code can be: nobody typed it here, so it is forgotten and stops nobody.</summary>
    [Fact]
    public void An_overlong_code_never_stops_the_request()
    {
        Overlong();
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement("#code");
        _auth.Asked.ShouldHaveSingleItem().InvitationCode.ShouldBeNull();
        JSInterop.Invocations.ShouldContain(i => i.Identifier == "sessionStorage.removeItem" && i.Arguments.Contains("lt2.invitation-code"));
    }

    [Fact]
    public void An_overlong_code_never_stops_the_completion()
    {
        SignedIn(FakeMeApi.Pending);
        Overlong();
        var page = Render<SignInFlow>();

        page.Find("#reg-age").Change(true);
        page.Find("#reg-terms").Change(true);
        page.Find("form").Submit();

        page.WaitForAssertion(() => _me.Completions.ShouldHaveSingleItem().InvitationCode.ShouldBeNull());
        JSInterop.Invocations.ShouldContain(i => i.Identifier == "sessionStorage.removeItem" && i.Arguments.Contains("lt2.invitation-code"));
    }

    /// <summary>A code of 65 characters, one more than fits, in this tab's storage.</summary>
    private void Overlong() => JSInterop.Setup<string?>("sessionStorage.getItem", "lt2.invitation-code").SetResult(new string('A', 65));

    /// <summary>Design 6.2: a registration that holds no invitation is asked for its code with the name, not refused first.</summary>
    [Fact]
    public void A_pending_account_that_needs_an_invitation_is_asked_for_its_code_with_the_name()
    {
        SignedIn(FakeMeApi.Pending with { InvitationNeeded = true });
        var page = Render<SignInFlow>();

        page.Find("#complete-invite-hint").TextContent.ShouldBe(Text("Invitation.Hint"));
        page.Find("#complete-invite").Input("BANDYMAS-2026");
        page.Find("#reg-age").Change(true);
        page.Find("#reg-terms").Change(true);
        page.Find("form").Submit();

        page.WaitForAssertion(() => _me.Completions.ShouldHaveSingleItem().InvitationCode.ShouldBe("BANDYMAS-2026"));
    }

    [Fact]
    public void A_code_this_tab_keeps_fills_the_field_and_an_office_invitation_needs_none()
    {
        SignedIn(FakeMeApi.Pending with { InvitationNeeded = true });
        JSInterop.Setup<string?>("sessionStorage.getItem", "lt2.invitation-code").SetResult("ABCD-EFGH");

        Render<SignInFlow>().Find("#complete-invite").GetAttribute("value").ShouldBe("ABCD-EFGH");
        Render<SignInFlow>(p => p.Add(f => f.ReturnTo, "/seimo-narys/biuras#K7QM-2XRA").Add(f => f.OfficeInvitation, "K7QM2XRA"))
            .FindAll("#complete-invite").ShouldBeEmpty();
    }

    [Fact]
    public void The_own_invitation_shows_a_code_to_type_only_while_the_form_asks_for_one()
    {
        Render<MyInvitationCode>().Find("#invite-code").TextContent.ShouldBe("ABCD-EFGH");

        _me.InvitationNeeded = false;
        var open = Render<MyInvitationCode>();
        open.FindAll("#invite-code").ShouldBeEmpty();
        open.Find("#invite-link").TextContent.ShouldEndWith("/prisijungti#kodas=ABCD-EFGH");
        open.Markup.ShouldNotContain("įvesti ir ranka");
    }

    [Fact]
    public void The_own_invitation_that_could_not_be_read_says_so_under_its_heading()
    {
        _me.InvitationProblem = new ApiProblem { Status = 503, Detail = "Pabandykite vėliau." };
        var part = Render<MyInvitationCode>();

        part.WaitForAssertion(() => part.Find("#my-invitation [role=alert]").TextContent.ShouldContain("Pabandykite vėliau."));
        part.FindAll("#invite-link").ShouldBeEmpty();
    }

    [Fact]
    public void An_office_invitations_page_sends_the_invitation_and_asks_for_no_code()
    {
        // Design 8.5.3: whoever got an office invitation most likely has no account yet; an address that has one gets a
        // sign-in code from the same form (design 6.2).
        var page = Render<SignInFlow>(p => p
            .Add(f => f.ReturnTo, "/seimo-narys/biuras#K7QM-2XRA")
            .Add(f => f.OfficeInvitation, "K7QM2XRA"));

        page.FindAll("#invitation-needed").ShouldBeEmpty("the office invitation counts as the invitation");
        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement("#code");
        var request = _auth.Asked.ShouldHaveSingleItem();
        request.OfficeInvitation.ShouldBe("K7QM2XRA");
        request.InvitationCode.ShouldBeNull();
    }

    [Fact]
    public void An_office_invitations_page_asks_only_for_the_address_with_no_word_about_registering_or_signing_in()
    {
        var page = Render<SignInFlow>(p => p
            .Add(f => f.ReturnTo, "/seimo-narys/biuras#K7QM-2XRA")
            .Add(f => f.OfficeInvitation, "K7QM2XRA"));

        page.Find("#form-title").TextContent.ShouldBe(Text("SignIn.OfficeTitle"));
        page.Find("button[type=submit]").TextContent.ShouldBe(Text("SignIn.SendCode"));
        page.FindAll("button").ShouldHaveSingleItem("only the form's own");
        page.Find("form").TextContent.ShouldNotContain("egistr");
    }

    [Fact]
    public void The_code_step_says_only_the_newest_code_works()
    {
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.Find("#code").ShouldNotBeNull();
        page.Markup.ShouldContain(Text("Code.NewestOnly"));
    }

    [Fact]
    public void A_signed_in_pending_account_is_asked_for_the_name_and_the_declaration_with_nothing_filled_in()
    {
        SignedIn(FakeMeApi.Pending);
        var page = Render<SignInFlow>();

        page.Find("#form-title").TextContent.ShouldBe("Vardas ir sutikimai");
        page.Find("#registration-steps .label").TextContent.ShouldBe("3 žingsnis iš 3");
        page.FindAll("#registration-steps li").Select(s => s.TextContent).ShouldBe(["El. paštas", "Laiškas", "Vardas"]);
        page.Find("#registration-steps li[aria-current=step]").TextContent.ShouldBe("Vardas");
        page.Find("button[type=submit]").TextContent.ShouldBe("Baigti ir tęsti");
        page.Find("#reg-name").GetAttribute("value").ShouldBeNullOrEmpty();
        page.Find("#reg-age").HasAttribute("checked").ShouldBeFalse();
        page.Find("#reg-terms").HasAttribute("checked").ShouldBeFalse();

        // Design 8.22.2: the terms box links the terms; beside it, one sentence links the privacy notice (no box for it).
        page.Find("#reg-terms-link").GetAttribute("href").ShouldBe("/taisykles");
        page.Find("#reg-privacy-link").GetAttribute("href").ShouldBe("/privatumas");
        page.Find("#reg-privacy").TextContent.ShouldBe("Kaip tvarkome jūsų duomenis, rašoma privatumo pranešime.");
        page.FindAll("input[type=checkbox]").Count.ShouldBe(2, "the age and the terms; the privacy notice has no box");
        page.FindAll("#complete-invite").ShouldBeEmpty("the account holds its invitation: asked again only if it ran out");
        page.Find("#reg-name-hint").TextContent
            .ShouldBe("Šį vardą kiti matys prie jūsų argumentų, komentarų ir žymų „Sutinku“. Prie argumento matyti ir tai, kurią pusę jis palaiko. Jūsų pasirinkimas, kaip prašote balsuoti, lieka privatus.");
        page.Markup.ShouldContain("r•••@pavyzdys.test");
    }

    [Fact]
    public void Completion_sends_the_name_the_declaration_and_the_accepted_terms()
    {
        SignedIn(FakeMeApi.Pending);
        var page = Render<SignInFlow>();

        page.Find("#reg-name").Input("Rūta M.");
        page.Find("#reg-age").Change(true);
        page.Find("#reg-terms").Change(true);
        page.Find("form").Submit();

        page.WaitForAssertion(() => _me.Completions.ShouldHaveSingleItem());
        _me.Completions[0].DisplayName.ShouldBe("Rūta M.");
        _me.Completions[0].ConfirmsAdult.ShouldBeTrue();
        _me.Completions[0].AcceptsTerms.ShouldBeTrue();
        _me.Completions[0].InvitationCode.ShouldBeNull();
    }

    [Fact]
    public void Completion_without_the_declaration_is_stopped_in_the_browser()
    {
        SignedIn(FakeMeApi.Pending);
        var page = Render<SignInFlow>();

        page.Find("form").Submit();

        page.Find("#reg-age-error").TextContent.ShouldBe("Registruotis gali tik 18 metų ir vyresni asmenys.");
        _me.Completions.ShouldBeEmpty();
    }

    [Fact]
    public void Completion_without_the_terms_is_stopped_in_the_browser()
    {
        SignedIn(FakeMeApi.Pending);
        var page = Render<SignInFlow>();

        page.Find("#reg-age").Change(true);
        page.Find("form").Submit();

        page.Find("#reg-terms-error").TextContent.ShouldBe("Kad galėtumėte užsiregistruoti, sutikite su naudojimo taisyklėmis.");
        page.FindAll("#reg-age-error").ShouldBeEmpty();
        _me.Completions.ShouldBeEmpty();
    }

    [Fact]
    public void When_the_invitation_ran_out_the_form_asks_for_another_code()
    {
        const string usedUp = "Šio kvietimo kodo vietos jau užimtos. Įveskite kitą kvietimo kodą.";
        SignedIn(FakeMeApi.Pending);
        _me.Complete = request => Task.FromResult(request.InvitationCode is null
            ? ApiResult.Fail(new ApiProblem
            {
                Status = 400,
                Code = "validation",
                Errors = new Dictionary<string, string[]> { ["invitationCode"] = [usedUp] },
            })
            : ApiResult.Ok());
        var page = Render<SignInFlow>();
        page.Find("#reg-age").Change(true);
        page.Find("#reg-terms").Change(true);
        page.Find("form").Submit();

        page.WaitForElement("#complete-invite-error").TextContent.ShouldBe(usedUp);
        page.Find("#complete-invite").Input("BANDYMAS-2026");
        page.Find("form").Submit();

        page.WaitForAssertion(() => _me.Completions.Count.ShouldBe(2));
        _me.Completions[1].InvitationCode.ShouldBe("BANDYMAS-2026");
    }

    [Fact]
    public void The_hello_page_has_a_place_for_the_activation_code_only_while_a_role_waits_for_it()
    {
        SignedIn(FakeMeApi.Member);
        Render<AccountSecurity>().FindAll("#activation-code").ShouldBeEmpty();

        SignedIn(FakeMeApi.Member with { Roles = ["administrator", "member"], AwaitingActivation = true });
        var page = Render<AccountSecurity>();
        page.Find("#activation-title").TextContent.ShouldBe(Text("Activation.Title"));
        page.Find("#activation-code").Input(" 7kq2-m9xd-4trb-hc0p ");
        page.Find("section[aria-labelledby=activation-title] form").Submit();

        page.WaitForAssertion(() => _me.Activations.ShouldHaveSingleItem().Code.ShouldBe("7kq2-m9xd-4trb-hc0p"));
    }

    /// <summary>Design 6.9: a staff account is deleted only from its staff passkey session; the page says so in a code session.</summary>
    [Fact]
    public void A_staff_member_sees_how_to_delete_the_account_in_a_code_session_and_what_stays_in_the_staff_session()
    {
        SignedIn(FakeMeApi.Member with { Roles = ["member", "moderator"], StaffAccount = true });
        var codeSession = Render<AccountSecurity>();
        codeSession.Find("#delete-staff-passkey span").TextContent.ShouldBe(Text("Data.DeleteStaffNeedsPasskey"));

        // Design 6.2 (owner, 2026-11-17): the way to a staff session without signing out, in place.
        codeSession.Find("#delete-staff-passkey-step-confirm").TextContent.ShouldBe(Text("PasskeyStep.Confirm"));
        codeSession.FindAll("#delete-account").ShouldBeEmpty();
        codeSession.FindAll("#export").ShouldNotBeEmpty("the export is unchanged");

        SignedIn(FakeMeApi.Member with { Roles = ["member", "moderator"], StaffAccount = true, ActiveStaffRoles = ["moderator"] });
        var staffSession = Render<AccountSecurity>();
        staffSession.FindAll("#delete-staff-passkey").ShouldBeEmpty();
        staffSession.Find("#delete-account").Click();
        staffSession.Find("#delete-staff-kept").TextContent.ShouldContain(Text("Data.DeleteStaffKept"));
        // Design 8.15: what is kept and what is deleted is answered in place (a hint), not by leaving the confirmation.
        staffSession.Find("#delete-staff-kept #delete-staff-more").TextContent.ShouldBe(Text("Data.DeleteStaffMore"));
        staffSession.Find("#delete-staff-more-panel .hint__answer").TextContent.ShouldBe(Text("Data.DeleteStaffMoreAnswer"));
        staffSession.Find("#delete-staff-more-panel a").GetAttribute("href").ShouldBe("/metodika#deletion");

        SignedIn(FakeMeApi.Member);
        var member = Render<AccountSecurity>();
        member.Find("#delete-account").Click();
        member.FindAll("#delete-staff-kept").ShouldBeEmpty("an ordinary account is unchanged");
        member.FindAll("#delete-confirm").ShouldNotBeEmpty();
    }

    /// <summary>
    /// Design 8.21 (owner, 2026-11-16: "split into several forms"; 2026-12-31: what one follows is a page of its own): four account screens, each its own page, joined by one row of
    /// plain links with the current screen marked; each holds its own forms and the anchors emails and texts link to.
    /// </summary>
    [Fact]
    public void The_account_is_four_screens_joined_by_one_row_of_links_each_with_its_own_forms_and_anchors()
    {
        SignedIn(FakeMeApi.Member);
        var screens = new (Func<IRenderedComponent<IComponent>> Render, string Path, string Part, string[] Holds, string[] NotHere)[]
        {
            (() => Render<Hello>(), "/paskyra", "profile", ["#name", "#public-profile", "#about-text", "#profile-public-switch", "#my-invitation"], ["#followed-items", "#email-frequency", "#my-data", "#my-organisations"]),
            (() => Render<AccountNotices>(), "/paskyra/pranesimai", "account-notices", ["#phone-notices + #follow-notices", "#email-frequency", "#rhythm-choices"], ["#followed-items", "#name", "#my-data", "#my-invitation"]),
            (() => Render<AccountOrganisations>(), "/paskyra/organizacijos", "account-organisations", ["#my-organisations"], ["#name", "#my-invitation", "#followed-items", "#email-frequency", "#my-data"]),
            (() => Render<AccountSecurity>(), "/paskyra/saugumas", "security-and-data", ["#known-browsers", "#my-data", "#export"], ["#name", "#followed-items", "#email-frequency", "#my-invitation"]),
        };

        foreach (var (render, path, part, holds, notHere) in screens)
        {
            var page = render();
            string[] paths = ["/paskyra", "/paskyra/pranesimai", "/paskyra/organizacijos", "/paskyra/saugumas"];
            string[] names = [Text("Parts.Profile"), Text("Parts.Notices"), Text("Parts.Organisations"), Text("Parts.Security")];
            page.FindAll("#account-parts a").Select(a => a.GetAttribute("href")).ShouldBe(paths.Where(p => p != path), path);
            page.FindAll("#account-parts > *").Select(a => a.TextContent).ShouldBe(names);
            page.FindAll("#account-parts > [aria-current=page]").ShouldHaveSingleItem(path).TextContent.ShouldBe(names[Array.IndexOf(paths, path)]);
            page.FindAll("#account-parts .account-views__rest").Select(r => r.TextContent).ShouldBe([" ir duomenys"], "left out on a phone, so they fit one row");
            page.FindAll(".sheet").ShouldHaveSingleItem("owner, 2026-12-31: a screen is one sheet, its parts set apart by lines").Matches("#account-parts + section").ShouldBeTrue("the tabs stand on it");
            page.FindAll(".part").ShouldNotBeEmpty();
            page.Find("#hello-title").TextContent.ShouldBe("Sveiki, Rūta M.!");
            page.Find($"#{part} > h2").TextContent.ShouldNotBeNullOrWhiteSpace(part);
            page.FindAll("noscript").ShouldNotBeEmpty($"{path} carries <NeedsScript />");
            foreach (var id in holds)
            {
                page.Find($"#{part} {id}").ShouldNotBeNull($"{path} holds {id}");
            }

            foreach (var id in notHere)
            {
                page.FindAll(id).ShouldBeEmpty($"{id} is on another screen than {path}");
            }

            page.FindAll(".sheet .sheet").ShouldBeEmpty("design 8.16: a sheet is never inside a sheet");
        }
    }

    /// <summary>
    /// Design 6.5 (owner, 2026-11-19): a consent to an older text is shown with its withdrawal like the one in force, with one
    /// line more; the text in force opens in place, the same form a first side asks, and accepting it records that version.
    /// </summary>
    [Fact]
    public void A_consent_to_an_older_text_shows_its_part_with_a_line_and_the_text_in_force_is_accepted_in_the_dialog()
    {
        SignedIn(FakeMeApi.Member with { PositionConsentOutdated = true });
        var page = Render<AccountSecurity>();

        page.Find("#positions-consent #consent-title").TextContent.ShouldBe(Text("PositionConsent.Title"));
        page.Find("#positions-consent #consent-outdated").TextContent.ShouldBe(Text("PositionConsent.Outdated"));
        page.Find("#positions-consent #withdraw-consent").TextContent.ShouldBe(Text("PositionConsent.Withdraw"));
        page.FindAll("#account-consent").ShouldBeEmpty("the text in force opens only when asked for");

        page.Find("#read-consent").Click();
        var appeal = Services.GetRequiredService<IStringLocalizer<Lt2.Web.Client.Appeals.AppealUi>>();
        page.Find("#positions-consent #account-consent h2#account-consent-title").TextContent.ShouldBe(appeal["Consent.Title.account"].Value);
        page.Find("#account-consent").TextContent.ShouldContain(appeal["Consent.Text"].Value);
        page.Find("#account-consent-submit").TextContent.ShouldBe("Sutinku");
        page.Find("#account-consent-submit").HasAttribute("disabled").ShouldBeTrue("not before the box is checked");
        page.Find("#account-consent-check").Change(true);
        page.Find("#account-consent-submit").Click();

        _me.ConsentsGiven.Select(c => c.TextVersion).ShouldBe([PositionConsentText.Version]);
        page.WaitForAssertion(() => page.FindAll("#consent-outdated").ShouldBeEmpty());
        page.FindAll("#account-consent").ShouldBeEmpty();
        page.FindAll("#positions-consent #withdraw-consent").ShouldHaveSingleItem("the consent in force, withdrawn as before");
        page.Markup.ShouldContain(Text("PositionConsent.Accepted"));
    }

    /// <summary>Design 6.5: a consent to an older text is withdrawn in one step, as the one in force, and the part goes.</summary>
    [Fact]
    public void A_consent_to_an_older_text_is_withdrawn_in_one_step()
    {
        SignedIn(FakeMeApi.Member with { PositionConsentOutdated = true });
        var page = Render<AccountSecurity>();

        page.Find("#withdraw-consent").Click();

        _me.Withdrawals.ShouldBe(1);
        _me.ConsentsGiven.ShouldBeEmpty();
        page.WaitForAssertion(() => page.FindAll("#positions-consent").ShouldBeEmpty());
        page.Markup.ShouldContain(Text("PositionConsent.Withdrawn"));
    }

    /// <summary>Design 6.5: the consent in force shows no line about versions; without any consent there is no part.</summary>
    [Fact]
    public void The_consent_in_force_has_no_line_about_versions_and_no_consent_no_part()
    {
        SignedIn(FakeMeApi.Member with { HasPositionConsent = true });
        var current = Render<AccountSecurity>();
        current.FindAll("#positions-consent #withdraw-consent").ShouldHaveSingleItem();
        current.FindAll("#consent-outdated").ShouldBeEmpty();
        current.FindAll("#read-consent").ShouldBeEmpty();

        SignedIn(FakeMeApi.Member);
        Render<AccountSecurity>().FindAll("#positions-consent").ShouldBeEmpty();
    }

    /// <summary>Design 8.21: the screens' addresses and the anchors emails and legal texts link to are one list.</summary>
    [Fact]
    public void The_anchors_emails_and_texts_link_to_live_on_their_screens()
    {
        AccountScreens.Follows.ShouldBe("/veikla/sekimas", "a view of \"Mano veikla\" (owner, 2026-12-31)");
        AccountScreens.FinishedFollows.ShouldBe("/veikla/sekimas#follows-finished");
        AccountScreens.EmailRhythm.ShouldBe("/paskyra/pranesimai#email-frequency", "the footer of every email of the rhythm (design 8.24.1)");
        AccountScreens.NoticeChoices.ShouldBe("/paskyra/pranesimai#follow-notices", "the page of an email's stop link (design 8.24.1)");
        AccountScreens.PhoneNotices.ShouldBe("/paskyra/pranesimai#phone-notices", "the first notification (design 8.34.2)");
        AccountScreens.KnownBrowsers.ShouldBe("/paskyra/saugumas#known-browsers");
        AccountScreens.MyData.ShouldBe("/paskyra/saugumas#my-data");
        AccountScreens.MyInvitation.ShouldBe("/paskyra#my-invitation");
    }

    /// <summary>The "Profilis" form's state the fake answers: an ordinary member without a public profile or a party.</summary>
    private static readonly MyProfileResponse Form = new()
    {
        DisplayName = "Rūta M.",
        TextMaxLength = 2000,
        PartyChoices = ["Reformų partija", "Pilietinė sąjunga"],
        PartyGroupMinimum = Lt2.SharedKernel.SettingKeys.DigestPartyGroupMinimum.Default,
    };

    /// <summary>The form's state <c>GET /me/profile</c> answers.</summary>
    private void Profile(MyProfileResponse state) => _profiles.On("GetMineAsync", ApiResult<MyProfileResponse>.Ok(state));

    /// <summary>The request the form sent last.</summary>
    private ProfileRequest Sent() => (ProfileRequest)_profiles.Arguments[_profiles.Calls.LastIndexOf("SaveAsync")][0]!;

    /// <summary>
    /// Design 8.25.1, 8.28.5: "Viešas profilis" says everything the consent covers before it is saved on, the one form sends the
    /// version of the text it showed with the rest, and a member without a name is told one is needed.
    /// </summary>
    [Fact]
    public void The_public_profile_switch_says_what_it_covers_before_the_consent_is_sent()
    {
        SignedIn(FakeMeApi.Member with { DisplayName = null });
        Profile(Form with { DisplayName = null });
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with
        {
            DisplayName = "Rūta Mockutė", About = "Mokytoja iš Kauno. https://pavyzdys.test/ruta", ProfileId = "abcdefgh23", PublicSince = DateTimeOffset.UnixEpoch,
            Address = "/nariai/ruta-mockute-abcdefgh23",
        }));
        var page = Render<Hello>();

        page.FindAll("#profile-consent-text").ShouldBeEmpty("nothing is said before the switch is chosen");
        page.Find("#profile-public-switch").Change(true);
        page.Find("#profile-consent-text").TextContent.ShouldBe(Text("PublicProfile.Consent"));
        page.Find("#profile-name-needed").TextContent.ShouldBe(Text("PublicProfile.NameNeeded"));

        page.Find("#display-name").Input("Rūta Mockutė");
        page.FindAll("#profile-name-needed").ShouldBeEmpty("a name is typed above");
        page.Find("#about-text").Input("Mokytoja iš Kauno. https://pavyzdys.test/ruta");
        page.FindAll("#profile-form button[type=submit]").ShouldHaveSingleItem("one button for the whole form").TextContent.ShouldBe(Text("Profile.Save"));
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => _profiles.Calls.ShouldContain("SaveAsync"));
        _profiles.Calls.CountOf("SaveAsync").ShouldBe(1, "one request");
        var sent = Sent();
        (sent.DisplayName, sent.About, sent.Public, sent.PublicConsentVersion).ShouldBe(("Rūta Mockutė", "Mokytoja iš Kauno. https://pavyzdys.test/ruta", true, ProfileLimits.ConsentVersion));
        (sent.Party, sent.PartyConsent, sent.PartyPublic, sent.PartyPublicConsentVersion).ShouldBe(((string?)null, false, false, (string?)null));
        page.WaitForAssertion(() => page.Find("#profile-link").GetAttribute("href").ShouldBe("/nariai/ruta-mockute-abcdefgh23"));
        page.Find("#profile-form").TextContent.ShouldContain(Text("PublicProfile.SavedOn"));
        page.Find("#hello-title").TextContent.ShouldContain("Rūta Mockutė", Case.Sensitive, "the greeting follows the saved name");
    }

    /// <summary>Design 6.2 (owner, 2026-12-29): "Profilis" invites to confirm one's identity, beside the level, and only who can and has not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_profile_invites_to_confirm_ones_identity_only_who_can_and_has_not(bool invited)
    {
        SignedIn(FakeMeApi.Member with { IdentityInvited = invited });
        Profile(Form);
        var page = Render<Hello>();

        page.FindAll("#identity-invite").Count.ShouldBe(invited ? 1 : 0);
        page.FindAll("#identity-invite-link").Select(a => a.GetAttribute("href")).ShouldBe(invited ? ["/paskyra/saugumas#identity&tikslas=%2Fpaskyra"] : []);
    }

    /// <summary>Design 8.21 (owner, 2026-12-31): beside "Vardas" stand the level and a staff role; that one is a "dalyvis" is not said.</summary>
    [Fact]
    public void Beside_the_name_stands_a_staff_role_and_never_the_role_everyone_has()
    {
        string[] Tags(params string[] roles)
        {
            SignedIn(FakeMeApi.Member with { VerificationLevel = "person", Roles = roles });
            Profile(Form);
            return [.. Render<Hello>().FindAll("#account-level .tag").Select(tag => tag.TextContent)];
        }

        Tags("member").ShouldBe(["Tapatybė patvirtinta"]);
        Tags("administrator", "member").ShouldBe(["Tapatybė patvirtinta", "Administratorius"]);
    }

    /// <summary>
    /// Design 6.2, "Confirmed name" (owner, 2026-12-29): the level says that the name is confirmed too, a change of it is asked about before
    /// anything is saved, and once it is changed the level is the identity's alone.
    /// </summary>
    [Fact]
    public void Changing_a_confirmed_name_is_asked_about_first_and_takes_its_mark_away()
    {
        SignedIn(FakeMeApi.Member with { DisplayName = "Rūta Mockutė", VerificationLevel = "person", NameConfirmed = true });
        Profile(Form with { DisplayName = "Rūta Mockutė", NameConfirmed = true });
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = "Rūta M." }));
        var page = Render<Hello>();
        page.Find("#name h3 + #account-level").TextContent.ShouldContain("Tapatybė ir vardas patvirtinti", customMessage: "beside the heading \"Vardas\"");

        page.Find("#display-name").Input("Rūta M.");
        page.Find("#profile-form").Submit();
        page.Find("#name-change-warning").TextContent.ShouldBe(Text("Name.ChangeWarning"));
        page.FindAll("#profile-save").ShouldBeEmpty("the question stands in the button's place");
        page.Find("#name-change-cancel").Click();
        page.Find("#display-name").GetAttribute("value").ShouldBe("Rūta Mockutė");
        page.FindAll("#name-change-warning").ShouldBeEmpty();
        _profiles.Calls.ShouldNotContain("SaveAsync");

        page.Find("#display-name").Input("Rūta M.");
        page.Find("#profile-form").Submit();
        page.Find("#name-change-confirm").Click();
        page.WaitForAssertion(() => page.Find("#account-level").TextContent.ShouldContain("Tapatybė patvirtinta"));
        Sent().DisplayName.ShouldBe("Rūta M.");
        _header.Names.ShouldBe(["Rūta M."], "the header's account item follows (design 8.21)");
        page.Find("#profile-form").TextContent.ShouldContain(Text("Name.MarkGone"));
    }

    /// <summary>
    /// The name was confirmed in another tab after this page opened: the server refuses the typed one, and the page asks the question it could
    /// not ask before, with everything typed still there and what was not touched as it holds now.
    /// </summary>
    [Fact]
    public void A_name_typed_over_one_confirmed_meanwhile_is_asked_about_after_the_refusal()
    {
        const string said = "Šis vardas buvo patvirtintas po to, kai atidarėte šį puslapį.";
        SignedIn(FakeMeApi.Member with { DisplayName = "Rūta M.", VerificationLevel = "person" });
        Profile(Form with { DisplayName = "Rūta M." });
        var page = Render<Hello>();
        page.Find("#display-name").Input("Rūta");
        page.Find("#about-text").Input("Mokytoja.");

        Profile(Form with { DisplayName = "Rūta Mockutė", NameConfirmed = true });
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Fail(new ApiProblem
        {
            Status = 409, Code = "name.confirmed", Detail = said, Errors = new Dictionary<string, string[]> { ["displayName"] = [said] },
        }));
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => page.Find("#name-change-warning").TextContent.ShouldBe(Text("Name.ChangeWarning")));
        page.Find("#name .field--error").TextContent.ShouldContain(said);
        page.Find("#display-name").GetAttribute("value").ShouldBe("Rūta");
        page.Find("#about-text").GetAttribute("value").ShouldBe("Mokytoja.");
        Sent().Start.ShouldBe(new ProfileFormStart("Rūta M.", false, Form.About, false, null, false, false));

        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = "Rūta", About = "Mokytoja." }));
        page.Find("#name-change-confirm").Click();
        page.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(2));
        (Sent().DisplayName, Sent().About, Sent().Start!.DisplayName, Sent().Start!.NameConfirmed).ShouldBe(("Rūta", "Mokytoja.", "Rūta Mockutė", true));
    }

    /// <summary>
    /// Design 8.25.9: the supported party was changed in another tab. Whatever the save is refused for, the page then shows the party held
    /// now with its box unticked, so showing it is asked again; a party chosen here keeps its box.
    /// </summary>
    [Theory]
    [InlineData("party", "party.changed", false)]
    [InlineData("displayName", "name.confirmed", false)]
    [InlineData("displayName", "name.confirmed", true)]
    public void A_party_changed_meanwhile_is_shown_only_when_its_box_is_ticked_beside_it(string field, string code, bool chosenHere)
    {
        var (first, second, third) = ("Reformų partija", "Pilietinė sąjunga", "Žaliųjų sąrašas");
        var form = PublicForm with { DisplayName = "Rūta M.", PartyChoices = [first, second, third] };
        SignedIn(FakeMeApi.Member with { DisplayName = "Rūta M." });
        Profile(form with { Party = first });
        var page = Render<Hello>();
        page.Find("#display-name").Input("Rūta");
        if (chosenHere)
        {
            page.Find("#party-choice").Change(third);
        }

        page.Find("#party-public").Change(true);

        var now = form with { DisplayName = "Rūta Mockutė", NameConfirmed = true, Party = second };
        Profile(now);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Fail(new ApiProblem
        {
            Status = 409, Code = code, Detail = "Atmesta.", Errors = new Dictionary<string, string[]> { [field] = ["Atmesta."] },
        }));
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => page.FindAll("#name-change-warning").Count.ShouldBe(1));
        page.Find("#party-choice").GetAttribute("value").ShouldBe(chosenHere ? third : second);
        page.Find("#party-public").HasAttribute("checked").ShouldBe(chosenHere);
        page.Find("#profile-form .field--error").TextContent.ShouldContain("Atmesta.");

        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(now with { DisplayName = "Rūta" }));
        page.Find("#name-change-confirm").Click();
        page.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(2));
        (Sent().Party, Sent().PartyPublic, Sent().Start!.Party).ShouldBe((chosenHere ? third : second, chosenHere, second));
    }

    /// <summary>What does not change the confirmed name is saved without a question.</summary>
    [Fact]
    public void Saving_the_rest_of_the_form_asks_nothing_about_the_confirmed_name()
    {
        SignedIn(FakeMeApi.Member with { DisplayName = "Rūta Mockutė", NameConfirmed = true });
        Profile(Form with { DisplayName = "Rūta Mockutė", NameConfirmed = true });
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = "Rūta Mockutė", About = "Mokytoja.", NameConfirmed = true }));
        var page = Render<Hello>();

        page.Find("#about-text").Input("Mokytoja.");
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(1));
        page.FindAll("#name-change-warning").ShouldBeEmpty();
    }

    /// <summary>The "Profilis" form's state of a member whose public profile is on.</summary>
    private static readonly MyProfileResponse PublicForm = Form with { ProfileId = "abcdefgh23", Address = "/nariai/ruta-m-abcdefgh23", PublicSince = DateTimeOffset.UnixEpoch };

    /// <summary>
    /// Design 8.25.1 (owner, 2026-11-19): a profile switched on under an earlier consent text stays on; "Profilis" says so in one
    /// line, the text in force is read in place and accepted with its version, and the line goes.
    /// </summary>
    [Fact]
    public void A_profile_on_under_an_older_text_shows_one_line_and_the_text_in_force_is_accepted_in_the_dialog()
    {
        var older = FakeMeApi.Member with { PublicProfileConsentOutdated = true };
        SignedIn(older);
        Profile(PublicForm);
        _profiles.On("AcceptConsentAsync", ApiResult.Ok());
        var page = Render<Hello>();

        page.Find("#public-profile #profile-consent-outdated").TextContent.ShouldBe(Text("PublicProfile.ConsentOutdated"));
        page.Find("#profile-public").TextContent.ShouldContain(Text("PublicProfile.IsPublic"), Case.Sensitive, "the profile stays on");
        page.FindAll("#profile-consent").ShouldBeEmpty("the text in force opens only when asked for");

        page.Find("#profile-consent-read").Click();
        page.Find("#profile-consent h4#profile-consent-title").TextContent.ShouldBe(Text("PublicProfile.ConsentTitle"));
        page.Find("#profile-consent-now").TextContent.ShouldBe(Text("PublicProfile.Consent"));
        page.Find("#profile-consent-submit").HasAttribute("disabled").ShouldBeTrue("not before the box is checked");
        page.Find("#profile-consent-check").Change(true);

        SignedIn(older with { PublicProfileConsentOutdated = false });
        page.Find("#profile-consent-submit").Click();

        _profiles.Calls.CountOf("AcceptConsentAsync").ShouldBe(1);
        ((ProfileConsentRequest)_profiles.Arguments[_profiles.Calls.IndexOf("AcceptConsentAsync")][0]!).TextVersion.ShouldBe(ProfileLimits.ConsentVersion);
        page.WaitForAssertion(() => page.FindAll("#profile-consent-outdated").ShouldBeEmpty());
        page.FindAll("#profile-consent").ShouldBeEmpty();
        page.Markup.ShouldContain(Text("PublicProfile.ConsentAccepted"));
        _profiles.Calls.ShouldNotContain("SaveAsync", "nothing else was saved");
    }

    /// <summary>Design 8.25.1: the text can be left unread; cancelling closes it and sends nothing.</summary>
    [Fact]
    public void Cancelling_the_text_in_force_closes_it_and_sends_nothing()
    {
        SignedIn(FakeMeApi.Member with { PublicProfileConsentOutdated = true });
        Profile(PublicForm);
        var page = Render<Hello>();

        page.Find("#profile-consent-read").Click();
        page.Find("#profile-consent-cancel").Click();

        page.FindAll("#profile-consent").ShouldBeEmpty();
        page.FindAll("#profile-consent-outdated").ShouldHaveSingleItem("still asked");
        _profiles.Calls.ShouldNotContain("AcceptConsentAsync");
    }

    /// <summary>Design 8.25.1: a current consent, or no public profile at all, has no line.</summary>
    [Fact]
    public void A_current_consent_and_a_profile_that_is_off_show_no_line_about_versions()
    {
        SignedIn(FakeMeApi.Member);
        Profile(PublicForm);
        var current = Render<Hello>();
        current.FindAll("#profile-consent-outdated").ShouldBeEmpty();
        current.FindAll("#profile-consent-read").ShouldBeEmpty();

        SignedIn(FakeMeApi.Member with { PublicProfileConsentOutdated = true });
        Profile(Form);
        Render<Hello>().FindAll("#profile-consent-outdated").ShouldBeEmpty("a profile that is off has no consent to ask about");
    }

    /// <summary>Design 8.25.1: switching the profile off stays one step, with the line showing; saving it off takes the line away.</summary>
    [Fact]
    public void Switching_the_profile_off_still_takes_one_step_while_the_line_shows()
    {
        SignedIn(FakeMeApi.Member with { PublicProfileConsentOutdated = true });
        Profile(PublicForm);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form));
        var page = Render<Hello>();
        page.FindAll("#profile-consent-outdated").ShouldHaveSingleItem();

        page.Find("#profile-public-switch").Change(false);
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => _profiles.Calls.ShouldContain("SaveAsync"));
        Sent().Public.ShouldBeFalse();
        page.WaitForAssertion(() => page.FindAll("#profile-consent-outdated").ShouldBeEmpty());
        _profiles.Calls.ShouldNotContain("AcceptConsentAsync");
    }

    /// <summary>
    /// Design 8.25.9 (owner, 2026-11-17), 8.28.5: "Rodyti viešame profilyje" is offered under a party only while the form has the
    /// profile public, says what it covers before the consent is sent, and goes unticked to withdraw it.
    /// </summary>
    [Fact]
    public void The_party_box_is_offered_only_with_a_public_profile_and_says_what_it_covers_before_it_is_sent()
    {
        SignedIn(FakeMeApi.Member);
        Profile(Form with { Party = "Reformų partija" });
        var off = Render<Hello>();
        off.FindAll("#party-public").ShouldBeEmpty("nothing to show it on while the profile is off");
        off.Find("#party-public-needs-profile").TextContent.ShouldBe(Text("Party.PublicNeedsProfile"));
        off.FindAll("#party-consent").ShouldBeEmpty("the saved party's consent is in force");
        off.Find("#profile-public-switch").Change(true);
        off.FindAll("#party-public").ShouldNotBeEmpty("offered once the switch is ticked in the form");

        var open = Form with { Party = "Reformų partija", ProfileId = "abcdefgh23", Address = "/nariai/ruta-m-abcdefgh23" };
        Profile(open);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(open with { PartyPublic = true }));
        var page = Render<Hello>();
        page.Find("#party-public").HasAttribute("checked").ShouldBeFalse("off unless ticked");
        page.FindAll("#party-public-text").ShouldBeEmpty();
        page.Find("#party-public").Change(true);
        page.Find("#party-public-text").TextContent.ShouldBe(Text("Party.PublicText"));
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => _profiles.Calls.ShouldContain("SaveAsync"));
        (Sent().PartyPublic, Sent().PartyPublicConsentVersion, Sent().Party).ShouldBe((true, PartyPublicLimits.ConsentVersion, "Reformų partija"));
        page.WaitForAssertion(() => page.FindAll("#party-public-text").ShouldBeEmpty("given: nothing more to say"));

        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(open));
        page.Find("#party-public").Change(false);
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(2));
        (Sent().PartyPublic, Sent().PartyPublicConsentVersion).ShouldBe((false, (string?)null));
    }

    /// <summary>Design 5.2, 8.28.5: a new party is sent with its own box, unticked until ticked; the button does not stand for it.</summary>
    [Fact]
    public void A_new_party_is_sent_with_its_own_consent_box()
    {
        SignedIn(FakeMeApi.Member);
        Profile(Form);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { Party = "Pilietinė sąjunga" }));
        var page = Render<Hello>();
        page.FindAll("#party-consent").ShouldBeEmpty();
        page.Find("#party-choice").Change("Pilietinė sąjunga");
        page.Find("#party-consent").HasAttribute("checked").ShouldBeFalse("unticked until the person ticks it");
        page.Find("#party-consent").Change(true);
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => _profiles.Calls.ShouldContain("SaveAsync"));
        (Sent().Party, Sent().PartyConsent).ShouldBe(("Pilietinė sąjunga", true));
    }

    /// <summary>
    /// Design 8.4 (owner, 2026-11-17): the party's part says the smallest group a summary shows as the setting holds now, and in
    /// words when there is no floor (0 or 1).
    /// </summary>
    [Fact]
    public void The_party_form_states_the_group_minimum_as_it_holds_now_and_in_words_without_a_floor()
    {
        SignedIn(FakeMeApi.Member);
        var minimum = Lt2.SharedKernel.SettingKeys.DigestPartyGroupMinimum.Default;
        Profile(Form with { PartyGroupMinimum = minimum });
        Render<Hello>().Find("#party-text").TextContent.ShouldBe(Text("Party.Text").Replace("{0}", Display.Number(minimum), StringComparison.Ordinal));

        Profile(Form with { PartyGroupMinimum = 1000 });
        Render<Hello>().Find("#party-text").TextContent.ShouldContain("bent " + Display.Number(1000) + ".");

        foreach (var none in new[] { 0, 1 })
        {
            Profile(Form with { PartyGroupMinimum = none });
            Render<Hello>().Find("#party-text").TextContent.ShouldBe(Text("Party.TextAny"), none.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Design 6.2, 8.28.5: the display name is changed with the one form; the greeting follows.</summary>
    [Fact]
    public void A_member_changes_the_display_name_and_the_greeting_follows()
    {
        SignedIn(FakeMeApi.Member);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = "Rūta Mockutė" }));
        var page = Render<Hello>();
        page.Find("#display-name").GetAttribute("value").ShouldBe("Rūta M.");
        page.Find("#display-name-hint").TextContent.ShouldBe(Text("Name.Hint"));

        page.Find("#display-name").Input("  Rūta Mockutė ");
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => Sent().DisplayName.ShouldBe("Rūta Mockutė"));
        page.WaitForAssertion(() => page.Find("#hello-title").TextContent.ShouldContain("Rūta Mockutė"));
        page.Find("#profile-form").TextContent.ShouldContain(Text("Profile.Saved"));
    }

    /// <summary>
    /// Design 8.28.5: a refused save keeps what was typed; each refused field says why under itself, and the form's foot says
    /// nothing was saved.
    /// </summary>
    [Fact]
    public void Every_refused_field_says_why_under_itself_and_what_was_typed_stays()
    {
        const string tooLong = "Vardas per ilgas. Galite įvesti iki 60 ženklų.";
        const string code = "Tekste „Apie mane“ yra asmens kodas. Jo skelbti negalima – ištrinkite jį.";
        SignedIn(FakeMeApi.Member);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Fail(new ApiProblem
        {
            Status = 400,
            Code = "validation",
            Detail = "Patikrinkite įvestus duomenis.",
            Errors = new Dictionary<string, string[]> { ["displayName"] = [tooLong], ["about"] = [code] },
        }));
        var page = Render<Hello>();

        page.Find("#display-name").Input(new string('a', 61));
        page.Find("#about-text").Input("Asmens kodas 39001010000");
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => page.Find("#display-name").GetAttribute("aria-invalid").ShouldBe("true"));
        page.Find("#name").TextContent.ShouldContain(tooLong);
        page.Find("#public-profile").TextContent.ShouldContain(code);
        page.Find("#about-text").GetAttribute("aria-invalid").ShouldBe("true");
        page.Find("#profile-form .note[role=alert]").TextContent.ShouldBe(Text("Profile.NotSaved"));
        page.Find("#display-name").GetAttribute("value").ShouldBe(new string('a', 61), "what was typed stays");
        page.Find("#hello-title").TextContent.ShouldContain("Rūta M.");
    }

    /// <summary>A writing restriction's refusal of a changed name is said under the name.</summary>
    [Fact]
    public void The_servers_refusal_of_a_name_change_is_said_beside_the_field()
    {
        const string restricted = "Moderatorius apribojo jūsų galimybę rašyti, todėl šiuo metu to padaryti negalite.";
        SignedIn(FakeMeApi.Member);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Fail(new ApiProblem
        {
            Status = 403, Code = "writing.restricted", Detail = restricted, Errors = new Dictionary<string, string[]> { ["displayName"] = [restricted] },
        }));
        var page = Render<Hello>();

        page.Find("#display-name").Input("Rūta Mockutė");
        page.Find("#profile-form").Submit();

        page.WaitForAssertion(() => page.Find("#name .field--error").TextContent.ShouldContain(restricted));
        page.Find("#hello-title").TextContent.ShouldContain("Rūta M.");
    }

    /// <summary>
    /// Design 8.28.5: on the visit after a registration (the mark after "#") the page says that all of it is optional and
    /// "Praleisti" leads to the front page, beside that and beside the button; a save, also of an empty form, opens the front page
    /// with its mark; a refusal leads nowhere; without the mark there is none of it and the person stays.
    /// </summary>
    [Fact]
    public void After_the_registration_the_profile_can_be_skipped_or_saved_on_to_the_front_page_and_otherwise_stays()
    {
        SignedIn(FakeMeApi.Member with { DisplayName = null });
        Profile(Form with { DisplayName = null });
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = null }));
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(AccountScreens.AfterRegistration);
        var page = Render<Hello>();
        page.Find("#profile-save").TextContent.ShouldBe("Išsaugoti");
        page.Find("#profile-optional p").TextContent.ShouldBe(Text("Profile.Optional"));
        page.FindAll("#profile-optional a, #profile-save ~ a").Select(a => (a.TextContent, a.GetAttribute("href"))).ShouldBe([("Praleisti", "/"), ("Praleisti", "/")]);
        page.Find("#profile-form").Submit();
        page.WaitForAssertion(() => navigation.Uri.ShouldBe(navigation.BaseUri + AccountScreens.ProfileSavedHome.TrimStart('/')));
        Sent().ShouldBe(new ProfileRequest { Start = new ProfileFormStart(null, false, null, false, null, false, false) }, "nothing filled is a valid form");

        // Refused: nothing leads on.
        navigation.NavigateTo(AccountScreens.AfterRegistration);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Fail(new ApiProblem
        {
            Status = 400, Code = "about.personal-code", Detail = "Kodas.", Errors = new Dictionary<string, string[]> { ["about"] = ["Kodas."] },
        }));
        var refused = Render<Hello>();
        refused.Find("#profile-form").Submit();
        refused.WaitForAssertion(() => refused.Find("#about-text").GetAttribute("aria-invalid").ShouldBe("true"));
        navigation.Uri.ShouldEndWith(AccountScreens.AfterRegistration);

        // A later visit: "Išsaugoti", and the person stays.
        navigation.NavigateTo(AccountScreens.Profile);
        _profiles.On("SaveAsync", ApiResult<MyProfileResponse>.Ok(Form with { DisplayName = null }));
        var later = Render<Hello>();
        later.FindAll("#profile-optional, #profile-skip").ShouldBeEmpty();
        later.Find("#profile-form").Submit();
        later.WaitForAssertion(() => later.Find("#profile-form").TextContent.ShouldContain(Text("Profile.Saved")));
        navigation.Uri.ShouldEndWith(AccountScreens.Profile);
    }

    [Fact]
    public void A_refused_activation_code_shows_the_servers_explanation()
    {
        const string invalid = "Aktyvinimo kodas netinka arba nebegalioja.";
        SignedIn(FakeMeApi.Member with { AwaitingActivation = true });
        _me.Activate = _ => Task.FromResult(ApiResult.Fail(new ApiProblem
        {
            Status = 400,
            Code = "role-activation.invalid",
            Errors = new Dictionary<string, string[]> { ["code"] = [invalid] },
        }));
        var page = Render<AccountSecurity>();

        page.Find("#activation-code").Input("AAAA-BBBB-CCCC-DDDD");
        page.Find("section[aria-labelledby=activation-title] form").Submit();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(invalid);
    }

    [Fact]
    public void A_refused_passkey_sign_in_is_never_silent_even_when_the_error_is_about_a_field_the_step_does_not_show()
    {
        const string invalid = "Prieigos rakto patikrinti nepavyko.";
        var module = JSInterop.SetupModule("./js/passkeys.js");
        module.Setup<bool>("isSupported").SetResult(true);
        module.Setup<string>("get", _ => true).SetResult("{\"id\":\"x\"}");
        _auth.PasskeySignIn = () => Task.FromResult(ApiResult<SignInResponse>.Fail(new ApiProblem
        {
            Status = 400,
            Code = "passkey.invalid",
            Detail = invalid,
            Errors = new Dictionary<string, string[]> { ["credential"] = [invalid] },
        }));
        var page = Render<SignInFlow>();

        page.FindAll("button").Single(b => b.TextContent == Text("SignIn.Passkey")).Click();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(invalid);
    }

    /// <summary>
    /// Design 6.2 (owner, 2026-11-17): a sign-in in a browser signed in to another account ends that session; the page says so,
    /// with the new account's name after a colon, and goes on only when asked.
    /// </summary>
    [Fact]
    public void A_passkey_sign_in_that_ended_another_accounts_session_says_so_with_the_name_before_going_on()
    {
        var module = JSInterop.SetupModule("./js/passkeys.js");
        module.Setup<bool>("isSupported").SetResult(true);
        module.Setup<string>("get", _ => true).SetResult("{\"id\":\"x\"}");
        _auth.PasskeySignIn = () =>
        {
            _me.Account = FakeMeApi.Member with { DisplayName = "Rūta Mockutė" };
            return Task.FromResult(ApiResult<SignInResponse>.Ok(new SignInResponse(true)));
        };
        var navigation = Services.GetRequiredService<BunitNavigationManager>();
        var page = Render<SignInFlow>();

        page.FindAll("button").Single(b => b.TextContent == Text("SignIn.Passkey")).Click();

        page.WaitForAssertion(() => page.Find("#other-account-note").TextContent.ShouldBe("Prisijungėte kaip kitas dalyvis: Rūta Mockutė."));
        navigation.History.ShouldBeEmpty("nothing goes on before the person has read it");
        page.Find("#other-account-continue").TextContent.ShouldBe(Text("SignIn.Continue"));
        page.Find("#other-account-continue").Click();
        page.WaitForAssertion(() => new Uri(navigation.Uri).AbsolutePath.ShouldBe("/"));
    }

    [Fact]
    public void A_code_sign_in_that_ended_another_accounts_session_says_so_without_a_name_when_there_is_none()
    {
        _auth.CodeSignIn = () =>
        {
            _me.Account = FakeMeApi.Member with { DisplayName = null };
            return Task.FromResult(ApiResult<SignInResponse>.Ok(new SignInResponse(true)));
        };
        var page = Render<SignInFlow>();
        page.Find("#email").Input(Email);
        page.Find("form").Submit();
        page.WaitForElement("#code").Input("123456");
        page.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("#other-account-note").TextContent.ShouldBe(Text("SignIn.OtherAccount")));
    }

    [Fact]
    public void An_answer_the_client_cannot_read_still_ends_in_a_message()
    {
        _auth.RequestCode = _ => throw new System.Text.Json.JsonException("not JSON");
        var page = Render<SignInFlow>();

        page.Find("#email").Input(Email);
        page.Find("form").Submit();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(Text("Error.Generic"));
    }

    [Fact]
    public void A_failed_sign_out_says_so_and_keeps_the_person_on_the_page()
    {
        const string failed = "Įvyko klaida";
        SignedIn(FakeMeApi.Member);
        _auth.SignOut = () => Task.FromResult(ApiResult.Fail(new ApiProblem { Status = 502, Code = "http.502", Detail = failed }));
        var page = Render<AccountSecurity>();

        page.FindAll("button").Single(b => b.TextContent == Text("SignOut")).Click();

        page.WaitForElement(".note[role=alert]").TextContent.ShouldBe(failed);
        Services.GetRequiredService<BunitNavigationManager>().History.ShouldBeEmpty();
    }

    [Fact]
    public void The_note_component_renders_nothing_without_text()
    {
        Render<Messages>().FindAll(".note").ShouldBeEmpty("the status region is there, empty, so what appears in it is announced");
        Render<Messages>(p => p.Add(m => m.Message, "Klaida")).Find(".note").TextContent.ShouldBe("Klaida");
    }

    /// <summary>The usual answer: a code was emailed.</summary>
    private static readonly ApiResult<RequestCodeResponse> CodeSent = ApiResult<RequestCodeResponse>.Ok(new RequestCodeResponse(false, false));

    private sealed class FakeAuthApi : IAuthApi
    {
        public bool InvitationRequired { get; set; } = true;

        public Task<ApiResult<RegistrationInfoResponse>> GetRegistrationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<RegistrationInfoResponse>.Ok(new RegistrationInfoResponse(InvitationRequired)));

        public Func<RequestCodeRequest, Task<ApiResult<RequestCodeResponse>>> RequestCode { get; set; } = _ => Task.FromResult(CodeSent);

        /// <summary>Every request for a code.</summary>
        public List<RequestCodeRequest> Asked { get; } = [];

        public Task<ApiResult<RequestCodeResponse>> RequestCodeAsync(RequestCodeRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return RequestCode(request);
        }

        /// <summary>The code sign-in's answer: by default the browser held no other account.</summary>
        public Func<Task<ApiResult<SignInResponse>>> CodeSignIn { get; set; } = () => Task.FromResult(ApiResult<SignInResponse>.Ok(new SignInResponse(false)));

        public Task<ApiResult<SignInResponse>> SignInAsync(SignInRequest request, CancellationToken cancellationToken = default) =>
            CodeSignIn();

        public Func<Task<ApiResult>> SignOut { get; set; } = () => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> SignOutAsync(CancellationToken cancellationToken = default) => SignOut();

        public Task<ApiResult<string>> GetPasskeyCreationOptionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<string>.Ok("{}"));

        public Task<ApiResult> AddPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Ok());

        public Task<ApiResult<string>> GetPasskeyRequestOptionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<string>.Ok("{}"));

        public Func<Task<ApiResult<SignInResponse>>> PasskeySignIn { get; set; } = () => Task.FromResult(ApiResult<SignInResponse>.Ok(new SignInResponse(false)));

        public Task<ApiResult<SignInResponse>> SignInWithPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) =>
            PasskeySignIn();
    }

    /// <summary>The account page's follow list (design 8.11.2) with nothing followed.</summary>
    private sealed class NoFollowsApi : Lt2.Api.Contracts.Follows.IFollowsApi
    {
        public Task<ApiResult<Lt2.Api.Contracts.Follows.MyFollowsResponse>> GetMineAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<Lt2.Api.Contracts.Follows.MyFollowsResponse>.Ok(new([], [], [])));

        public Task<ApiResult<Lt2.Api.Contracts.Follows.MyTagsResponse>> GetTagsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<Lt2.Api.Contracts.Follows.MyTagsResponse>.Ok(new([], [], [])));

        public Task<ApiResult<Lt2.Api.Contracts.Follows.FollowingResponse>> GetFollowingAsync(string kind, string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<Lt2.Api.Contracts.Follows.FollowingResponse>.Ok(new(false)));

        public Task<ApiResult> FollowBillAsync(string number, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> UnfollowBillAsync(string number, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> UnfollowFinishedBillsAsync(CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> FollowMpAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> UnfollowMpAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> FollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> UnfollowOrganisationAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> FollowMemberAsync(string profileId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> UnfollowMemberAsync(string profileId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult<Lt2.Api.Contracts.Me.FollowersResponse>> GetBillFollowersAsync(string number, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<Lt2.Api.Contracts.Me.FollowersResponse>.Ok(new(0)));

        public Task<ApiResult<Lt2.Api.Contracts.Follows.NoticeSettingsResponse>> GetNoticesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<Lt2.Api.Contracts.Follows.NoticeSettingsResponse>.Ok(new(true, true)));

        public Task<ApiResult> SetNoticesAsync(Lt2.Api.Contracts.Follows.NoticeSettingsRequest request, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());
    }

    private sealed class FakeMeApi : IMeApi
    {
        public static readonly MeResponse Member = new()
        {
            Id = Guid.NewGuid(),
            Email = Email,
            DisplayName = "Rūta M.",
            VerificationLevel = "email",
            EmailProven = true,
            Roles = ["member"],
            RegistrationComplete = true,
        };

        public static readonly MeResponse Pending = new()
        {
            Id = Guid.NewGuid(),
            Email = Email,
            VerificationLevel = "email",
            EmailProven = true,
            RegistrationComplete = false,
        };

        /// <summary>The signed-in account; <c>null</c> for a visitor (the API answers 401).</summary>
        public MeResponse? Account { get; set; }

        public IReadOnlyList<SessionResponse> Sessions { get; set; } = [];

        public Func<Guid, Task<ApiResult>> EndSession { get; set; } = _ => Task.FromResult(ApiResult.Ok());

        public List<CompleteRegistrationRequest> Completions { get; } = [];

        public Func<CompleteRegistrationRequest, Task<ApiResult>> Complete { get; set; } = _ => Task.FromResult(ApiResult.Ok());

        public int GetCalls { get; private set; }

        public Task<ApiResult<MeResponse>> GetAsync(CancellationToken cancellationToken = default)
        {
            GetCalls++;
            return Task.FromResult(Account is null
                ? ApiResult<MeResponse>.Fail(new ApiProblem { Status = 401, Code = "auth.required" })
                : ApiResult<MeResponse>.Ok(Account));
        }

        public Task<ApiResult> CompleteRegistrationAsync(CompleteRegistrationRequest request, CancellationToken cancellationToken = default)
        {
            Completions.Add(request);
            return Complete(request);
        }

        public List<RoleActivationRequest> Activations { get; } = [];

        public Func<RoleActivationRequest, Task<ApiResult>> Activate { get; set; } = _ => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> ConfirmPasskeyAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> StartStaffSessionAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> StartPasskeySessionAsync(PasskeyCredentialRequest request, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult> ActivateRoleAsync(RoleActivationRequest request, CancellationToken cancellationToken = default)
        {
            Activations.Add(request);
            return Activate(request);
        }

        /// <summary>The positions consents given, in order; each makes the account's consent the one in force.</summary>
        public List<PositionConsentRequest> ConsentsGiven { get; } = [];

        /// <summary>How many times the positions consent was withdrawn; each leaves the account without one.</summary>
        public int Withdrawals { get; private set; }

        public Task<ApiResult> GivePositionConsentAsync(PositionConsentRequest request, CancellationToken cancellationToken = default)
        {
            ConsentsGiven.Add(request);
            Account = Account is { } account ? account with { HasPositionConsent = true, PositionConsentOutdated = false } : null;
            return Task.FromResult(ApiResult.Ok());
        }

        public Task<ApiResult> SendEmailProofCodeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private string? _changesTo;

        public Task<ApiResult> ChangeEmailAsync(EmailChangeRequest request, CancellationToken cancellationToken = default)
        {
            _changesTo = request.Email;
            return Task.FromResult(ApiResult.Ok());
        }

        public Task<ApiResult<EmailChangedResponse>> ConfirmEmailChangeAsync(EmailConfirmRequest request, CancellationToken cancellationToken = default)
        {
            Account = Account! with { Email = _changesTo! };
            return Task.FromResult(ApiResult<EmailChangedResponse>.Ok(new(_changesTo!)));
        }

        public Task<ApiResult> RestoreEmailAsync(EmailRestoreRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public List<TermsAcceptanceRequest> Acceptances { get; } = [];

        public Task<ApiResult> AcceptTermsAsync(TermsAcceptanceRequest request, CancellationToken cancellationToken = default)
        {
            Acceptances.Add(request);
            return Task.FromResult(ApiResult.Ok());
        }

        public Task<ApiResult> WithdrawPositionConsentAsync(CancellationToken cancellationToken = default)
        {
            Withdrawals++;
            Account = Account is { } account ? account with { HasPositionConsent = false, PositionConsentOutdated = false } : null;
            return Task.FromResult(ApiResult.Ok());
        }

        public Task<ApiResult> DeleteAccountAsync(CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());

        public Task<ApiResult<MyInvitationResponse>> GetInvitationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(InvitationProblem is { } problem
                ? ApiResult<MyInvitationResponse>.Fail(problem)
                : ApiResult<MyInvitationResponse>.Ok(new MyInvitationResponse("ABCD-EFGH", "/prisijungti#kodas=ABCD-EFGH", 0, true, null, Needed: InvitationNeeded)));

        public ApiProblem? InvitationProblem { get; set; }

        public bool InvitationNeeded { get; set; } = true;

        public Task<ApiResult<MyInvitationResponse>> ReplaceInvitationAsync(CancellationToken cancellationToken = default) => GetInvitationAsync(cancellationToken);

        public Task<ApiResult<IReadOnlyList<SessionResponse>>> GetSessionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<IReadOnlyList<SessionResponse>>.Ok(Sessions));

        public Task<ApiResult> EndSessionAsync(Guid sessionId, CancellationToken cancellationToken = default) => EndSession(sessionId);

        public Task<ApiResult<IReadOnlyList<KnownBrowserResponse>>> GetKnownBrowsersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult<IReadOnlyList<KnownBrowserResponse>>.Ok([]));

        public Task<ApiResult> ForgetKnownBrowserAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(ApiResult.Ok());
    }

    /// <summary>The names put in the header's account item (design 8.21).</summary>
    private sealed class HeaderName : IPageAccount
    {
        public List<string> Names { get; } = [];

        public Task<MeResponse?> TakeAsync() => Task.FromResult<MeResponse?>(null);

        public Task ShowNameAsync(string name)
        {
            Names.Add(name);
            return Task.CompletedTask;
        }
    }
}
