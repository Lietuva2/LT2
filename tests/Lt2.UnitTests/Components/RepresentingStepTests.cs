using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Organisations;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 6.2, "Speaking for an organisation": the step shown where the action would be (the identity, then the passkey, made here when the
/// account has none), and on "Saugumas ir duomenys" the locked passkeys with the ways to replace a lost one.
/// </summary>
public sealed class RepresentingStepTests : BunitContext
{
    private readonly ApiFake _identity;
    private readonly ApiFake _me;
    private readonly ApiFake _auth;

    public RepresentingStepTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        _identity = Add<IIdentityConfirmationApi>();
        _auth = Add<IAuthApi>();
        _me = MeFakes.Add(Services);
        AddAuthorization().SetAuthorized("ruta.mockute@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private ApiFake Add<T>()
        where T : class
    {
        var api = DispatchProxy.Create<T, ApiFake>();
        Services.AddSingleton(api);
        return (ApiFake)(object)api;
    }

    private void MeIs(string? change, int passkeys = 1) =>
        _me.On("GetAsync", ApiResult<MeResponse>.Ok(MeFakes.Member with { PasskeyCount = passkeys, PasskeyChange = change }));

    private IRenderedComponent<PasskeyLock> Lock() => Render<PasskeyLock>(p => p.AddChildContent("<button id=\"add\">Sukurti</button>"));

    [Fact]
    public void Nothing_is_shown_when_nothing_is_missing()
    {
        Render<RepresentingStep>(p => p.Add(s => s.Refusal, null)).Markup.Trim().ShouldBeEmpty();
        Render<RepresentingStep>(p => p.Add(s => s.Refusal, "organisation.blocked")).Markup.Trim().ShouldBeEmpty("another refusal is the page's to say");
    }

    [Fact]
    public void A_missing_identity_leads_to_the_accounts_part()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/o/pavyzdine-asociacija");
        var step = Render<RepresentingStep>(p => p.Add(s => s.Refusal, "representative.identity-required"));
        step.Find("#representing-identity a").GetAttribute("href").ShouldBe("/paskyra/saugumas#identity&tikslas=%2Fo%2Fpavyzdine-asociacija", "and brings the person back here");
        step.FindAll("button").ShouldBeEmpty();
    }

    [Fact]
    public void An_account_with_a_passkey_signs_in_with_it_here_and_may_say_it_is_lost()
    {
        MeIs(null);
        var step = Render<RepresentingStep>(p => p.Add(s => s.Refusal, "representative.passkey-required").Add(s => s.IdPrefix, "org-"));
        step.Find("#org-passkey-step-text").TextContent.ShouldBe("Kad veiktumėte organizacijos vardu, prisijunkite prieigos raktu.");
        step.Find("#org-representing-lost").GetAttribute("href").ShouldBe("/paskyra/saugumas#passkeys");
    }

    [Fact]
    public void An_account_without_a_passkey_makes_one_here_and_then_signs_in_with_it()
    {
        MeIs(null, passkeys: 0);
        _auth.On("GetPasskeyCreationOptionsAsync", ApiResult<string>.Ok("{}"));
        _auth.On("AddPasskeyAsync", ApiResult.Ok());
        var module = JSInterop.SetupModule("./js/passkeys.js");
        module.Setup<bool>("isSupported").SetResult(true);
        module.Setup<string>("create", _ => true).SetResult("{\"id\":\"key\"}");
        var step = Render<RepresentingStep>(p => p.Add(s => s.Refusal, "representative.passkey-required"));

        step.Find("#representing-create-passkey").Click();

        step.WaitForAssertion(() => step.FindAll("#passkey-step-confirm").Count.ShouldBe(1));
        step.FindAll("#representing-create").ShouldBeEmpty();
    }

    [Fact]
    public void The_button_that_makes_a_passkey_stands_alone_for_everyone_else()
    {
        MeIs(null);
        var part = Lock();
        part.FindAll("#add").Count.ShouldBe(1);
        part.FindAll("#passkeys-locked, #passkeys-replace").ShouldBeEmpty();
    }

    [Fact]
    public void Locked_passkeys_offer_the_passkey_step_the_provider_and_an_administrators_code()
    {
        MeIs("locked");
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, DateTimeOffset.UnixEpoch, false)));
        _identity.On("StartAsync", ApiResult<IdentityStartResponse>.Ok(new IdentityStartResponse("https://id.test/authorize?state=a")));
        _identity.On("UsePasskeyCodeAsync", ApiResult.Ok());
        var part = Lock();
        part.FindAll("#add").ShouldBeEmpty();
        part.FindAll("#lock-passkey-step-confirm").Count.ShouldBe(1);

        part.Find("#passkey-lost-code").Input("ne kodas");
        part.Find("#passkey-lost-form").Submit();
        part.FindAll(".field--error").Count.ShouldBe(1);
        _identity.Calls.ShouldNotContain("UsePasskeyCodeAsync", "a code of another shape is not sent");

        part.Find("#passkey-lost-start").Click();
        ((IdentityStartRequest)_identity.Arguments[_identity.Calls.IndexOf("StartAsync")][0]!).Purpose.ShouldBe("passkey");
        Services.GetRequiredService<NavigationManager>().Uri.ShouldBe("https://id.test/authorize?state=a");
    }

    [Fact]
    public void Once_the_person_was_shown_to_be_here_the_new_passkey_replaces_the_others()
    {
        MeIs("replaces");
        var part = Lock();
        part.Find("#passkeys-replace").TextContent.ShouldContain("jis pakeis ankstesnius");
        part.FindAll("#add").Count.ShouldBe(1);
    }

    [Fact]
    public void Somebody_who_has_not_confirmed_is_not_sent_to_the_provider()
    {
        MeIs("locked");
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, null, false)));
        Lock().FindAll("#passkey-lost-start").ShouldBeEmpty();
    }
}
