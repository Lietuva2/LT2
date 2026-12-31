using System.Reflection;
using Bunit;
using Bunit.TestDoubles;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;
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

    /// <summary>The page the provider returns to, with its answer; the tab kept <paramref name="from"/> as the page confirming was started from.</summary>
    private IRenderedComponent<IdentityReturn> Returned(string? from, string answer = "?code=kodas&state=busena")
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", BrowserKeys.Landing).SetResult(from is null ? null : IdentityOrigin.Mark + from);
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + answer);
        return Render<IdentityReturn>();
    }

    private string Address => new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery + new Uri(Services.GetRequiredService<NavigationManager>().Uri).Fragment;

    private int Forgotten => JSInterop.Invocations.Count(i => i.Identifier == "sessionStorage.removeItem" && Equals(i.Arguments[0], BrowserKeys.Landing));

    /// <summary>
    /// Design 6.2 (owner, 2026-12-31): who confirmed goes straight back to where they started, on a bill's page to the line that says it is
    /// done; "Saugumas ir duomenys" only when they started there. An address off the site is not followed.
    /// </summary>
    [Theory]
    [InlineData("/seimas/XVP-0412", "/seimas/XVP-0412#side-confirmed")]
    [InlineData("/paskyra", "/paskyra")]
    [InlineData("/o/pavyzdine-asociacija", "/o/pavyzdine-asociacija")]
    [InlineData("/organizacijos/nauja", "/organizacijos/nauja")]
    [InlineData(null, "/paskyra/saugumas#identity")]
    [InlineData("https://piktas.example/seimas/XVP-0412", "/paskyra/saugumas#identity")]
    public void Who_confirmed_goes_back_to_where_they_started(string? from, string to)
    {
        foreach (var named in new bool?[] { null, true })
        {
            _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm", named)));
            Returned(from).FindAll("#identity-failed, #identity-done").ShouldBeEmpty();
            Address.ShouldBe(to);
        }

        Services.GetRequiredService<BunitNavigationManager>().History.First().Options.ReplaceHistoryEntry.ShouldBeTrue("Back does not bring the used answer");
        Forgotten.ShouldBe(from is null ? 0 : 2, "kept until used");
    }

    /// <summary>A page a sign-in link left in the tab is not where confirming was started; it stays for signing in.</summary>
    [Fact]
    public void A_page_kept_for_signing_in_is_not_gone_back_to()
    {
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm")));
        JSInterop.Setup<string?>("sessionStorage.getItem", BrowserKeys.Landing).SetResult("/seimas/XVP-0412");
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");

        Render<IdentityReturn>();

        Address.ShouldBe("/paskyra/saugumas#identity");
        Forgotten.ShouldBe(0);
    }

    /// <summary>
    /// Design 6.2: the page to go back to is this visit's, from its address, and is kept only for the attempt that starts; a visit without one
    /// clears what an attempt given up left, for a lost passkey too.
    /// </summary>
    [Theory]
    [InlineData("#identity&tikslas=%2Fseimas%2FXVP-0412", "identity:/seimas/XVP-0412")]
    [InlineData("#identity&tikslas=https%3A%2F%2Fpiktas.example%2Fseimas%2FXVP-0412", null)]
    [InlineData("#identity", null)]
    [InlineData("", null)]
    public void Starting_keeps_the_page_this_visit_came_from_and_forgets_an_earlier_one(string fragment, string? kept)
    {
        JSInterop.Setup<string?>("location.toString").SetResult("http://localhost/paskyra/saugumas" + fragment);
        _identity.On("StartAsync", ApiResult<IdentityStartResponse>.Ok(new IdentityStartResponse("https://id.test/authorize")));
        var part = Part(offered: true);
        JSInterop.Invocations.ShouldNotContain(i => i.Identifier.StartsWith("sessionStorage.", StringComparison.Ordinal), "nothing is kept before the press");

        part.Find("#identity-start").Click();

        JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem").Select(i => string.Join('=', i.Arguments))
            .ShouldBe(kept is null ? [] : [BrowserKeys.Landing + "=" + kept]);
        Forgotten.ShouldBe(kept is null ? 1 : 0);
    }

    [Fact]
    public void A_name_that_could_not_be_taken_is_said_before_going_back()
    {
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm", false)));

        var page = Returned("/seimas/XVP-0412");

        page.Find("#identity-done").TextContent.ShouldBe("Tapatybė patvirtinta.");
        page.Find("#identity-name").TextContent.ShouldBe("Patvirtinto vardo gauti nepavyko. Jūsų vardas svetainėje nepasikeitė. Į profilį");
        page.Find("#identity-back").GetAttribute("href").ShouldBe("/seimas/XVP-0412");
    }

    /// <summary>What did not work is read here; trying again from the account's part still ends where it was started.</summary>
    [Theory]
    [InlineData("/seimas/XVP-0412", "/paskyra/saugumas#identity&tikslas=%2Fseimas%2FXVP-0412")]
    [InlineData(null, "/paskyra/saugumas#identity")]
    public void Who_was_not_confirmed_is_told_so_and_may_go_back_or_try_again(string? from, string again)
    {
        var page = Returned(from, "?error=user_cancel&state=busena");

        page.Find("#identity-failed").TextContent.ShouldContain("Tapatybė nepatvirtinta.");
        page.FindAll("#identity-back").Select(a => a.GetAttribute("href")).ShouldBe(from is null ? [] : [from]);
        page.Find("#identity-to-account").GetAttribute("href").ShouldBe(again);
        Address.ShouldStartWith(IdentityRoutes.ReturnPage);

        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Fail(new ApiProblem { Code = "identity.underage", Detail = "Per jaunas." }));
        Returned(from).Find("#identity-failed").TextContent.ShouldBe("Per jaunas.");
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

    [Fact]
    public void The_return_page_takes_the_answer_out_of_the_address_and_sends_it_on()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(IdentityRoutes.ReturnPage + "?code=kodas&state=busena");
        _identity.On("CompleteAsync", ApiResult<IdentityCompleteResponse>.Ok(new IdentityCompleteResponse("confirm")));

        Render<IdentityReturn>();

        JSInterop.Invocations.ShouldContain(i => i.Identifier == "history.replaceState" && i.Arguments.Contains(IdentityRoutes.ReturnPage));
        _identity.Calls.Count.ShouldBe(1, "the answer sent on once");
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
        var page = Returned("/seimas/XVP-0412");
        page.Find("#identity-signed-out").TextContent.ShouldContain("Prisijunkite");
        page.Find("#identity-sign-in").GetAttribute("href").ShouldBe("/prisijungti#tikslas=%2Fseimas%2FXVP-0412", "signing in then brings them back to where they started");
        Forgotten.ShouldBe(1, "in the link, not left for another sign-in");
        _identity.Calls.ShouldBeEmpty();
    }
}
