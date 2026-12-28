using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace Lt2.IntegrationTests;

/// <summary>
/// The trial switch of design 6.2, <c>Registration:WithoutEmail</c> (owner, 2026-11-27): on a site whose mail is all caught, a new
/// address with a working invitation code is signed in at registration with no code; an account that exists is not.
/// </summary>
public sealed class RegistrationWithoutEmailTests(DatabaseFixture database) : ApiTest(database)
{
    private static readonly Lock Gate = new();
    private static SharedFactory<TrialFactory>? _on;
    private static SharedFactory<TrialFactory>? _off;

    /// <summary>The run's one host with the switch on (mail caught), its memory cache emptied for the test.</summary>
    private TrialFactory On
    {
        get
        {
            lock (Gate)
            {
                _on ??= new SharedFactory<TrialFactory>(() => new TrialFactory(Database, withoutEmail: true));
            }

            return _on.Take();
        }
    }

    /// <summary>The run's one host with the switch off.</summary>
    private TrialFactory Off
    {
        get
        {
            lock (Gate)
            {
                _off ??= new SharedFactory<TrialFactory>(() => new TrialFactory(Database, withoutEmail: false));
            }

            return _off.Take();
        }
    }

    [Fact]
    public async Task A_new_address_is_signed_in_at_once_and_sent_no_code()
    {
        var trial = On;
        using var browser = trial.NewBrowser();
        var email = TestData.Email();

        var answer = await RegisterAsync(browser, email);

        answer.ShouldBe(new RequestCodeResponse(SignedIn: true, AccountChanged: false));
        (await trial.OutboxCountAsync(email)).ShouldBe(0, "nothing is emailed");
        var pending = (await browser.Client.GetFromJsonAsync<MeResponse>(ApiRoutes.Me.Root))!;
        pending.RegistrationComplete.ShouldBeFalse("the name and the declarations come next, as after a code");
        pending.VerificationLevel.ShouldBe("none", "the address is not proven");

        await browser.CompleteRegistrationAsync("Rūta M.");
        var me = (await browser.Client.GetFromJsonAsync<MeResponse>(ApiRoutes.Me.Root))!;
        me.RegistrationComplete.ShouldBeTrue();
        me.Roles.ShouldBe(["member"]);
        (me.VerificationLevel, me.EmailProven).ShouldBe(("none", false));
        me.PasskeyCount.ShouldBe(0);
    }

    /// <summary>
    /// An MP's official address is never signed in without email (design 6.2, 8.5.2), invitation code or not: it gets the
    /// registration's take-over link, which on a trial the team reads in the mail catcher.
    /// </summary>
    [Fact]
    public async Task An_official_address_with_an_invitation_code_gets_the_takeover_link_and_no_session()
    {
        var trial = On;
        await Database.ForgetAccountAsync(MpSteps.Berzinyte.Address);
        using var browser = trial.NewBrowser();
        try
        {
            var answer = await RegisterAsync(browser, MpSteps.Berzinyte.Address);

            answer.ShouldBe(new RequestCodeResponse(SignedIn: false, AccountChanged: false));
            (await Database.TakeoverTokenAsync(MpSteps.Berzinyte.Address, atRegistration: true)).ShouldNotBeNullOrEmpty();
            using var me = await browser.Client.GetAsync(ApiRoutes.Me.Root);
            me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "nobody is signed in by typing an MP's address");
        }
        finally
        {
            await Database.ForgetAccountAsync(MpSteps.Berzinyte.Address);
        }
    }

    [Fact]
    public async Task A_registered_address_gets_a_code_as_everywhere_and_no_session()
    {
        var trial = On;
        var email = TestData.Email();
        using (var owner = trial.NewBrowser())
        {
            (await RegisterAsync(owner, email)).SignedIn.ShouldBeTrue();
            await owner.CompleteRegistrationAsync();
        }

        using var stranger = trial.NewBrowser();
        var answer = await RegisterAsync(stranger, email);

        answer.ShouldBe(new RequestCodeResponse(SignedIn: false, AccountChanged: false));
        (await trial.LatestCodeAsync(email)).ShouldNotBeNull("the code goes to the address, as everywhere");
        using var me = await stranger.Client.GetAsync(ApiRoutes.Me.Root);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "typing a registered address never signs anyone in");
    }

    [Fact]
    public async Task A_pending_address_already_proven_gets_a_code_and_no_session()
    {
        var trial = Off;
        var email = TestData.Email();
        using (var owner = trial.NewBrowser())
        {
            await owner.RegisterAndSignInAsync(email, complete: false);
        }

        var onTrial = On;
        using var stranger = onTrial.NewBrowser();

        (await RegisterAsync(stranger, email)).SignedIn.ShouldBeFalse();
        using var me = await stranger.Client.GetAsync(ApiRoutes.Me.Root);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>While registering needs an invitation, the last step asks for its code; the address is signed in all the same.</summary>
    [Fact]
    public async Task Without_an_invitation_that_works_a_new_address_is_signed_in_and_the_last_step_asks_for_one()
    {
        var trial = On;
        foreach (var code in new[] { "ZZZZ-ZZZZ", null })
        {
            using var browser = trial.NewBrowser();
            (await RegisterAsync(browser, TestData.Email(), code)).SignedIn.ShouldBeTrue();
            (await browser.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).InvitationNeeded.ShouldBeTrue();
            using (var refused = await CompleteAsync(browser, code))
            {
                await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code is null ? "invitation.required" : "invitation.invalid");
            }

            using var completed = await CompleteAsync(browser, TestData.Invitation);
            completed.StatusCode.ShouldBe(HttpStatusCode.NoContent, await completed.Content.ReadAsStringAsync());
        }

        static Task<HttpResponseMessage> CompleteAsync(TestBrowser browser, string? code) => browser.SendAsync(
            HttpMethod.Put, ApiRoutes.Me.Registration, new CompleteRegistrationRequest { ConfirmsAdult = true, AcceptsTerms = true, InvitationCode = code });
    }

    /// <summary>The page's own form (design 6.2): signed in already, so the page goes on to the name and the consents.</summary>
    [Fact]
    public async Task The_sign_in_pages_form_signs_a_new_address_in_and_goes_on_to_the_last_step()
    {
        var trial = On;
        using var browser = trial.NewBrowser();

        using (var posted = await browser.PostSignInFormAsync(TestData.Email()))
        {
            posted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            posted.Headers.Location!.ToString().ShouldEndWith("/prisijungti");
        }

        var page = System.Net.WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/prisijungti"));
        page.ShouldContain("2 žingsnis iš 2");
        page.ShouldContain("id=\"complete-invite\"", customMessage: "the closed trial's code is asked for here");
    }

    [Fact]
    public async Task Without_the_switch_a_registration_answers_that_a_code_was_sent()
    {
        using var browser = NewBrowser();
        var email = TestData.Email();

        (await RegisterAsync(browser, email)).ShouldBe(new RequestCodeResponse(SignedIn: false, AccountChanged: false));
        (await Factory.LatestCodeAsync(email)).ShouldNotBeNull();
    }

    [Fact]
    public async Task A_site_whose_mail_is_not_caught_does_not_start_with_the_switch_on()
    {
        await using var site = new TrialFactory(Database, withoutEmail: true, caught: false);

        Should.Throw<InvalidOperationException>(() => site.CreateClient())
            .Message.ShouldContain("Registration:WithoutEmail");
    }

    [Fact]
    public async Task A_site_whose_data_is_not_declared_invented_does_not_start_with_the_switch_on()
    {
        await using var site = new TrialFactory(Database, withoutEmail: true, caught: true, demo: false);

        Should.Throw<InvalidOperationException>(() => site.CreateClient())
            .Message.ShouldContain("Demo:Allowed");
    }

    [Fact]
    public async Task While_registering_needs_no_invitation_a_new_address_registers_without_one()
    {
        // The setting is changed through the main host; taking the trial's afterwards empties its short copy of the settings.
        var admin = (await AdministratorAsync()).Browser;
        await using (await admin.WithSettingAsync("Registration:RequireInvitation", false))
        {
            var trial = On;
            using var browser = trial.NewBrowser();
            var email = TestData.Email();
            (await RegisterAsync(browser, email, code: null)).ShouldBe(new RequestCodeResponse(SignedIn: true, AccountChanged: false));
            (await browser.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root)).InvitationNeeded.ShouldBeFalse();
            await browser.CompleteRegistrationAsync();

            using var stranger = trial.NewBrowser();
            (await RegisterAsync(stranger, email, code: null)).SignedIn.ShouldBeFalse("a registered address never signs anyone in");
        }
    }

    /// <summary>
    /// Design 6.2: a confirmed identity and a proven address are two things. Removing the confirmation never says that an address no code
    /// reached is proven, and proving it later takes nothing from the confirmation.
    /// </summary>
    [Fact]
    public async Task The_level_follows_the_confirmed_identity_and_the_proven_address_in_either_order()
    {
        // The administrator's work is done through the main host; taking the trial's afterwards empties its short copy of the settings.
        var admin = (await AdministratorAsync()).Browser;
        await using var on = await admin.WithSettingAsync("Identity:Enabled", true);
        var trial = On;
        using var browser = trial.NewBrowser();
        var email = TestData.Email();
        await RegisterAsync(browser, email);
        await browser.CompleteRegistrationAsync();
        async Task<(string, bool)> LevelAsync()
        {
            var me = await browser.GetJsonAsync<MeResponse>(ApiRoutes.Me.Root);
            return (me.VerificationLevel, me.EmailProven);
        }

        async Task ByHandAsync(string route, object request)
        {
            using var done = await admin.PostAsync(route, request);
            done.StatusCode.ShouldBe(HttpStatusCode.NoContent, await done.Content.ReadAsStringAsync());
        }

        // The code is of somebody born in 1800.
        Task ConfirmAsync() => ByHandAsync(ApiRoutes.Admin.ConfirmIdentity, new ConfirmIdentityRequest { Email = email, PersonalCode = "18001010035" });
        Task RemoveAsync() => ByHandAsync(ApiRoutes.Admin.RemoveIdentity, new RemoveIdentityRequest { Email = email });

        await ConfirmAsync();
        (await LevelAsync()).ShouldBe(("person", false));
        await RemoveAsync();
        (await LevelAsync()).ShouldBe(("none", false), "nobody typed a code sent to it");

        await ConfirmAsync();
        using (await trial.CodeSessionAsync(email))
        {
            (await LevelAsync()).ShouldBe(("person", true), "proving the address leaves the person confirmed");
        }

        await RemoveAsync();
        (await LevelAsync()).ShouldBe(("email", true));
        await browser.DeleteAccountAsync();
    }

    private static async Task<RequestCodeResponse> RegisterAsync(TestBrowser browser, string email, string? code = TestData.Invitation)
    {
        using var response = await browser.PostAsync(ApiRoutes.Auth.Code, new RequestCodeRequest { Email = email, InvitationCode = code });
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RequestCodeResponse>())!;
    }

    /// <summary>The web application with the trial switch on or off, its mail caught or not, its data declared invented or not.</summary>
    private sealed class TrialFactory(DatabaseFixture database, bool withoutEmail, bool caught = true, bool demo = true) : Lt2Factory(database)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Registration:WithoutEmail", withoutEmail ? "true" : "false");
            builder.UseSetting("Email:Caught", caught ? "true" : "false");
            builder.UseSetting("Demo:Allowed", demo ? "true" : "false");
        }
    }
}
