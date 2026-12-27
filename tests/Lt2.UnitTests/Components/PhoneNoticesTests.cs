using Bunit;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;
using Lt2.Web.Client;
using Lt2.Web.Client.Appeals;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.34: the account page's sheet "Pranešimai telefone". What it offers follows from what the browser can do; turning on
/// asks the browser first and tells the site only then; "this device" is the one whose id the browser itself knows.
/// </summary>
public sealed class PhoneNoticesTests : BunitContext
{
    private const string Mine = "aaaa";
    private const string Lost = "bbbb";
    private readonly ApiFake _api;
    private readonly BunitJSModuleInterop _browser;

    public PhoneNoticesTests()
    {
        Services.AddLocalization();
        Services.AddLt2Validators();
        Services.AddLt2ClientComponents();
        var api = System.Reflection.DispatchProxy.Create<IPhoneNoticesApi, ApiFake>();
        _api = (ApiFake)(object)api;
        Services.AddSingleton(api);
        Answers("key");
        _browser = JSInterop.SetupModule("./js/lt2-push.js");
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    private void Answers(string? key, params string[] devices) =>
        _api.On("GetAsync", ApiResult<PhoneNoticesResponse>.Ok(new PhoneNoticesResponse(
            key, devices.Select(d => new PhoneDeviceResponse(d, "apple", new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero))).ToList())));

    private void BrowserIs(string support, string? deviceId = null) =>
        _browser.Setup<PhoneState>("state", "key").SetResult(new PhoneState(support, deviceId));

    [Fact]
    public void A_site_without_a_key_shows_nothing()
    {
        Answers(null);
        Render<PhoneNotices>().Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    public void Before_the_island_runs_the_button_is_there_and_disabled()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var cut = Render<PhoneNotices>();
        cut.Find("#phone-notices-title").TextContent.ShouldBe("Pranešimai telefone");
        cut.Find("#phone-enable").HasAttribute("disabled").ShouldBeTrue();
    }

    [Theory]
    [InlineData("home-screen", "#phone-home-screen", "Add to Home Screen")]
    [InlineData("unsupported", "#phone-unsupported", "Ši naršyklė pranešimų rodyti negali.")]
    [InlineData("blocked", "#phone-blocked", "užblokuoti")]
    public void A_browser_that_cannot_show_them_says_what_to_do_instead_of_a_button(string support, string element, string text)
    {
        BrowserIs(support);
        var cut = Render<PhoneNotices>();
        cut.Find(element).TextContent.ShouldContain(text);
        cut.FindAll("#phone-enable").ShouldBeEmpty();
    }

    [Fact]
    public void Turning_on_gives_the_site_the_browsers_subscription_and_shows_this_device_as_on()
    {
        BrowserIs("ready");
        _browser.Setup<PhoneEnabled>("enable", "key").SetResult(new PhoneEnabled("on", Mine, "https://web.push.apple.com/x", "p", "a"));
        _api.On("AddDeviceAsync", ApiResult.Ok());
        var cut = Render<PhoneNotices>();
        Answers("key", Mine);
        cut.Find("#phone-enable").Click();
        cut.WaitForAssertion(() => cut.Find("#phone-on"));
        var sent = (PhoneDeviceRequest)_api.Arguments[_api.Calls.IndexOf("AddDeviceAsync")][0]!;
        (sent.Endpoint, sent.P256dh, sent.Auth).ShouldBe(("https://web.push.apple.com/x", "p", "a"));
        cut.Markup.ShouldContain("Netrukus ateis pirmas pranešimas.");
        cut.FindAll("#phone-devices").ShouldBeEmpty("this device is not listed among the others");
    }

    [Theory]
    [InlineData("blocked", "užblokuoti")]
    [InlineData("dismissed", "paspauskite „Leisti“")]
    [InlineData("failed", "įjungti nepavyko")]
    public void A_browser_that_did_not_subscribe_tells_the_site_nothing(string outcome, string text)
    {
        BrowserIs("ready");
        _browser.Setup<PhoneEnabled>("enable", "key").SetResult(new PhoneEnabled(outcome));
        var cut = Render<PhoneNotices>();
        cut.Find("#phone-enable").Click();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain(text));
        _api.Calls.ShouldNotContain("AddDeviceAsync");
    }

    [Fact]
    public void A_subscription_the_site_refuses_is_ended_in_the_browser_again()
    {
        BrowserIs("ready");
        _browser.Setup<PhoneEnabled>("enable", "key").SetResult(new PhoneEnabled("on", Mine, "https://push.pavyzdys.test/x", "p", "a"));
        var ended = _browser.SetupVoid("disable").SetVoidResult();
        _api.On("AddDeviceAsync", ApiResult.Fail(new ApiProblem { Code = "push.browser-unsupported", Detail = "Į šią naršyklę pranešimų siųsti negalime." }));
        var cut = Render<PhoneNotices>();
        cut.Find("#phone-enable").Click();
        cut.WaitForAssertion(() => cut.Markup.ShouldContain("Į šią naršyklę pranešimų siųsti negalime."));
        ended.Invocations.Count.ShouldBe(1);
        cut.Find("#phone-enable").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public void Turning_off_forgets_the_device_and_ends_the_browsers_subscription()
    {
        Answers("key", Mine, Lost);
        BrowserIs("ready", Mine);
        var ended = _browser.SetupVoid("disable").SetVoidResult();
        _api.On("RemoveDeviceAsync", ApiResult.Ok());
        var cut = Render<PhoneNotices>();
        cut.FindAll("#phone-devices li").Count.ShouldBe(1);
        Answers("key", Lost);
        cut.Find("#phone-disable").Click();
        cut.WaitForAssertion(() => cut.Find("#phone-enable"));
        _api.Arguments[_api.Calls.IndexOf("RemoveDeviceAsync")][0].ShouldBe(Mine);
        ended.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public void A_lost_phone_is_removed_from_another_device_and_this_browser_keeps_its_own()
    {
        Answers("key", Mine, Lost);
        BrowserIs("ready", Mine);
        _api.On("RemoveDeviceAsync", ApiResult.Ok());
        var cut = Render<PhoneNotices>();
        cut.Find("#phone-devices").TextContent.ShouldContain("įjungta 2026-11-19");
        Answers("key", Mine);
        cut.Find("#phone-devices button").Click();
        cut.WaitForAssertion(() => cut.FindAll("#phone-devices").ShouldBeEmpty());
        _api.Arguments[_api.Calls.IndexOf("RemoveDeviceAsync")][0].ShouldBe(Lost);
        cut.Find("#phone-on");
        _browser.Invocations.ShouldNotContain(i => i.Identifier == "disable");
    }

    [Fact]
    public void A_browser_subscribed_for_another_account_counts_as_off()
    {
        BrowserIs("ready", Mine);
        var cut = Render<PhoneNotices>();
        cut.Find("#phone-enable").HasAttribute("disabled").ShouldBeFalse();
        cut.FindAll("#phone-on").ShouldBeEmpty();
    }
}
