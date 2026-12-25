using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.33.2: a member supports a proposal to the demonstration bill, after the consent to positions, and takes it back; a
/// visitor without JavaScript opens the same section and is led to sign in.
/// </summary>
public sealed class ProposalSupportTests : E2ETest
{
    private const string Bill = "/seimas/XVP-0412";

    [E2EFact]
    public async Task A_member_consents_supports_a_proposal_and_takes_the_support_back()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 390, 844);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Palaikanti Narė");
        await page.GotoAsync(E2ESteps.Base + Bill);
        await page.Locator("#proposals-details > summary").ClickAsync();
        var button = page.Locator("#proposals-open button[id^='support-']").First;
        await Assertions.Expect(button).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        var id = (await button.GetAttributeAsync("id"))!["support-".Length..];
        button = page.Locator($"#support-{id}");
        var count = page.Locator($"#proposal-count-{id}");
        var before = await SupportersAsync(count);

        // The consent to positions first (design 6.5): until it is given nothing is counted.
        await button.ClickAsync();
        var consent = page.Locator($"#proposal-{id}-consent-check");
        await Assertions.Expect(consent).ToBeVisibleAsync();
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "false");
        await E2ESteps.NoSidewaysScrollAsync(page);
        await consent.CheckAsync();
        await page.Locator($"#proposal-{id}-consent-submit").ClickAsync();
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = E2ESteps.Slow });
        (await SupportersAsync(count)).ShouldBe(before + 1);

        // Kept: the page read again shows it pressed; pressed again, it is taken back.
        await page.GotoAsync(E2ESteps.Base + Bill);
        await page.Locator("#proposals-details > summary").ClickAsync();
        await Assertions.Expect(button).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
        await button.ClickAsync();
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "false", new() { Timeout = E2ESteps.Slow });
        (await SupportersAsync(count)).ShouldBe(before);
        member.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task Without_javascript_the_proposals_open_and_the_button_leads_to_sign_in()
    {
        var browser = await E2ERun.BrowserAsync();
        await using var context = await browser.NewContextAsync(new() { JavaScriptEnabled = false, IgnoreHTTPSErrors = true, Locale = "lt-LT", ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(E2ESteps.Base + Bill);
        var support = page.Locator("#proposals-open").GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^Palaikau") }).First;
        await Assertions.Expect(support).ToBeHiddenAsync();
        await page.Locator("#proposals-details > summary").ClickAsync();
        await Assertions.Expect(support).ToBeVisibleAsync();
        (await support.GetAttributeAsync("href"))!.ShouldStartWith("/prisijungti");
        await E2ESteps.NoSidewaysScrollAsync(page);
    }

    /// <summary>The number a proposal's count starts with ("640 palaiko, …").</summary>
    private static async Task<int> SupportersAsync(ILocator count) =>
        int.Parse(Regex.Replace(Regex.Match(await count.InnerTextAsync(), @"\d[\d\s]*").Value, @"\s", ""), CultureInfo.InvariantCulture);
}
