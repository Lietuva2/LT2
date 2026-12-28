using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.15 "Done when", against the running stack: the organisation registration form shows one sentence before its
/// first field and the rest behind "Kaip tai veikia", which opens with JavaScript switched off too; every link to a part of
/// the methodology page lands on a part that exists.
/// </summary>
public sealed class ExplanatoryTextTests : E2ETest
{
    private static string Base => SignUpTests.BaseUrl!.TrimEnd('/');

    [E2EFact]
    public async Task The_registration_form_shows_one_sentence_and_the_rest_one_click_away_with_or_without_javascript()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Aiškių Tekstų Narė");
        await page.GotoAsync($"{Base}/organizacijos/nauja");

        // Before the first field: the heading, one sentence, and the closed "Kaip tai veikia".
        var lead = page.Locator("#register-lead");
        await Assertions.Expect(lead).ToBeVisibleAsync();
        (await lead.InnerTextAsync()).Trim().TrimEnd('.').ShouldNotContain(". ", customMessage: "one sentence");
        var more = page.Locator("details#register-more");
        await Assertions.Expect(more.Locator("summary")).ToHaveTextAsync("Kaip tai veikia");
        await Assertions.Expect(page.Locator("#register-what")).ToBeHiddenAsync();
        var visibleBefore = await page.EvaluateAsync<string[]>(
            """
            () => {
              const field = document.querySelector('#org-name');
              return [...document.querySelectorAll('main p, main li')]
                .filter(e => e.offsetParent !== null && (e.compareDocumentPosition(field) & Node.DOCUMENT_POSITION_FOLLOWING))
                .filter(e => !e.closest('noscript, ol.crumbs, summary'))
                .map(e => e.innerText.trim()).filter(t => t.length > 0);
            }
            """);
        visibleBefore.ShouldBe([await lead.InnerTextAsync()], "only the lead explains before the first field");

        await more.Locator("summary").ClickAsync();
        await Assertions.Expect(page.Locator("#register-what li")).ToHaveCountAsync(3);
        await Assertions.Expect(more.Locator("a[href='/metodika#organisations']")).ToBeVisibleAsync();

        // Without JavaScript the same disclosure opens: it is the browser's own <details>.
        var browser = page.Context.Browser!;
        await using var noScript = await browser.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true, Locale = "lt-LT", JavaScriptEnabled = false, StorageState = await page.Context.StorageStateAsync(),
        });
        var plain = await noScript.NewPageAsync();
        await plain.GotoAsync($"{Base}/organizacijos/nauja");
        await Assertions.Expect(plain.Locator("#register-what")).ToBeHiddenAsync();
        await plain.Locator("details#register-more > summary").ClickAsync();
        await Assertions.Expect(plain.Locator("#register-what")).ToBeVisibleAsync();
        await Assertions.Expect(plain.Locator("#register-what li")).ToHaveCountAsync(3);
    }

    /// <summary>
    /// Design 8.15: a re-render must not close what the person opened. "Kaip tai veikia" opened while the page's island is
    /// still held back (as on a slow connection) is still open after WebAssembly has started and replaced the markup.
    /// </summary>
    [E2EFact]
    public async Task A_disclosure_opened_before_the_island_starts_stays_open_after_it_starts()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Skubanti Narė");
        var started = new TaskCompletionSource();
        await page.RouteAsync(IslandsBeforeStartTests.WebAssemblyFiles(), async route =>
        {
            await started.Task;
            await route.ContinueAsync();
        });

        await page.GotoAsync($"{Base}/organizacijos/nauja", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#org-name")).ToBeDisabledAsync();
        await page.Locator("details#register-more > summary").ClickAsync();
        await Assertions.Expect(page.Locator("#register-what")).ToBeVisibleAsync();

        started.SetResult();
        await Assertions.Expect(page.Locator("#org-name")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await Assertions.Expect(page.Locator("details#register-more")).ToHaveAttributeAsync("open", "");
        await Assertions.Expect(page.Locator("#register-what")).ToBeVisibleAsync();

        // And it still closes and opens by hand once the island runs.
        await page.Locator("details#register-more > summary").ClickAsync();
        await Assertions.Expect(page.Locator("#register-what")).ToBeHiddenAsync();
        member.ConsoleErrors.ShouldBeEmpty();
    }
    [E2EFact]
    public async Task Every_link_to_a_part_of_the_methodology_page_lands_on_a_part_that_exists()
    {
        var browser = await E2ERun.BrowserAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, Locale = "lt-LT" });
        var page = await context.NewPageAsync();

        var anchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in new[] { "/", "/seimas/XVP-0412", "/projektai", "/darbotvarke", "/suvestines", "/statistika", "/organizacijos", "/o/pavyzdine-mokesciu-aiskumo-asociacija", "/prisijungti" })
        {
            await page.GotoAsync(Base + path);
            foreach (var href in await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('a[href*=\"/metodika#\"]')].map(a => a.getAttribute('href'))"))
            {
                anchors.Add(href[(href.IndexOf('#', StringComparison.Ordinal) + 1)..]);
            }
        }

        anchors.ShouldContain("threshold", "the bill's page links \"Kas yra riba?\" there");
        anchors.ShouldContain("digest-rules", "the summaries page links its rules there");
        await page.GotoAsync($"{Base}/metodika");
        foreach (var anchor in anchors.Concat(["planned-dates", "privacy", "arguments", "organisations"]))
        {
            (await page.Locator($"[id='{anchor}']").CountAsync()).ShouldBe(1, $"/metodika#{anchor} exists");
        }

        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Method.Limits");
    }
}
