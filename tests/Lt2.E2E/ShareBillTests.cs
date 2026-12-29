using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.11.5 (owner, 2026-12-29), "Dalintis" on a bill's page, pressed by a visitor: a touch screen gets the system's share
/// sheet (its call recorded here, as a native sheet cannot be driven), any other the copied link; both get the bill's plain
/// address, whatever the address bar holds. A browser that refuses to copy shows the address.
/// </summary>
public sealed class ShareBillTests : E2ETest
{
    private const string Bill = "/seimas/XVP-0412";

    private static string Base => SignUpTests.BaseUrl!.TrimEnd('/');

    private const string Recorded = """
        window.shared = []; window.copied = [];
        Object.defineProperty(navigator, 'share', { value: async d => { window.shared.push(d); if (window.refuse) throw new DOMException('', window.refuse); } });
        Object.defineProperty(navigator, 'clipboard', { value: { writeText: async t => { if (window.noCopy) throw new DOMException('', 'NotAllowedError'); window.copied.push(t); } } });
        """;

    private static async Task<IPage> OpenAsync(IBrowserContext context)
    {
        await context.AddInitScriptAsync(Recorded);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Base + Bill + "?rikiuoti=naujausi#reasons", new() { WaitUntil = WaitUntilState.Load });
        return page;
    }

    [E2EFact]
    public async Task On_a_phone_it_opens_the_share_sheet_and_closing_that_copies_nothing()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true, IsMobile = true, HasTouch = true, ViewportSize = new() { Width = 390, Height = 844 },
        });
        var page = await OpenAsync(context);
        await page.Locator("#share-bill").TapAsync();
        await page.WaitForFunctionAsync("() => shared.length === 1");
        (await page.EvaluateAsync<string>("() => shared[0].url")).ShouldBe(Base + Bill);
        (await page.EvaluateAsync<string>("() => shared[0].title")).ShouldStartWith("XVP-0412 · ");

        await page.EvaluateAsync("() => { window.refuse = 'AbortError'; }");
        await page.Locator("#share-bill").TapAsync();
        await page.WaitForFunctionAsync("() => shared.length === 2");
        (await page.EvaluateAsync<int>("() => copied.length")).ShouldBe(0);
        await Assertions.Expect(page.Locator(".share-bill [role=status]")).ToHaveTextAsync("");

        await page.EvaluateAsync("() => { window.refuse = 'NotAllowedError'; }");
        await page.Locator("#share-bill").TapAsync();
        await Assertions.Expect(page.Locator(".share-bill [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
    }

    [E2EFact]
    public async Task On_a_computer_it_copies_the_link_or_shows_it_when_copying_is_refused()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await OpenAsync(context);
        var status = page.Locator(".share-bill [role=status]");
        await page.Locator("#share-bill").ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Nuoroda nukopijuota.");
        (await page.EvaluateAsync<string>("() => copied.join()")).ShouldBe(Base + Bill);
        (await page.EvaluateAsync<int>("() => shared.length")).ShouldBe(0);

        await page.EvaluateAsync("() => { window.noCopy = true; }");
        await page.Locator("#share-bill").ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Nepavyko nukopijuoti. Nuoroda: " + Base + Bill);
    }
}
