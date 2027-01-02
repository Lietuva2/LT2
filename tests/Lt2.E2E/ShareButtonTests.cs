using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.11.5 (owner, 2026-12-29), "Dalintis" on a bill's page, pressed by a visitor: a touch screen gets the system's share
/// sheet (its call recorded here, as a native sheet cannot be driven), any other the copied link; both get the bill's plain
/// address, whatever the address bar holds. A member's link has their invitation code after the "#" (owner, 2027-01-01). A browser that refuses to copy shows the address.
/// </summary>
public sealed class ShareButtonTests : E2ETest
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
        await page.Locator("#share").TapAsync();
        await page.WaitForFunctionAsync("() => shared.length === 1");
        (await page.EvaluateAsync<string>("() => shared[0].url")).ShouldBe(Base + Bill);
        (await page.EvaluateAsync<string>("() => shared[0].title")).ShouldStartWith("XVP-0412 · ");

        await page.EvaluateAsync("() => { window.refuse = 'AbortError'; window.sheet = 600; }");
        await page.Locator("#share").TapAsync();
        await page.WaitForFunctionAsync("() => shared.length === 2");
        await page.WaitForTimeoutAsync(900);
        (await page.EvaluateAsync<int>("() => copied.length")).ShouldBe(0);
        await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("");

        // Refused, still busy with an earlier press, or given up before anything was on the screen: a press always shows something.
        foreach (var (refused, copied) in new[] { ("NotAllowedError", 1), ("InvalidStateError", 2), ("AbortError", 3) })
        {
            await page.EvaluateAsync("name => { window.refuse = name; window.sheet = 0; }", refused);
            await page.Locator("#share").TapAsync();
            await page.WaitForFunctionAsync("n => copied.length === n", copied);
            await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
        }
    }

    /// <summary>A list is shared as it is filtered (owner, 2027-01-02): a search applied in place, without loading the page again, is in the link; a part not chosen here is not.</summary>
    [E2EFact]
    public async Task A_list_filtered_in_place_is_shared_with_its_filter()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await context.AddInitScriptAsync(Recorded);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Base + "/projektai?rodyti=70", new() { WaitUntil = WaitUntilState.Load });
        await page.EvaluateAsync("() => { window.opened = true; }");
        await page.Locator("#share").ClickAsync();
        await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");

        await page.Locator("#q").FillAsync("XVP-0412");
        await page.Locator("#q").PressAsync("Enter");
        await Assertions.Expect(page.Locator("#share")).ToHaveAttributeAsync("data-share", "/projektai?q=XVP-0412");
        await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("");
        await page.Locator("#share").ClickAsync();
        await page.WaitForFunctionAsync("() => copied.length === 2");
        (await page.EvaluateAsync<string>("() => copied.join(' ')")).ShouldBe($"{Base}/projektai {Base}/projektai?q=XVP-0412");
        (await page.EvaluateAsync<bool>("() => window.opened === true")).ShouldBeTrue();
    }

    /// <summary>
    /// The button as a signed-in page has it, its question for the code answered here: a working code is in the shared and the copied
    /// link; one that does not work, or is not answered in time, leaves the plain address.
    /// </summary>
    [E2EFact]
    public async Task A_members_link_carries_their_code_and_is_the_plain_address_when_the_code_does_not_work_or_comes_late()
    {
        foreach (var phone in new[] { false, true })
        {
            await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true, IsMobile = phone, HasTouch = phone });
            await context.AddInitScriptAsync("navigator.clipboard.write = async items => { copied.push(await (await items[0].getType('text/plain')).text()); };");
            var page = await OpenAsync(context);
            await page.EvaluateAsync("""
                () => { const share = document.getElementById('share'); share.dataset.shareCode = '/api/v1/me/invitation'; share.dataset.copiedCode = 'Su kodu.'; }
                """);
            var usable = true;
            var late = false;
            await page.RouteAsync("**/api/v1/me/invitation", async route =>
            {
                if (!late)
                {
                    await route.FulfillAsync(new() { ContentType = "application/json", Body = $$"""{"code":"ABCD-EFGH","usable":{{(usable ? "true" : "false")}}}""" });
                }
            });

            foreach (var (works, waits) in new[] { (true, false), (false, false), (true, true) })
            {
                (usable, late) = (works, waits);
                await page.Locator("#share").ClickAsync();
                await page.WaitForFunctionAsync("() => copied.length + shared.length === 1");
                var link = await page.EvaluateAsync<string>(phone ? "() => shared.pop().url" : "() => copied.pop()");
                var carries = works && !waits;
                link.ShouldBe(Base + Bill + (carries ? "#kodas=ABCD-EFGH" : ""));
                await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync(phone ? "" : carries ? "Su kodu." : "Nuoroda nukopijuota.");
            }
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
        await page.Locator("#share").ClickAsync();
        await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
        (await page.EvaluateAsync<string>("() => copied.join()")).ShouldBe(Base + Bill);

        // The window now runs this version: the next pages come in place again.
        await page.EvaluateAsync("() => { window.opened = true; }");
        await page.Locator(".crumbs a").First.ClickAsync();
        await page.WaitForURLAsync(Base + "/projektai");
        await page.Locator("#bill-search").WaitForAsync();
        (await page.EvaluateAsync<bool>("() => window.opened === true")).ShouldBeTrue();
    }

    /// <summary>
    /// "Pakviesti kitus" begins its copy during the press and has the link only once the server answers (<c>window.lt2Share</c>). "Dalintis",
    /// or another invitation, pressed meanwhile is the later wish: the personal link that comes after it is never on the clipboard.
    /// </summary>
    [E2EFact]
    public async Task An_invitation_link_that_comes_late_never_replaces_the_one_copied_after_it()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await context.AddInitScriptAsync(Recorded + """
            navigator.clipboard.write = async items => { window.waiting = (window.waiting ?? 0) + 1; try { copied.push(await (await items[0].getType('text/plain')).text()); } finally { window.waiting--; } };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Base + Bill, new() { WaitUntil = WaitUntilState.Load });
        Task<string> CopiedAsync() => page.EvaluateAsync<string>("() => copied.splice(0).join()");
        Task<string> LateAsync(int press) => page.EvaluateAsync<string>(
            "async press => JSON.stringify([await lt2Share.sheet('/seimas/XVP-0412#kodas=ABCD-EFGH', null, press), await lt2Share.copy('/seimas/XVP-0412#kodas=ABCD-EFGH', press)])", press);

        var invited = await page.EvaluateAsync<int>("() => lt2Share.begin()");
        await page.Locator("#share").ClickAsync();
        await Assertions.Expect(page.Locator(".share [role=status]")).ToHaveTextAsync("Nuoroda nukopijuota.");
        (await LateAsync(invited)).ShouldBe("[null,null]");
        (await page.EvaluateAsync<bool>("press => lt2Share.drop(press)", invited)).ShouldBeTrue("nothing to say of a press another followed");
        (await CopiedAsync()).ShouldBe(Base + Bill);

        // Two invitations: the second alone is copied, once.
        var first = await page.EvaluateAsync<int>("() => lt2Share.begin()");
        var second = await page.EvaluateAsync<int>("() => lt2Share.begin()");
        (await LateAsync(first)).ShouldBe("[null,null]");
        (await LateAsync(second)).ShouldBe("[false,true]");
        (await CopiedAsync()).ShouldBe(Base + Bill + "#kodas=ABCD-EFGH");

        // A link that could not be read, or a page left: the copy begun with the press ends.
        var failed = await page.EvaluateAsync<int>("() => lt2Share.begin()");
        (await page.EvaluateAsync<bool>("press => lt2Share.drop(press)", failed)).ShouldBeFalse();
        await page.WaitForFunctionAsync("() => waiting === 0");
        (await LateAsync(failed)).ShouldBe("[null,null]");
        (await CopiedAsync()).ShouldBeEmpty();
    }

    [E2EFact]
    public async Task On_a_computer_it_copies_the_link_or_shows_it_when_copying_is_refused()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await OpenAsync(context);
        var status = page.Locator(".share [role=status]");
        await page.Locator("#share").ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Nuoroda nukopijuota.");
        (await page.EvaluateAsync<string>("() => copied.join()")).ShouldBe(Base + Bill);
        (await page.EvaluateAsync<int>("() => shared.length")).ShouldBe(0);

        await page.EvaluateAsync("() => { window.noCopy = true; }");
        await page.Locator("#share").ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Nepavyko nukopijuoti. Nuoroda: " + Base + Bill);
    }
}
