using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 6.2, "Tapatybės patvirtinimas" on "Saugumas ir duomenys" and the page a provider returns to: nothing where it is not offered, the way to the
/// provider's page, removing it in two presses, and the answer taken out of the address before it is sent.
/// </summary>
public sealed class MyIdentityTests : BunitContext
{
    private static readonly DateTimeOffset ConfirmedAt = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private readonly ApiFake _identity;
    private readonly BunitAuthorizationContext _authorization;

    public MyIdentityTests()
    {
        Services.AddLocalization();
        Services.AddLt2ClientComponents();
        var identity = DispatchProxy.Create<IIdentityConfirmationApi, ApiFake>();
        _identity = (ApiFake)(object)identity;
        Services.AddSingleton(identity);
        _authorization = AddAuthorization();
        _authorization.SetAuthorized("ruta.mockute@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private IRenderedComponent<MyIdentity> Part(bool offered, DateTimeOffset? confirmedAt = null, bool invented = false, Action? changed = null)
    {
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(offered, confirmedAt, invented)));
        return Render<MyIdentity>(p => p.Add(e => e.Changed, () => changed?.Invoke()));
    }

    [Fact]
    public void Nothing_is_shown_where_confirming_is_not_offered_or_before_the_island_runs()
    {
        Part(offered: false).Markup.Trim().ShouldBeEmpty();
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        Part(offered: true).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public void Starting_leads_to_the_providers_page()
    {
        var part = Part(offered: true);
        part.Find("#identity-start").TextContent.ShouldBe("Patvirtinti");
        part.Find("#identity-leads-to").TextContent.ShouldStartWith("Reikės Smart-ID arba Mobile-ID.");
        _identity.On("StartAsync", ApiResult<IdentityStartResponse>.Ok(new IdentityStartResponse("https://id.test/authorize?state=a")));

        part.Find("#identity-start").Click();

        Services.GetRequiredService<NavigationManager>().Uri.ShouldBe("https://id.test/authorize?state=a");
    }

    /// <summary>Design 6.2, "Confirmed name": a box of its own, unticked, only where it is offered; what is ticked goes with the start.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Showing_the_confirmed_name_is_asked_with_an_unticked_box(bool ticked)
    {
        Part(offered: true).FindAll("#identity-show-name").ShouldBeEmpty("not offered");
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, null, false) { NameOffered = true }));
        _identity.On("StartAsync", ApiResult<IdentityStartResponse>.Ok(new IdentityStartResponse("https://id.test/authorize")));
        var part = Render<MyIdentity>();
        part.Find("#identity-show-name").HasAttribute("checked").ShouldBeFalse();
        if (ticked)
        {
            part.Find("#identity-show-name").Change(true);
        }

        part.Find("#identity-start").Click();

        _identity.Arguments.SelectMany(a => a).OfType<IdentityStartRequest>().Single().ShowName.ShouldBe(ticked);
    }

    [Theory]
    [InlineData(true, "Patvirtintą vardą rodysime prie jūsų argumentų ir komentarų. Jis bus matomas ir viešame profilyje, jei jį įjungėte. Į profilį")]
    [InlineData(false, "Patvirtinto vardo gauti nepavyko. Jūsų vardas svetainėje nepasikeitė. Į profilį")]
    [InlineData(null, null)]
    public void The_return_page_says_what_became_of_the_name_when_it_was_asked_for(bool? taken, string? text)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm", taken)));
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, ConfirmedAt, false)));

        Render<IdentityReturn>().FindAll("#identity-name").SingleOrDefault()?.TextContent.ShouldBe(text);
    }

    /// <summary>The name stays public after the confirmation is removed: said also while the site marks no confirmed name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Removing_the_confirmation_says_that_the_confirmed_name_stays(bool marked)
    {
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(
            new IdentityConfirmationResponse(true, ConfirmedAt, false) { NameOffered = marked, NameShown = marked, NameTaken = true }));
        var part = Render<MyIdentity>();
        part.FindAll("#identity-name-shown").Count.ShouldBe(marked ? 1 : 0);
        part.Markup.ShouldNotContain("Vardo neįrašome", Case.Insensitive);
        part.Find("#identity-remove").Click();
        part.Find("#identity-remove-warning").TextContent.ShouldEndWith("Jūsų patvirtintas vardas liks matomas, tik be ženklo. Rodomą vardą pakeisite dalyje „Profilis“.");
    }

    [Fact]
    public void A_trial_site_says_that_nothing_real_is_confirmed()
    {
        var part = Part(offered: true, invented: true);
        part.Find("#identity-start").TextContent.ShouldBe("Patvirtinti išgalvotu asmeniu");
        part.Find("#identity-leads-to").TextContent.ShouldContain("tikra tapatybė netvirtinama");
    }

    [Fact]
    public void A_confirmation_shows_its_day_and_goes_on_the_second_press_also_where_it_is_no_longer_offered()
    {
        var changed = 0;
        var part = Part(offered: false, ConfirmedAt, changed: () => changed++);
        part.Find("#identity-confirmed").TextContent.ShouldBe("Patvirtinta 2026-12-24.");
        part.Find("#identity-remove").Click();
        part.Find("#identity-remove-warning").TextContent.ShouldContain("Jūsų pozicijos liks");
        _identity.On("RemoveAsync", ApiResult.Ok());
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(true, null, false)));

        part.Find("#identity-remove-confirm").Click();

        changed.ShouldBe(1);
        part.FindAll("#identity-start").Count.ShouldBe(1);
    }

    /// <summary>
    /// Design 6.6: the part says the positions are counted at night only while they are, whether a provider or only an administrator
    /// confirms; removing the confirmation is there either way.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_confirmation_says_whether_confirmed_persons_are_counted(bool offered, bool counting)
    {
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(
            new IdentityConfirmationResponse(offered, ConfirmedAt, false, ByAdministrator: !offered) { OnlyByAdministrator = !offered && counting, Counting = counting }));
        var part = Render<MyIdentity>();

        var said = part.Find("#identity-counting").TextContent;
        if (counting)
        {
            said.ShouldStartWith("Prie patvirtintų asmenų jūsų pozicijas įskaičiuojame naktį");
        }
        else
        {
            said.ShouldBe("Patvirtintų asmenų skaičiavimas sustabdytas.");
        }

        part.FindAll("#identity-remove").Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_return_page_takes_the_answer_out_of_the_address_and_sends_it_on(bool counting)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm")));
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(counting, ConfirmedAt, false) { Counting = counting }));

        var page = Render<IdentityReturn>();

        page.Find("#identity-done").TextContent.ShouldBe("Tapatybė patvirtinta.");
        JSInterop.Invocations.ShouldContain(i => i.Identifier == "history.replaceState" && i.Arguments.Contains(IdentityRoutes.ReturnPage));
        page.FindAll("#identity-counting").Count.ShouldBe(counting ? 1 : 0, "said only while confirmed persons are counted");
        _identity.Calls.Count.ShouldBe(2, "the answer sent on once, and whether confirmed persons are counted");
    }

    [Fact]
    public void A_representative_shown_to_be_here_again_goes_on_to_the_passkeys()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("passkey")));

        var page = Render<IdentityReturn>();

        page.Find("#identity-to-passkeys").GetAttribute("href").ShouldBe("/paskyra/saugumas#passkeys");
        page.FindAll("#identity-done").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("representative.identity-required", "Patvirtinta tapatybė būtina tik tiems, kurie veikia organizacijos vardu.")]
    [InlineData(null, "Nuo 2027-02-01 patvirtinta tapatybė būtina tiems, kurie veikia organizacijos vardu.")]
    public void Where_speaking_for_an_organisation_needs_it_the_part_says_so(string? refusal, string text)
    {
        _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(
            new IdentityConfirmationResponse(true, null, false) { RepresentativesFrom = new DateOnly(2027, 2, 1), RepresentativeRefusal = refusal }));
        Render<MyIdentity>().Find("#identity-representing").TextContent.ShouldBe(text);
    }

    /// <summary>
    /// Without a provider the way is an administrator: the step before an organisation's actions leads to this part, so it is there with what
    /// to do and no button; where nothing needs it, the part is left out.
    /// </summary>
    [Fact]
    public void Where_only_an_administrator_confirms_the_part_says_how_once_speaking_for_an_organisation_needs_it()
    {
        IRenderedComponent<MyIdentity> Shown(DateOnly? from)
        {
            _identity.On("GetAsync", ApiResult<IdentityConfirmationResponse>.Ok(new IdentityConfirmationResponse(false, null, false)
            {
                OnlyByAdministrator = true, RepresentativesFrom = from, RepresentativeRefusal = from is null ? null : "representative.identity-required",
            }));
            return Render<MyIdentity>();
        }

        var part = Shown(new DateOnly(2026, 12, 1));
        part.Find("section").Id.ShouldBe("identity");
        part.Find("#identity-by-administrator").TextContent.ShouldBe("Tapatybę galite patvirtinti pas Lietuva 2.0 administratorių, parodę asmens dokumentą. Parašykite mums");
        part.Find("#identity-by-administrator a").GetAttribute("href").ShouldBe("/atsiliepimai");
        part.FindAll("#identity-start").ShouldBeEmpty("there is nowhere to go");
        Shown(null).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public void A_person_who_stopped_or_whose_answer_was_refused_is_told_so()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?error=user_cancel&state=busena");
        Render<IdentityReturn>().Find("#identity-failed").TextContent.ShouldContain("Tapatybė nepatvirtinta.");
        _identity.Calls.ShouldBeEmpty("nothing to send");
    }

    [Fact]
    public void A_person_no_longer_signed_in_is_asked_to_sign_in_and_nothing_is_sent()
    {
        _authorization.SetNotAuthorized();
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");
        Render<IdentityReturn>().Find("#identity-signed-out").TextContent.ShouldContain("Prisijunkite");
        _identity.Calls.ShouldBeEmpty();
    }
}
