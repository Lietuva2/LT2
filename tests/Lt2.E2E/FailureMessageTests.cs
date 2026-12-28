using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Every answer that is not a success ends in a visible Lithuanian message, on every step of signing in and on the
/// hello page. The failing answers are produced at the browser's network layer (Playwright routes), byte for byte as the
/// server and Caddy send them, so the real client parses them and the stack's per-IP limits are not used up.
/// </summary>
public sealed class FailureMessageTests : E2ETest
{
    private const string RateLimited = "Per daug bandymų. Palaukite ir bandykite vėliau.";
    private const string Generic = "Nepavyko. Bandykite dar kartą.";

    /// <summary>The body the rate limiter writes (SecurityServices.OnRejected), as application/problem+json with Retry-After.</summary>
    private static readonly RouteFulfillOptions TooManyRequests = new()
    {
        Status = 429,
        ContentType = "application/problem+json",
        Headers = new Dictionary<string, string> { ["Retry-After"] = "600" },
        Body = """{"type":"https://tools.ietf.org/html/rfc6585#section-4","title":"Per daug užklausų","status":429,"detail":"Per daug bandymų. Palaukite ir bandykite vėliau.","code":"rate-limited"}""",
    };

    /// <summary>What Caddy answers when the web container is down: no problem body at all.</summary>
    private static readonly RouteFulfillOptions BadGateway = new() { Status = 502, ContentType = "text/plain", Body = "" };

    public static TheoryData<string, string> Failures() => new()
    {
        { "429", RateLimited },
        { "502", Generic },
    };

    [E2ETheory]
    [MemberData(nameof(Failures))]
    public async Task Asking_for_another_code_that_is_refused_says_why(string status, string expected)
    {
        await using var browser = await OpenAtTheCodeAsync();
        await Fail(browser.Page, "**/api/v1/auth/code", status);

        await browser.Page.GetByRole(AriaRole.Button, new() { Name = "Siųsti kodą iš naujo" }).ClickAsync();

        await ExpectMessageAsync(browser.Page, expected);
    }

    [E2ETheory]
    [MemberData(nameof(Failures))]
    public async Task A_refused_sign_in_with_a_code_says_why(string status, string expected)
    {
        await using var browser = await OpenAtTheCodeAsync();
        await Fail(browser.Page, "**/api/v1/auth/sign-in", status);

        await browser.Page.GetByLabel("Šešių skaitmenų kodas").FillAsync("123456");
        await browser.Page.GetByRole(AriaRole.Button, new() { Name = "Prisijungti", Exact = true }).ClickAsync();

        await ExpectMessageAsync(browser.Page, expected);
    }

    [E2ETheory]
    [MemberData(nameof(Failures))]
    public async Task A_refused_passkey_sign_in_says_why(string status, string expected)
    {
        await using var browser = await OpenAsync("/prisijungti");
        await Fail(browser.Page, "**/api/v1/auth/passkeys/request-options", status);

        await browser.Page.GetByRole(AriaRole.Button, new() { Name = "Prisijungti prieigos raktu" }).ClickAsync();

        await ExpectMessageAsync(browser.Page, expected);
    }

    /// <summary>The code's step, reached through the page's own form (design 6.2).</summary>
    private static async Task<OpenPage> OpenAtTheCodeAsync()
    {
        var browser = await OpenAsync("/prisijungti");
        var email = E2ESteps.NewEmail();
        await browser.Page.GetByLabel("El. paštas").FillAsync(email);
        await browser.Page.GetByRole(AriaRole.Button, new() { Name = "Tęsti", Exact = true }).ClickAsync();
        await TestAccounts.RegisteredAsync(email, browser.Page.Context);
        await Assertions.Expect(browser.Page.GetByLabel("Šešių skaitmenų kodas")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        return browser;
    }

    private static async Task Fail(IPage page, string url, string status) =>
        await page.RouteAsync(url, route => route.FulfillAsync(status == "429" ? TooManyRequests : BadGateway));

    private static async Task ExpectMessageAsync(IPage page, string expected)
    {
        await Assertions.Expect(page.Locator(".note[role=alert]")).ToHaveTextAsync(expected);
        await Assertions.Expect(page.Locator("form button[type=submit]").First).ToBeEnabledAsync();
    }

    private static async Task<OpenPage> OpenAsync(string path)
    {
        var browser = await E2ERun.BrowserAsync();
        var context = await browser.NewContextAsync(new BrowserNewContextOptions { IgnoreHTTPSErrors = true, Locale = "lt-LT" });
        var page = await context.NewPageAsync();
        await page.GotoAsync(SignUpTests.BaseUrl!.TrimEnd('/') + path);
        await SignUpTests.WaitForInteractivityAsync(page);
        return new OpenPage(page);
    }

    private sealed record OpenPage(IPage Page) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await E2ETest.KeepScreenAsync(Page);
            await Page.Context.DisposeAsync();
        }
    }
}
