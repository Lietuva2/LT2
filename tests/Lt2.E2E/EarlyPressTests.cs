using System.Text.Json;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.12.1 (js/lt2-early.js): a side pressed before WebAssembly runs is completed when it starts, on the bill's page and in a
/// row of a list. The last press counts; a press on the side already chosen forgets the one before it and takes nothing back; another
/// page forgets it. The WebAssembly files are held back here until the presses are made.
/// </summary>
public sealed class EarlyPressTests : E2ETest
{
    private const string Bill = "XVP-0412";

    private static async Task<string?> SideAsync(IPage page, string bill)
    {
        var (status, body) = await E2ESteps.ApiAsync(page, "GET", $"/api/v1/bills/{bill}/record/mine");
        status.ShouldBe(200, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("side").GetString();
    }

    /// <summary>Opens the page with the WebAssembly files held back; the answer lets them through.</summary>
    private static async Task<TaskCompletionSource> OpenHeldAsync(IPage page, string path)
    {
        var started = new TaskCompletionSource();
        await page.UnrouteAsync(IslandsBeforeStartTests.WebAssemblyFiles());
        await page.RouteAsync(IslandsBeforeStartTests.WebAssemblyFiles(), async route =>
        {
            await started.Task;
            await route.ContinueAsync();
        });
        await page.GotoAsync(E2ESteps.Base + path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        return started;
    }

    [E2EFact]
    public async Task The_last_press_before_the_start_counts_and_another_page_forgets_it()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 390, 844);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Skuboti Narė");
        (await E2ESteps.ApiAsync(page, "PUT", "/api/v1/me/consents/positions", new { textVersion = "2026-12-28" })).Status.ShouldBe(204);
        var forButton = page.Locator("#side-for");
        var againstButton = page.Locator("#side-against");
        var wait = page.Locator(".sides__early").First;
        try
        {
            // Two different buttons: the second is what the member asks for.
            var started = await OpenHeldAsync(page, "/seimas/" + Bill);
            await forButton.ClickAsync();
            await Assertions.Expect(wait).ToHaveTextAsync("Palaukite, puslapis dar kraunamas.");
            await againstButton.ClickAsync();
            started.SetResult();
            await Assertions.Expect(againstButton).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = E2ESteps.Slow });
            (await SideAsync(page, Bill)).ShouldBe("against");

            // The other button and then the chosen one: nothing changes, and the note goes.
            started = await OpenHeldAsync(page, "/seimas/" + Bill);
            await Assertions.Expect(againstButton).ToHaveAttributeAsync("aria-pressed", "true");
            await forButton.ClickAsync();
            await againstButton.ClickAsync();
            await Assertions.Expect(wait).ToBeEmptyAsync();
            started.SetResult();
            await Assertions.Expect(page.Locator("#add-reason")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await page.WaitForTimeoutAsync(1_000);
            await Assertions.Expect(againstButton).ToHaveAttributeAsync("aria-pressed", "true");
            (await SideAsync(page, Bill)).ShouldBe("against");

            // Pressed, and then on to another page and back before anything started: forgotten.
            started = await OpenHeldAsync(page, "/seimas/" + Bill);
            await forButton.ClickAsync();
            await page.Locator("#bar-votes").ClickAsync();
            await page.WaitForURLAsync("**/seimas/balsavimai");
            await Assertions.Expect(page.Locator("main h1")).ToContainTextAsync("Balsavimai");
            await page.GoBackAsync();
            await Assertions.Expect(forButton).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            started.SetResult();
            await Assertions.Expect(page.Locator("#add-reason")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await page.WaitForTimeoutAsync(1_000);
            (await SideAsync(page, Bill)).ShouldBe("against");

            // Taken back with a second press, the button has no fill left, focused or not (owner, 2026-12-28).
            await againstButton.ClickAsync();
            await Assertions.Expect(againstButton).ToHaveAttributeAsync("aria-pressed", "false", new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(againstButton).ToBeFocusedAsync();
            (await againstButton.EvaluateAsync<string>("b => getComputedStyle(b).backgroundColor"))
                .ShouldBe(await forButton.EvaluateAsync<string>("b => getComputedStyle(b).backgroundColor"));
            member.ConsoleErrors.ShouldBeEmpty();
        }
        finally
        {
            await E2ESteps.ApiAsync(page, "DELETE", $"/api/v1/bills/{Bill}/record/position");
            await E2ESteps.ApiAsync(page, "DELETE", $"/api/v1/bills/{Bill}/follow");
        }
    }

    [E2EFact]
    public async Task A_side_pressed_in_a_list_row_before_the_start_is_completed_in_that_row()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 900);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Sąrašo Narė");
        (await E2ESteps.ApiAsync(page, "PUT", "/api/v1/me/consents/positions", new { textVersion = "2026-12-28" })).Status.ShouldBe(204);

        var started = await OpenHeldAsync(page, "/projektai?q=" + Bill);
        var button = page.Locator(".sides > [id*='-for-']").First;
        var number = await button.GetAttributeAsync("data-early-press");
        number.ShouldBe(Bill);
        try
        {
            await button.ClickAsync();
            started.SetResult();
            await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = E2ESteps.Slow });
            (await SideAsync(page, Bill)).ShouldBe("for");
            member.ConsoleErrors.ShouldBeEmpty();
        }
        finally
        {
            await E2ESteps.ApiAsync(page, "DELETE", $"/api/v1/bills/{Bill}/record/position");
            await E2ESteps.ApiAsync(page, "DELETE", $"/api/v1/bills/{Bill}/follow");
        }
    }
}
