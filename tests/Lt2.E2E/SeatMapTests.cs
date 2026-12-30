using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 7.3 (owner, 2026-12-30), a vote's seat map: a seat is named under a mouse and stays named after a click; on a phone after a
/// tap, and under a held finger from seat to seat as it moves, while a finger that moves at once scrolls the page.
/// </summary>
public sealed class SeatMapTests : E2ETest
{
    private static readonly string Vote = SignUpTests.BaseUrl?.TrimEnd('/') + "/seimas/balsavimai/99100002";

    private sealed record Spot(float X, float Y, string Name);

    private static async Task<IPage> OpenAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(Vote, new() { WaitUntil = WaitUntilState.Load });
        await page.Locator(".seatmap--named").EvaluateAsync("map => scrollBy({ top: map.getBoundingClientRect().top - 300, behavior: 'instant' })");
        return page;
    }

    private static async Task<Spot> SeatAsync(IPage page, int index)
    {
        var seat = page.Locator(".seat").Nth(index);
        var box = (await seat.BoundingBoxAsync())!;
        return new(box.X + box.Width / 2, box.Y + box.Height / 2, (await seat.Locator("title").TextContentAsync())!);
    }

    [E2EFact]
    public async Task A_click_keeps_the_name_a_mouse_shows_until_a_press_elsewhere()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await OpenAsync(context);
        var tip = page.Locator(".seat-tip");
        var (one, other) = (await SeatAsync(page, 40), await SeatAsync(page, 90));

        await page.Mouse.MoveAsync(one.X, one.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(one.Name);
        await page.Mouse.MoveAsync(5, 5);
        await Assertions.Expect(tip).ToBeHiddenAsync();

        await page.Mouse.ClickAsync(one.X, one.Y);
        await page.Mouse.MoveAsync(other.X, other.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(other.Name);
        await page.Mouse.MoveAsync(5, 5);
        await Assertions.Expect(tip).ToHaveTextAsync(one.Name);
        await page.Mouse.ClickAsync(5, 5);
        await Assertions.Expect(tip).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task On_a_screen_with_a_mouse_too_a_tap_names_its_own_seat_whatever_the_resting_mouse_named()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new() { IgnoreHTTPSErrors = true, HasTouch = true });
        var page = await OpenAsync(context);
        var tip = page.Locator(".seat-tip");
        var (one, other, third) = (await SeatAsync(page, 40), await SeatAsync(page, 90), await SeatAsync(page, 20));

        await page.Mouse.MoveAsync(one.X, one.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(one.Name);
        await page.Touchscreen.TapAsync(other.X, other.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(other.Name);
        (await page.Locator(".seat--named title").AllTextContentsAsync()).ShouldBe([other.Name]);

        // The mouse names what it is over again once it moves, and the tapped seat's name is back when it leaves.
        await page.Mouse.MoveAsync(third.X, third.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(third.Name);
        await page.Mouse.MoveAsync(5, 5);
        await Assertions.Expect(tip).ToHaveTextAsync(other.Name);
        await page.Touchscreen.TapAsync(other.X, other.Y);
        await Assertions.Expect(tip).ToBeHiddenAsync();
    }

    [E2EFact]
    public async Task On_a_phone_a_tap_or_a_held_finger_names_seats_and_a_swipe_scrolls()
    {
        await using var context = await (await E2ERun.BrowserAsync()).NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true, IsMobile = true, HasTouch = true, ViewportSize = new() { Width = 390, Height = 844 },
        });
        var page = await OpenAsync(context);
        var tip = page.Locator(".seat-tip");
        var cdp = await context.NewCDPSessionAsync(page);
        Task TouchAsync(string type, params object[] points) =>
            cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> { ["type"] = type, ["touchPoints"] = points });
        Task<double> ScrolledAsync() => page.EvaluateAsync<double>("() => scrollY");
        var (one, other) = (await SeatAsync(page, 40), await SeatAsync(page, 90));

        await page.Touchscreen.TapAsync(one.X, one.Y);
        await Assertions.Expect(tip).ToHaveTextAsync(one.Name);
        await page.Touchscreen.TapAsync(5, 100);
        await Assertions.Expect(tip).ToBeHiddenAsync();

        // Held, then moved: the page stays, the name follows and stands above the finger, and stays when it is lifted.
        var before = await ScrolledAsync();
        await TouchAsync("touchStart", new { x = one.X, y = one.Y });
        await Assertions.Expect(tip).ToBeVisibleAsync(); // the closed box still holds its last words
        await Assertions.Expect(tip).ToHaveTextAsync(one.Name);
        await TouchAsync("touchMove", new { x = (one.X + other.X) / 2, y = one.Y });
        await TouchAsync("touchMove", new { x = other.X, y = other.Y });
        await Assertions.Expect(tip).ToHaveTextAsync(other.Name);
        var box = (await tip.BoundingBoxAsync())!;
        (box.Y + box.Height).ShouldBeLessThan(other.Y - 20);
        await TouchAsync("touchEnd");
        await Assertions.Expect(tip).ToHaveTextAsync(other.Name);
        (await ScrolledAsync()).ShouldBe(before);
        await page.Touchscreen.TapAsync(5, 100);

        await TouchAsync("touchStart", new { x = one.X, y = one.Y });
        for (var i = 1; i <= 8; i++)
        {
            await TouchAsync("touchMove", new { x = one.X, y = one.Y - 15 * i });
        }

        await TouchAsync("touchEnd");
        await page.WaitForFunctionAsync("from => scrollY > from + 50", before);
        await Assertions.Expect(tip).ToBeHiddenAsync();
    }
}
