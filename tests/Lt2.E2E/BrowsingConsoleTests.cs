using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// A member's browsing leaves the browser's console free of errors. Enhanced navigation (blazor.web.js) removes the
/// islands of the page being left and adds those of the page reached; an island that cannot be created in the browser
/// (a service its component injects that the WebAssembly host does not register) shows only as
/// "No root component exists with SSR component ID N" when the page is left, or when Back or Forward returns to it. The
/// walk goes forward through the pages that hold islands by their links (never <c>goto</c> between them), then Back and
/// Forward over all of them, and fails on the first console error or page error, naming the step.
/// </summary>
public sealed class BrowsingConsoleTests : E2ETest
{
    private static string Base => SignUpTests.BaseUrl!.TrimEnd('/');

    [E2EFact]
    public async Task A_member_going_forward_Back_and_Forward_over_pages_with_islands_gets_no_console_errors()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        await PasskeyTests.RegisterAsync(member.Page, "Naršanti Narė");
        var page = member.Page;

        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                lock (errors) { errors.Add(message.Text.Split('\n')[0]); }
            }
        };
        page.PageError += (_, error) =>
        {
            lock (errors) { errors.Add("page error: " + error.Split('\n')[0]); }
        };

        async Task StepAsync(string step, Func<Task> act)
        {
            await act();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            string[] seen;
            lock (errors) { seen = [.. errors]; errors.Clear(); }
            seen.ShouldBeEmpty($"console errors after: {step}");
        }

        Task ClickAsync(string step, string selector) =>
            StepAsync(step, () => page.Locator(selector).Locator("visible=true").First.ClickAsync());
        Task BackAsync(string step) => StepAsync("Back: " + step, () => page.GoBackAsync());
        Task ForwardAsync(string step) => StepAsync("Forward: " + step, () => page.GoForwardAsync());

        await StepAsync("front page", () => page.GotoAsync(Base + "/"));
        await ClickAsync("menu: Projektai", "nav a[href='/darbotvarke']");
        await ClickAsync("tab: Aktyvūs", "a[href='/projektai']");
        await ClickAsync("tab: Uždaryti", "a[href='/projektai/uzdaryti']");
        await ClickAsync("tab: Aktyvūs again", "a[href='/projektai']");
        await ClickAsync("sort: pagal naujausią veiklą", "main a[href='/projektai?rikiuoti=naujausia']");
        await ClickAsync("a bill", "main a[href='/seimas/XVP-0412']");

        // The bill's "Seimas" panel reads the vote and draws the seat map (an island that fetches after it has started).
        await StepAsync("the Seimas panel", () => page.Locator("label[for='view-seimas']").ClickAsync());
        await Assertions.Expect(page.Locator("#seimas-seats")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await ClickAsync("the vote page from the bill's Seimas panel", "#seimas-vote-page");
        await ClickAsync("menu: Balsavimai", "nav a[href='/seimas/balsavimai']");
        await ClickAsync("a vote of the history", "main a[href^='/seimas/balsavimai/']");
        await ClickAsync("menu: Seimo nariai", "nav a[href='/seimo-nariai']");
        await ClickAsync("an MP's profile", "main a[href^='/p/']");

        await BackAsync("MP list");
        await BackAsync("vote page");
        await BackAsync("history of votes");
        await BackAsync("vote page of the bill's Seimas panel");
        await BackAsync("bill");
        await BackAsync("projektai, sorted");
        await BackAsync("projektai");
        await BackAsync("projektai, closed");
        await BackAsync("projektai, first visit");
        await BackAsync("agenda");
        await ForwardAsync("projektai, first visit");
        await ForwardAsync("projektai, closed");
        await ForwardAsync("projektai");
        await ForwardAsync("projektai, sorted");
        await ForwardAsync("bill");
        await ForwardAsync("vote page of the bill's Seimas panel");
        await ForwardAsync("history of votes");
        await BackAsync("vote page of the bill's Seimas panel");
        await BackAsync("bill");
    }

    /// <summary>
    /// Owner, 2026-12-27: Back pressed before the followed page has come gives the page that was left, also when its address has a
    /// fragment (Blazor alone lets the followed page in under the address of the one that was left).
    /// </summary>
    [E2EFact]
    public async Task Back_before_the_next_page_has_come_keeps_the_page_of_the_address()
    {
        await using var visitor = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var page = visitor.Page;
        await page.RouteAsync("**/projektai", async route =>
        {
            await Task.Delay(1500);
            try
            {
                await route.ContinueAsync();
            }
            catch (PlaywrightException)
            {
                // Back ended the request.
            }
        });
        foreach (var address in new[] { "/seimas/XVP-0412", "/seimas/XVP-0412#proposals", "/seimas/XVP-0412?kalbos=visos#proposals" })
        {
            await page.GotoAsync(Base + address);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await page.Locator("a[href='/projektai']").Locator("visible=true").First.ClickAsync();
            await page.WaitForURLAsync("**/projektai");
            await page.GoBackAsync();
            await page.WaitForTimeoutAsync(2500); // longer than the held page needs
            page.Url.ShouldBe(Base + address);
            await Assertions.Expect(page.Locator("#proposals")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#nav-progress")).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("nav-progress--on"));
        }
    }

    /// <summary>
    /// Owner, 2026-12-23: the bill's proposals are open after Back as they were when the reader left by a link in them, with that
    /// link on the screen; reached by a link, the page has them closed as at first. Each visit has its own: a second one, left
    /// with the proposals closed, does not close them in the first.
    /// </summary>
    [E2EFact]
    public async Task Back_to_a_bill_finds_its_proposals_open_at_the_link_that_was_followed()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        await PasskeyTests.RegisterAsync(member.Page, "Grįžtanti Narė");
        var page = member.Page;
        var details = page.Locator("#proposals-details");
        await page.GotoAsync(Base + "/seimas/XVP-0412");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await details.Locator("> summary").ClickAsync();
        var author = details.Locator("a[href^='/p/']").Last;

        await author.ClickAsync();
        await page.WaitForURLAsync("**/p/**");
        await Assertions.Expect(details).ToHaveCountAsync(0, new() { Timeout = E2ESteps.Slow }); // the profile has come
        await page.GoBackAsync();

        await Assertions.Expect(author).ToBeInViewportAsync(new() { Timeout = E2ESteps.Slow });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(details).ToHaveAttributeAsync("open", "");
        await Assertions.Expect(author).ToBeInViewportAsync();

        // The bill, its author, and by links on to the bill again: Back to the first visit, then Forward to the second.
        await author.ClickAsync();
        await page.WaitForURLAsync("**/p/**");
        await Assertions.Expect(details).ToHaveCountAsync(0, new() { Timeout = E2ESteps.Slow }); // the profile has come
        string[] between = [page.Url, "**/darbotvarke", "**/projektai"];
        await page.Locator("nav a[href='/darbotvarke']").Locator("visible=true").First.ClickAsync();
        await page.WaitForURLAsync(between[1]);
        await page.Locator("a[href='/projektai']").Locator("visible=true").First.ClickAsync();
        await page.WaitForURLAsync(between[2]);
        await page.Locator("main a[href='/seimas/XVP-0412']").First.ClickAsync();
        await page.WaitForURLAsync("**/seimas/XVP-0412");
        var closed = page.Locator("#proposals-details:not([open])");
        await Assertions.Expect(closed).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        foreach (var url in between.Reverse().Append("**/seimas/XVP-0412"))
        {
            await page.GoBackAsync();
            await page.WaitForURLAsync(url);
        }

        await Assertions.Expect(author).ToBeInViewportAsync(new() { Timeout = E2ESteps.Slow });
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(details).ToHaveAttributeAsync("open", "");
        await Assertions.Expect(author).ToBeInViewportAsync();
        foreach (var url in between.Append("**/seimas/XVP-0412"))
        {
            await page.GoForwardAsync();
            await page.WaitForURLAsync(url);
        }

        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(closed).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });

        await page.Locator("a[href='/projektai']").Locator("visible=true").First.ClickAsync();
        await page.Locator("main a[href='/seimas/XVP-0412']").First.ClickAsync();
        await page.WaitForURLAsync("**/seimas/XVP-0412");
        await Assertions.Expect(page.Locator("#proposals-details:not([open])")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
    }
}
