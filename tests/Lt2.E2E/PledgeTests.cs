using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.30.1, 8.30.3: an administrator starts a donation campaign with milestones and an estimate on
/// /administravimas/parama, and a visitor without JavaScript reads the estimate on /parama, opened on demand, with each cost
/// under the milestone it belongs to. The product keeps every campaign, so the test's own is removed by SQL.
/// </summary>
public sealed class PledgeTests(AdministratorFixture administrator) : E2ETest, IClassFixture<AdministratorFixture>
{
    [E2EFact]
    public async Task An_estimate_entered_with_the_campaign_is_read_on_its_page_without_javascript()
    {
        (await E2ESteps.SqlAsync("select count(*) from identity.pledge_campaign where closed_at is null")).Trim()
            .ShouldBe("0", "one campaign at a time (design 8.30.1): close the open one before this test");
        var title = $"Bandomoji kampanija {Guid.NewGuid().ToString("N")[..8]} {OrganisationFlowTests.Marker}";
        var admin = await administrator.PageAsync();
        await admin.GotoAsync(E2ESteps.Base + "/administravimas/parama");
        await Assertions.Expect(admin.Locator("#pledge-admin-title")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        try
        {
            await admin.Locator("#pledge-admin-title").FillAsync(title);
            await admin.Locator("#pledge-admin-text").FillAsync("Išgalvota kampanija (E2E bandymas).");
            await admin.Locator("#pledge-admin-goal").FillAsync("5000");
            await AddMilestoneAsync(admin, 1, "5000", "Svetainės paleidimas");
            await AddMilestoneAsync(admin, 2, "8000", "Likę metų mėnesiai");
            await admin.Locator("#pledge-admin-estimate-title").FillAsync("Pirmųjų metų sąmata");
            await AddCostAsync(admin, 1, "Saugumo patikra", "once", "3800", null, "0");
            await AddCostAsync(admin, 2, "Serveriai", "monthly", "100", "12", "0");
            await AddCostAsync(admin, 3, "Teisininkas", "once", "3000", null, "1");
            await Assertions.Expect(admin.Locator("#pledge-admin-estimate-total")).ToContainTextAsync(Euros("8 000"));
            await admin.Locator("#pledge-admin-save").ClickAsync();
            await Assertions.Expect(admin.GetByText("Kampanija pradėta.")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });

            var browser = await E2ERun.BrowserAsync();
            await using var context = await browser.NewContextAsync(new() { JavaScriptEnabled = false, IgnoreHTTPSErrors = true, Locale = "lt-LT", ViewportSize = new() { Width = 390, Height = 844 } });
            var visitor = await context.NewPageAsync();
            await visitor.GotoAsync(E2ESteps.Base + "/parama");
            await Assertions.Expect(visitor.Locator("#pledge-title")).ToHaveTextAsync(title);
            var estimate = visitor.Locator("#pledge-estimate");
            await Assertions.Expect(estimate.Locator("summary")).ToHaveTextAsync(Euros("Pirmųjų metų sąmata: 8 000 €"));
            var tables = estimate.Locator("table");
            await Assertions.Expect(tables.First).ToBeHiddenAsync();
            await estimate.Locator("summary").ClickAsync();
            await Assertions.Expect(tables).ToHaveCountAsync(2);
            await Assertions.Expect(tables.First).ToBeVisibleAsync();
            await Assertions.Expect(tables.First).ToContainTextAsync("Serveriai");
            await Assertions.Expect(tables.First).ToContainTextAsync(Euros("100 € × 12 mėn."));
            await Assertions.Expect(tables.First.Locator("tfoot")).ToContainTextAsync(Euros("5 000 €"));
            await Assertions.Expect(tables.Last.Locator("caption")).ToHaveTextAsync(Euros("Nuo 5 000 iki 8 000 €: Likę metų mėnesiai"));
            await Assertions.Expect(tables.Last.Locator("tfoot")).ToContainTextAsync(Euros("3 000 €"));
        }
        finally
        {
            await E2ESteps.SqlAsync($"delete from identity.pledge_campaign where title = '{title}'");
            await GoneAsync(title);
        }
    }

    /// <summary>
    /// Waits until no page shows the campaign <paramref name="title"/>, deleted by SQL: the site keeps the campaign read last for
    /// ten seconds (design 8.30.3) and drops it early only for a change made through it, so the next test could still meet
    /// its line at the top of a page. First the campaign as the API gives it, whose answer is that copy itself; then the pledge
    /// page and the start page as a new visitor gets them (the start page has a visitors' copy of its own, design 9.5).
    /// </summary>
    private static async Task GoneAsync(string title)
    {
        using var visitor = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true });
        foreach (var path in new[] { "/api/v1/pledges/campaign", "/parama", "/" })
        {
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (true)
            {
                using var answer = await visitor.GetAsync(E2ESteps.Base + path);
                // Without a campaign the API answers 404 (pledge.no-campaign) and the pages 200; anything else tells nothing.
                ((int)answer.StatusCode).ShouldBeOneOf([200, 404], path);
                if (!System.Net.WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync()).Contains(title, StringComparison.Ordinal))
                {
                    break;
                }

                DateTime.UtcNow.ShouldBeLessThan(until, $"{path} no longer shows the deleted campaign");
                await Task.Delay(500);
            }
        }
    }

    /// <summary>A pattern for a text with sums, whichever space stands in them (ordinary or no-break).</summary>
    private static System.Text.RegularExpressions.Regex Euros(string text) =>
        new(System.Text.RegularExpressions.Regex.Escape(text).Replace("\\ ", "\\s", StringComparison.Ordinal));

    private static async Task AddMilestoneAsync(IPage admin, int number, string amount, string text)
    {
        await admin.Locator("#pledge-admin-step-add").ClickAsync();
        await admin.Locator($"#pledge-admin-step-{number}-amount").FillAsync(amount);
        await admin.Locator($"#pledge-admin-step-{number}-text").FillAsync(text);
    }

    private static async Task AddCostAsync(IPage admin, int number, string name, string kind, string amount, string? months, string milestone)
    {
        await admin.Locator("#pledge-admin-cost-add").ClickAsync();
        var id = $"#pledge-admin-cost-{number}";
        await admin.Locator(id + "-name").FillAsync(name);
        await admin.Locator(id + "-kind").SelectOptionAsync(kind);
        await admin.Locator(id + "-amount").FillAsync(amount);
        if (months is not null)
        {
            await admin.Locator(id + "-months").FillAsync(months);
        }

        await admin.Locator(id + "-milestone").SelectOptionAsync(milestone);
    }
}
