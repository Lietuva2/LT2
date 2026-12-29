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
        Object.defineProperty(navigator, 'share', { value: async d => { window.shared.push(d); await new Promise(r => setTimeout(r, window.sheet ?? 0)); if (window.refuse) throw new DOMException('', window.refuse); } });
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

        await page.EvaluateAsync("() => { window.refuse = 'AbortError'; window.sheet = 600; }");
        await page.Locator("#share-bill").TapAsync();
        await page.WaitForFunctionAsync("() => shared.length === 2");
        await page.WaitForTimeoutAsync(900);
        (await page.EvaluateAsync<int>("() => copied.length")).ShouldBe(0);
        await Assertions.Expect(page.Locator(".share-bill [role=status]")).ToHaveTextAsync("");

        // Refused, still busy with an earlier press, or given up before anything was on the screen: a press always shows something.
        foreach (var (refused, copied) in new[] { ("NotAllowedError", 1), ("InvalidStateError", 2), ("AbortError", 3) })
        {
            await page.EvaluateAsync("name => { window.refuse = name; window.sheet = 0; }", refused);
            await page.Locator("#share-bill").TapAsync();
            await page.WaitForFunctionAsync("n => copied.length === n", copied);
            await Assertions.Expect(page.Locator(".share-bill [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
        }
    }

    /// <summary>
    /// Design 8.21 (owner, 2026-12-29): a window open since before a deploy, here one whose first page had no share script, loads
    /// the next page in full, once, so what the new version brought works.
    /// </summary>
    [E2EFact]
    public async Task A_window_open_since_before_a_deploy_loads_the_next_page_in_full_once()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await context.AddInitScriptAsync(Recorded);
        var page = await context.NewPageAsync();
        await page.RouteAsync(Base + "/projektai", async route =>
        {
            var answer = await route.FetchAsync();
            var html = System.Text.RegularExpressions.Regex.Replace(await answer.TextAsync(), "<script src=\"[^\"]*lt2-share[^>]*></script>", "");
            await route.FulfillAsync(new() { Response = answer, Body = html });
        });
        await page.GotoAsync(Base + "/projektai", new() { WaitUntil = WaitUntilState.Load });
        await page.EvaluateAsync("() => { window.opened = true; }");

        await page.Locator($"main a[href^='{Bill}']").First.ClickAsync();
        await page.WaitForFunctionAsync("() => !window.opened && document.readyState === 'complete'");
        await page.Locator("#share-bill").ClickAsync();
        await Assertions.Expect(page.Locator(".share-bill [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
        (await page.EvaluateAsync<string>("() => copied.join()")).ShouldBe(Base + Bill);

        // The window now runs this version: the next pages come in place again.
        await page.EvaluateAsync("() => { window.opened = true; }");
        await page.Locator(".crumbs a").First.ClickAsync();
        await page.WaitForURLAsync(Base + "/projektai");
        await page.Locator("#bill-search").WaitForAsync();
        (await page.EvaluateAsync<bool>("() => window.opened === true")).ShouldBeTrue();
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
