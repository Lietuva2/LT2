using System.Reflection;
using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.25.9, 8.28.5: a save of "Profilis" refused after a change made elsewhere shows what holds now, and never ticks
/// "Rodyti viešame profilyje" for a party the member did not tick it for.
/// </summary>
public sealed class MyProfileTests : BunitContext
{
    private const string Reform = "Reformų partija";
    private const string Union = "Pilietinė sąjunga";

    private readonly ApiFake _profiles;

    public MyProfileTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        var profiles = DispatchProxy.Create<IProfilesApi, ApiFake>();
        _profiles = (ApiFake)(object)profiles;
        Services.AddSingleton(profiles);
        MeFakes.Add(Services);
        AddAuthorization().SetAuthorized("narys@pavyzdys.test");
        JSInterop.Mode = JSRuntimeMode.Loose;
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private static MyProfileResponse Held(string? party, bool shown) =>
        new() { DisplayName = "Rūta Mockutė", ProfileId = "7k3qm2x9ab", Party = party, PartyPublic = shown, PartyChoices = [Reform, Union], PartyGroupMinimum = 5 };

    /// <summary>The form opened on <paramref name="opened"/>, its first save refused for the party's consent while <paramref name="now"/> holds.</summary>
    private IRenderedComponent<MyProfile> Opened(MyProfileResponse opened, MyProfileResponse now)
    {
        _profiles.OnEach("GetMineAsync", ApiResult<MyProfileResponse>.Ok(opened), ApiResult<MyProfileResponse>.Ok(now));
        _profiles.OnEach("SaveAsync",
            ApiResult<MyProfileResponse>.Fail(new ApiProblem { Status = 400, Code = "party.consent-required", Errors = new Dictionary<string, string[]> { ["partyConsent"] = ["Reikia sutikimo."] } }),
            ApiResult<MyProfileResponse>.Ok(now with { Party = Union }));
        return Render<MyProfile>();
    }

    private ProfileRequest Sent() => (ProfileRequest)_profiles.Arguments[_profiles.Calls.ToList().LastIndexOf("SaveAsync")][0]!;

    private void Refused(IRenderedComponent<MyProfile> form)
    {
        form.Find("form").Submit();
        form.WaitForAssertion(() => _profiles.Calls.CountOf("GetMineAsync").ShouldBe(2));
        form.WaitForAssertion(() => form.Find("#party-consent-error"));
    }

    private static bool Ticked(IRenderedComponent<MyProfile> form) => form.Find("#party-public").HasAttribute("checked");

    [Fact]
    public void One_party_made_public_elsewhere_never_ticks_the_box_beside_another_chosen_here()
    {
        var form = Opened(Held(Reform, shown: false), now: Held(Reform, shown: true));
        form.Find("#party-choice").Change(Union);
        Refused(form);

        form.Find("#party-choice").GetAttribute("value").ShouldBe(Union);
        Ticked(form).ShouldBeFalse("nobody ticked it for this party");
        form.Find("#party-consent").Change(true);
        form.Find("form").Submit();
        form.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(2));
        (Sent().Party, Sent().PartyConsent, Sent().PartyPublic, Sent().PartyPublicConsentVersion).ShouldBe((Union, true, false, null));
    }

    [Fact]
    public void The_box_ticked_beside_the_party_chosen_here_stays_and_is_sent()
    {
        var form = Opened(Held(Reform, shown: false), now: Held(Reform, shown: true));
        form.Find("#party-choice").Change(Union);
        form.Find("#party-public").Change(true);
        Refused(form);

        Ticked(form).ShouldBeTrue();
        form.Find("#party-consent").Change(true);
        form.Find("form").Submit();
        form.WaitForAssertion(() => _profiles.Calls.CountOf("SaveAsync").ShouldBe(2));
        (Sent().Party, Sent().PartyPublic, Sent().PartyPublicConsentVersion).ShouldBe((Union, true, PartyPublicLimits.ConsentVersion));
    }

    [Theory]
    [InlineData(Reform, false, Reform, true, true)] // shown elsewhere meanwhile
    [InlineData(Reform, true, Reform, false, false)] // hidden elsewhere meanwhile
    [InlineData(Reform, true, Union, false, false)] // another party elsewhere, not shown
    [InlineData(Reform, false, Union, true, true)] // another party elsewhere, shown
    public void A_party_and_a_box_nobody_touched_here_show_what_holds_now(string party, bool shown, string partyNow, bool shownNow, bool ticked)
    {
        var form = Opened(Held(party, shown), Held(partyNow, shownNow));
        form.Find("form").Submit();
        form.WaitForAssertion(() => _profiles.Calls.CountOf("GetMineAsync").ShouldBe(2));
        form.WaitForAssertion(() => form.Find("#party-choice").GetAttribute("value").ShouldBe(partyNow));
        Ticked(form).ShouldBe(ticked);
    }
}
