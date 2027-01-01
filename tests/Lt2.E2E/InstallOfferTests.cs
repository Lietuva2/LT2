using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.34.3 (owner, 2026-12-31): the way to put the site on a phone's home screen: the line after "Sekti" on a bill and the item of the
/// account menu. The browser's own install window cannot be driven, so its event is made here and its call recorded.
/// </summary>
public sealed class InstallOfferTests : E2ETest
{
    private const string Bill = "/seimas/XVP-0412";

    private const string Android = "Mozilla/5.0 (Linux; Android 16; Pixel 9) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Mobile Safari/537.36";
    private const string IPhone = "Mozilla/5.0 (iPhone; CPU iPhone OS 26_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.1 Mobile/15E148 Safari/604.1";

    /// <summary>What Chrome on Android sends when the site can be installed; <c>window.prompts</c> counts the windows opened.</summary>
    private const string CanInstall = """
        () => {
          const e = new Event('beforeinstallprompt', { cancelable: true });
          e.prompt = async () => { window.prompts = (window.prompts ?? 0) + 1; };
          e.userChoice = Promise.resolve({ outcome: window.answer ?? 'dismissed' });
          window.dispatchEvent(e);
          return e.defaultPrevented;
        }
        """;

    private static async Task<IPage> MemberOnAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await PasskeyTests.RegisterAsync(page, "Diegianti Narė");
        await OpenBillAsync(page);
        return page;
    }

    private static async Task OpenBillAsync(IPage page)
    {
        await page.GotoAsync(E2ESteps.Base + Bill);
        await Assertions.Expect(page.Locator("#follow-toggle-bill")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
    }

    private static async Task<IBrowserContext> PhoneAsync(string agent) => await (await E2ERun.BrowserAsync()).NewContextAsync(new()
    {
        IgnoreHTTPSErrors = true, IsMobile = true, HasTouch = true, UserAgent = agent, ViewportSize = new() { Width = 390, Height = 844 },
    });

    private static async Task FollowAsync(IPage page, bool follow = true)
    {
        await page.Locator("#follow-toggle-bill").TapAsync();
        await Assertions.Expect(page.Locator("#follow-toggle-bill")).ToHaveAttributeAsync("aria-pressed", follow ? "true" : "false");
    }

    [E2EFact]
    public async Task On_an_iphone_following_a_bill_offers_the_steps_and_never_again_once_answered()
    {
        await using var context = await PhoneAsync(IPhone);
        var page = await MemberOnAsync(context);
        var offer = page.Locator("#install-offer");
        var steps = page.Locator("#install-steps");
        await Assertions.Expect(offer).ToBeHiddenAsync();

        await FollowAsync(page);
        await Assertions.Expect(offer).ToBeVisibleAsync();
        await E2ESteps.NoSidewaysScrollAsync(page);
        (await page.EvaluateAsync<string?>("() => localStorage.getItem('lt2-install')")).ShouldBeNull("nothing is kept before the person answers");

        await offer.GetByRole(AriaRole.Button, new() { Name = "Kaip pridėti" }).TapAsync();
        await Assertions.Expect(steps).ToContainTextAsync("Add to Home Screen");
        await Assertions.Expect(steps.Locator("li:visible")).ToHaveCountAsync(4);
        await steps.GetByRole(AriaRole.Button, new() { Name = "Uždaryti" }).TapAsync();
        await Assertions.Expect(steps).ToBeHiddenAsync();
        await Assertions.Expect(offer).ToBeHiddenAsync();

        await OpenBillAsync(page);
        await FollowAsync(page, follow: false);
        await FollowAsync(page);
        await Assertions.Expect(offer).ToBeHiddenAsync();

        // The menu keeps the way, and the focus comes back to its button.
        await page.Locator("#account-toggle").TapAsync();
        await page.Locator("#nav-install").TapAsync();
        await Assertions.Expect(steps).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(steps).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#account-toggle")).ToBeFocusedAsync();

        // So does "Profilis", also once its island has started.
        await page.GotoAsync(E2ESteps.Base + "/paskyra");
        await SignUpTests.WaitForInteractivityAsync(page);
        var part = page.Locator("#install-part");
        await Assertions.Expect(part).ToBeVisibleAsync();
        await part.GetByRole(AriaRole.Button, new() { Name = "Kaip pridėti" }).TapAsync();
        await Assertions.Expect(steps).ToBeVisibleAsync();
        await steps.GetByRole(AriaRole.Button, new() { Name = "Uždaryti" }).TapAsync();
        await Assertions.Expect(part).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task On_android_the_button_opens_the_phones_own_window_and_nothing_is_offered_once_installed()
    {
        await using var context = await PhoneAsync(Android);
        var page = await MemberOnAsync(context);
        var offer = page.Locator("#install-offer");
        await FollowAsync(page);
        await offer.Locator("[data-install-close]").TapAsync();
        await Assertions.Expect(offer).ToBeHiddenAsync();

        // Without the browser's event, the steps; with it, the browser's window, which opens once.
        await page.Locator("#account-toggle").TapAsync();
        await page.Locator("#nav-install").TapAsync();
        await Assertions.Expect(page.Locator("#install-steps li:visible")).ToHaveCountAsync(3);
        await page.Locator("#install-steps [data-install-done]").TapAsync();
        (await page.EvaluateAsync<bool>(CanInstall)).ShouldBeTrue("the browser's own bar stays away");
        await page.EvaluateAsync("() => { window.answer = 'accepted'; }");
        await page.EvaluateAsync<bool>(CanInstall);
        await page.Locator("#account-toggle").TapAsync();
        await page.Locator("#nav-install").TapAsync();
        await page.WaitForFunctionAsync("() => window.prompts === 1");
        await Assertions.Expect(page.Locator("#install-steps")).ToBeHiddenAsync();
        await page.Locator("#account-toggle").TapAsync();
        await Assertions.Expect(page.Locator("#nav-sign-out")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#nav-install")).ToBeHiddenAsync();
    }

    /// <summary>Owner, 2026-12-31: a vote offers it too, where the person can see it, on the bill's page and in a list.</summary>
    [E2ETheory]
    [InlineData(Bill, "#side-for")]
    [InlineData("/projektai", ".tl-ask__sides .btn--for")]
    public async Task A_vote_offers_it_too_in_sight_of_the_button(string path, string button)
    {
        await using var context = await PhoneAsync(IPhone);
        var page = await MemberOnAsync(context);
        await page.GotoAsync(E2ESteps.Base + path);
        var side = page.Locator(button).First;
        await Assertions.Expect(side).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        var offer = page.Locator("#install-offer");
        await side.TapAsync();
        await page.Locator("dialog[open] input[type=checkbox]").CheckAsync();
        await Assertions.Expect(offer).ToBeHiddenAsync();
        await page.Locator("dialog[open] .btn--for").TapAsync();
        await Assertions.Expect(side).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(offer).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    /// <summary>The offer belongs to the visit on which the person pressed: it does not wait for them to come back.</summary>
    [E2EFact]
    public async Task Leaving_the_page_ends_the_offer_and_a_new_press_makes_it_again()
    {
        await using var context = await PhoneAsync(Android);
        var page = await MemberOnAsync(context);
        var offer = page.Locator("#install-offer");
        await FollowAsync(page);
        await Assertions.Expect(offer).ToBeVisibleAsync();
        await page.Locator("#bar-projects").TapAsync();
        await Assertions.Expect(page).ToHaveURLAsync(E2ESteps.Base + "/projektai");
        await Assertions.Expect(offer).ToBeHiddenAsync();
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#follow-toggle-bill")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await Assertions.Expect(offer).ToBeHiddenAsync();
        await FollowAsync(page, follow: false);
        await FollowAsync(page);
        await Assertions.Expect(offer).ToBeVisibleAsync();

        // A page the browser kept whole and gives back on a return (the back/forward cache, which a driven browser does not use).
        await page.EvaluateAsync("() => { for (const name of ['pagehide', 'pageshow']) dispatchEvent(new PageTransitionEvent(name, { persisted: true })); }");
        await Assertions.Expect(offer).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task On_a_computer_and_in_another_apps_browser_nothing_is_offered()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await MemberOnAsync(context);
        await page.Locator("#follow-toggle-bill").ClickAsync();
        await Assertions.Expect(page.Locator("#follow-toggle-bill")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("#install-offer")).ToBeHiddenAsync();
        (await page.EvaluateAsync<bool>(CanInstall)).ShouldBeFalse("the browser's own way is left alone");
        await page.GotoAsync(E2ESteps.Base + "/paskyra");
        await SignUpTests.WaitForInteractivityAsync(page);
        await Assertions.Expect(page.Locator("#install-part")).ToBeHiddenAsync();

        await using var inApp = await PhoneAsync("Mozilla/5.0 (iPhone; CPU iPhone OS 26_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [FBAN/FBIOS]");
        await inApp.AddCookiesAsync((await context.CookiesAsync()).Select(c => new Cookie { Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path, Secure = c.Secure, HttpOnly = c.HttpOnly, SameSite = c.SameSite }));
        var other = await inApp.NewPageAsync();
        await OpenBillAsync(other);
        await other.Locator("#account-toggle").TapAsync();
        await Assertions.Expect(other.Locator("#nav-install")).ToBeHiddenAsync();
    }
}
