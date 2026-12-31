using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Passkeys through a real browser (design 6.2), with Chromium's virtual WebAuthn authenticator over CDP: add a passkey
/// on the hello page, sign out, sign in with it. The same flow also runs with <c>navigator.credentials</c> wrapped the
/// way a password manager's extension does it, where the returned credential's <c>toJSON()</c> leaves out
/// <c>clientExtensionResults</c> or throws: ASP.NET Core Identity requires that property, so the page must not rely on
/// <c>toJSON()</c>.
/// </summary>
public sealed partial class PasskeyTests : E2ETest
{
    /// <summary>How <c>navigator.credentials</c> behaves in the browser.</summary>
    public static TheoryData<string> Browsers() => new("native", "password-manager-without-extension-results", "password-manager-toJSON-throws");

    [E2ETheory]
    [MemberData(nameof(Browsers))]
    public async Task A_person_adds_a_passkey_on_the_hello_page_and_signs_in_with_it(string browserKind)
    {
        await using var session = await PasskeyBrowser.StartAsync(browserKind);
        var page = session.Page;
        var email = await RegisterAsync(page);

        await AddPasskeyAsync(page);

        // A second attempt with the same authenticator: the server lists the existing key in excludeCredentials, so the
        // authenticator refuses instead of making a duplicate.
        await page.GetByRole(AriaRole.Button, new() { Name = "Sukurti prieigos raktą" }).ClickAsync();
        await Assertions.Expect(page.Locator(".note[role=alert]")).ToHaveTextAsync("Prieigos rakto naudojimas atšauktas arba nepavyko.");
        await Assertions.Expect(page.GetByText("Sukurta prieigos raktų: 1")).ToBeVisibleAsync();

        await E2ESteps.SignOutOnAccountAsync(page);
        await page.WaitForURLAsync(new Regex("/$"));
        await SignInWithPasskeyAsync(page);

        // Design 8.21: the sessions are on "Saugumas ir duomenys".
        await page.GotoAsync(E2ESteps.Base + "/paskyra/saugumas");
        var current = page.Locator(".rows li").Filter(new() { HasText = "Ši sesija" });
        await Assertions.Expect(current).ToContainTextAsync("prisijungta prieigos raktu");
        (await MeAsync(page)).GetProperty("email").GetString().ShouldBe(email);
        session.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task The_passkey_button_works_while_the_page_still_offers_the_passkey()
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        await RegisterAsync(page);
        await AddPasskeyAsync(page);
        await E2ESteps.SignOutOnAccountAsync(page);
        await page.WaitForURLAsync(new Regex("/$"));

        // Nobody picks the offered passkey: the request waits, and the button's own takes its place.
        await session.AnswerAsync(false);
        await OpenWithTheOfferWaitingAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Prisijungti prieigos raktu" }).ClickAsync();
        await Assertions.Expect(page.Locator("#passkey-button")).ToBeDisabledAsync();
        await session.AnswerAsync(true);

        await page.WaitForURLAsync(new Regex(@"^https?://[^/]+/$"), new() { Timeout = E2ESteps.Slow });
        session.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task A_passkey_picked_after_the_offers_challenge_has_ended_still_signs_in()
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        await RegisterAsync(page);
        await AddPasskeyAsync(page);
        await E2ESteps.SignOutOnAccountAsync(page);
        await page.WaitForURLAsync(new Regex("/$"));

        // As after five minutes on the page: the offer's challenge is gone when the passkey is picked. The next one holds.
        await page.RouteAsync("**/api/v1/auth/passkeys/request-options", async route =>
        {
            var answer = await route.FetchAsync();
            await page.Context.ClearCookiesAsync(new() { Name = "__Host-lt2.passkey" });
            await route.FulfillAsync(new() { Status = answer.Status, ContentType = "application/json", Body = await answer.TextAsync() });
        }, new() { Times = 1 });
        var answers = new List<int>();
        page.Response += (_, response) =>
        {
            if (response.Url.EndsWith("/api/v1/auth/passkeys/sign-in", StringComparison.Ordinal))
            {
                answers.Add(response.Status);
            }
        };

        await SignInWithPasskeyAsync(page);

        answers.ShouldBe([400, 200]);
    }

    /// <summary>
    /// Design 6.2: the sign-in page left by a link and opened again, in one document: the passkey picked on the second visit signs in there,
    /// once.
    /// </summary>
    [E2EFact]
    public async Task A_passkey_picked_on_a_second_visit_signs_in_once()
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        await RegisterAsync(page);
        await AddPasskeyAsync(page);
        await E2ESteps.SignOutOnAccountAsync(page);
        await page.WaitForURLAsync(new Regex("/$"));
        await session.AnswerAsync(false);
        await OpenWithTheOfferWaitingAsync(page);
        await page.Locator(".top__brand").ClickAsync();
        await page.WaitForURLAsync(new Regex(@"^https?://[^/]+/$"));
        await Assertions.Expect(page.Locator("#sign-in-form")).ToHaveCountAsync(0);
        await session.AnswerAsync(true);
        var signIns = 0;
        page.Request += (_, request) => signIns += request.Url.EndsWith("/api/v1/auth/passkeys/sign-in", StringComparison.Ordinal) ? 1 : 0;

        await page.Locator("#nav-sign-in").ClickAsync();

        await Assertions.Expect(page.Locator("#account-menu")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        signIns.ShouldBe(1);
        session.ConsoleErrors.ShouldBeEmpty();
    }

    /// <summary>
    /// <c>js/passkeys.js</c> on its own, with an invented credential, in the orders no page can be held to: who waited on a visit that is over
    /// gets nothing, and the passkey picked on the next one goes to that visit's own taker, whether it asks before the offer or after the answer.
    /// </summary>
    [E2ETheory]
    [InlineData("before-the-offer")]
    [InlineData("after-the-answer")]
    public async Task A_picked_passkey_goes_only_to_the_visit_it_was_picked_on(string asks)
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        await page.GotoAsync(E2ESteps.Base + "/metodika");

        var got = await page.EvaluateAsync<string[]>(
            """
            async (asks) => {
              const passkeys = await import("/js/passkeys.js");
              let pick;
              navigator.credentials.get = () => new Promise((resolve) => { pick = () => resolve({ id: "x", toJSON: () => ({ id: "picked", response: {} }) }); });
              const options = async () => JSON.stringify({ challenge: "AAAA" });
              const visit = () => {
                document.querySelector("form[data-passkey-offer]")?.remove();
                const form = document.body.appendChild(document.createElement("form"));
                form.dataset.passkeyOffer = "";
              };
              const said = (promise) => Promise.race([promise, new Promise((done) => setTimeout(() => done("waits"), 300))])
                .then((json) => json && json !== "waits" ? JSON.parse(json).id : String(json));

              visit();
              const first = passkeys.offered();
              passkeys.offer(options);

              visit();
              const early = asks === "before-the-offer" ? passkeys.offered() : null;
              const offering = passkeys.offer(options);
              while (!pick) await new Promise((done) => setTimeout(done, 10));
              await new Promise((done) => setTimeout(done, 50));
              pick();
              await offering;
              const answers = [await said(first), await said(early ?? passkeys.offered())];

              // Left with nobody back on it: whoever waits is told so.
              const last = passkeys.offered();
              document.querySelector("form[data-passkey-offer]").remove();
              passkeys.stopOffer();
              return [...answers, await said(last)];
            }
            """, asks);

        got.ShouldBe(["null", "picked", "null"]);
    }

    private static async Task OpenWithTheOfferWaitingAsync(IPage page)
    {
        await page.RunAndWaitForResponseAsync(
            () => page.GotoAsync(E2ESteps.Base + "/prisijungti"),
            r => r.Url.EndsWith("/api/v1/auth/passkeys/request-options", StringComparison.Ordinal) && r.Status == 200);
        await SignUpTests.WaitForInteractivityAsync(page);
    }

    [E2EFact]
    public async Task Signing_in_with_a_passkey_this_site_never_stored_says_it_did_not_work()
    {
        // Like a passkey a password manager saved although the server refused it: the browser offers it, the server
        // does not know it.
        await using var session = await PasskeyBrowser.StartAsync("native");
        await session.AddUnknownPasskeyAsync("lt2.localhost");
        var page = session.Page;
        await page.GotoAsync(SignUpTests.BaseUrl!.TrimEnd('/') + "/prisijungti");

        // The authenticator picks it as the page opens.
        await Assertions.Expect(page.Locator(".note[role=alert]")).ToHaveTextAsync("Prieigos rakto patikrinti nepavyko.");
        page.Url.ShouldEndWith("/prisijungti");
    }

    [E2EFact]
    public async Task When_the_server_cannot_verify_a_new_passkey_the_page_says_it_was_not_added_and_may_be_tried_again()
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        await RegisterAsync(page);

        // The authenticator saves the key, but what reaches the server cannot be verified.
        await page.RouteAsync("**/api/v1/auth/passkeys", async route =>
        {
            using var body = JsonDocument.Parse(route.Request.PostData!);
            var credential = JsonDocument.Parse(body.RootElement.GetProperty("credential").GetString()!).RootElement;
            var broken = credential.ToString().Replace(
                credential.GetProperty("response").GetProperty("clientDataJSON").GetString()!, "e30", StringComparison.Ordinal);
            await route.ContinueAsync(new() { PostData = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { credential = broken })) });
        });
        var add = page.GetByRole(AriaRole.Button, new() { Name = "Sukurti prieigos raktą" });
        await Assertions.Expect(add).ToBeEnabledAsync(new() { Timeout = 60_000 });
        await add.ClickAsync();

        await Assertions.Expect(page.Locator(".note[role=alert]")).ToHaveTextAsync(
            "Prieigos rakto patikrinti nepavyko. Prie šios paskyros jis nepridėtas, net jei naršyklė ar slaptažodžių tvarkyklė jį išsaugojo; galite bandyti dar kartą.");
        await Assertions.Expect(page.GetByText("Sukurta prieigos raktų: 0")).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task A_granted_staff_role_is_activated_with_the_code_in_a_passkey_session()
    {
        await using var session = await PasskeyBrowser.StartAsync("native");
        var page = session.Page;
        var email = await RegisterAsync(page);
        await AddPasskeyAsync(page);
        await E2ESteps.SignOutOnAccountAsync(page);
        await page.WaitForURLAsync(new Regex("/$"));
        await SignInWithPasskeyAsync(page);
        (await MeAsync(page)).GetProperty("activeStaffRoles").GetArrayLength().ShouldBe(0);

        // Another browser with a passkey of its own and a session made with it: activation removes both (design 6.2).
        await using var elsewhere = await PasskeyBrowser.StartAsync("native");
        await elsewhere.Page.GotoAsync(E2ESteps.Base + "/prisijungti");
        await SignUpTests.WaitForInteractivityAsync(elsewhere.Page);
        var codes = await Mailpit.IdsAsync(Mailpit.CodeQuery(email));
        await elsewhere.Page.GetByLabel("El. paštas").FillAsync(email);
        await elsewhere.Page.GetByRole(AriaRole.Button, new() { Name = "Tęsti", Exact = true }).ClickAsync();
        await elsewhere.Page.GetByLabel("Šešių skaitmenų kodas").FillAsync(await Mailpit.NewCodeAsync(email, codes));
        await elsewhere.Page.GetByRole(AriaRole.Button, new() { Name = "Prisijungti", Exact = true }).ClickAsync();
        await Assertions.Expect(elsewhere.Page.Locator("#account-menu")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await elsewhere.Page.GotoAsync(E2ESteps.Base + "/paskyra/saugumas");
        await E2ESteps.ChooseAsync(elsewhere.Page.GetByRole(AriaRole.Button, new() { Name = "Sukurti prieigos raktą" }));
        await Assertions.Expect(elsewhere.Page.GetByText("Sukurta prieigos raktų: 2")).ToBeVisibleAsync();
        await E2ESteps.SignOutOnAccountAsync(elsewhere.Page);
        await elsewhere.Page.WaitForURLAsync(new Regex("/$"));
        await SignInWithPasskeyAsync(elsewhere.Page);

        // The server grants the role and prints the code once; the administrator passes it on in person.
        var output = await Compose.RunAsync("run", "--rm", "--no-deps", "migrator", "--grant-role", "moderator", email);
        var code = ActivationCode().Match(output).Value;
        code.ShouldNotBeNullOrEmpty("the migrator prints the activation code");

        // Design 8.21: a granted role is activated on "Saugumas ir duomenys".
        await page.GotoAsync(E2ESteps.Base + "/paskyra/saugumas");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Darbuotojo vaidmens aktyvinimas" })).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await SignUpTests.WaitForInteractivityAsync(page);
        var sessions = page.Locator("section[aria-labelledby=sessions-title] .rows li");
        await Assertions.Expect(sessions).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#staff-menu")).ToHaveCountAsync(0);
        await page.GetByLabel("Aktyvinimo kodas").FillAsync(code.ToLowerInvariant());
        await page.GetByRole(AriaRole.Button, new() { Name = "Aktyvinti" }).ClickAsync();

        await Assertions.Expect(page.GetByText("Vaidmuo aktyvintas.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Aktyvinimo kodas")).ToHaveCountAsync(0);

        // On the page as it stands: the staff menu has come, without the administrator's part, the ended session is gone, the message stays.
        await Assertions.Expect(page.Locator("#staff-menu")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#staff-menu")).Not.ToContainTextAsync("Administravimas");
        await Assertions.Expect(sessions).ToHaveCountAsync(1);
        await Assertions.Expect(sessions).ToContainTextAsync("Ši sesija");
        await Assertions.Expect(page.GetByText("Vaidmuo aktyvintas.")).ToBeVisibleAsync();
        var me = await MeAsync(page);
        me.GetProperty("activeStaffRoles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["moderator"]);
        me.GetProperty("passkeyCount").GetInt32().ShouldBe(1);
        session.ConsoleErrors.ShouldBeEmpty();
    }

    /// <summary>Registers through the pages: the address, the emailed code, then the name, the age and the invitation.</summary>
    internal static async Task<string> RegisterAsync(IPage page, string displayName = "Rūta M.")
    {
        var email = E2ESteps.NewEmail();
        await page.GotoAsync(E2ESteps.Base + "/prisijungti");
        await E2ESteps.RegisterHereAsync(page, email, displayName, SignUpTests.Invitation);
        await page.WaitForURLAsync(new Regex("/paskyra#po-registracijos$"), new() { Timeout = E2ESteps.Slow });

        // Design 8.21: the sessions, passkeys and known browsers are on "Saugumas ir duomenys"; the browser stays there.
        await page.GotoAsync(E2ESteps.Base + "/paskyra/saugumas");
        await Assertions.Expect(page.GetByText("prisijungta kodu")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        return email;
    }

    internal static async Task AddPasskeyAsync(IPage page)
    {
        var add = page.GetByRole(AriaRole.Button, new() { Name = "Sukurti prieigos raktą" });
        await Assertions.Expect(add).ToBeEnabledAsync(new() { Timeout = 60_000 });
        await add.ClickAsync();
        await Assertions.Expect(page.GetByText("Prieigos raktas sukurtas.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Sukurta prieigos raktų: 1")).ToBeVisibleAsync();
    }

    /// <summary>
    /// The sign-in page asks for a saved passkey as it opens (design 6.2) and the virtual authenticator answers at once, as a person
    /// picking it does: nothing on the page is pressed.
    /// </summary>
    internal static async Task SignInWithPasskeyAsync(IPage page)
    {
        await page.GotoAsync(SignUpTests.BaseUrl!.TrimEnd('/') + "/prisijungti", new() { WaitUntil = WaitUntilState.Commit });
        await page.WaitForURLAsync(new Regex(@"^https?://[^/]+/$"));
        await TestAccounts.SessionOfAsync(page.Context);
    }

    internal static async Task<JsonElement> MeAsync(IPage page) =>
        JsonDocument.Parse(await page.EvaluateAsync<string>("async () => await (await fetch('/api/v1/me')).text()")).RootElement;

    [GeneratedRegex("[0-9A-Z]{4}-[0-9A-Z]{4}-[0-9A-Z]{4}-[0-9A-Z]{4}")]
    internal static partial Regex ActivationCode();
}

/// <summary>A headless browser with a virtual WebAuthn authenticator (user verification on), optionally password-manager-like.</summary>
internal sealed class PasskeyBrowser : IAsyncDisposable
{
    /// <summary>
    /// Wraps <c>navigator.credentials.create</c> and <c>.get</c> the way a password manager's extension does: the returned
    /// credential's <c>toJSON()</c> either drops <c>clientExtensionResults</c> or throws.
    /// </summary>
    private const string PasswordManagerScript = """
        (() => {
          const mode = "__MODE__";
          const wrap = (original) => async (...args) => {
            const credential = await original(...args);
            if (!credential) return credential;
            const toJSON = credential.toJSON ? credential.toJSON.bind(credential) : null;
            Object.defineProperty(credential, "toJSON", {
              configurable: true,
              value: mode === "password-manager-toJSON-throws"
                ? () => { throw new TypeError("toJSON is not supported by this credential"); }
                : () => { const json = toJSON(); delete json.clientExtensionResults; return json; },
            });
            return credential;
          };
          navigator.credentials.create = wrap(navigator.credentials.create.bind(navigator.credentials));
          navigator.credentials.get = wrap(navigator.credentials.get.bind(navigator.credentials));
        })();
        """;

    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;

    private PasskeyBrowser(IPlaywright playwright, IBrowser browser, IPage page)
    {
        _playwright = playwright;
        _browser = browser;
        Page = page;
    }

    public IPage Page { get; }

    private ICDPSession? Cdp { get; set; }

    private string AuthenticatorId { get; set; } = "";

    /// <summary>Puts a discoverable passkey for <paramref name="rpId"/> on the virtual authenticator that no server has seen.</summary>
    public async Task AddUnknownPasskeyAsync(string rpId)
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        await Cdp!.SendAsync("WebAuthn.addCredential", new Dictionary<string, object>
        {
            ["authenticatorId"] = AuthenticatorId,
            ["credential"] = new Dictionary<string, object>
            {
                ["credentialId"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                ["isResidentCredential"] = true,
                ["rpId"] = rpId,
                ["privateKey"] = Convert.ToBase64String(key.ExportPkcs8PrivateKey()),
                ["userHandle"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)),
                ["signCount"] = 0,
            },
        });
    }

    /// <summary>Whether the authenticator answers a request at once, as a person who picks the passkey, or leaves it waiting.</summary>
    public async Task AnswerAsync(bool answers) =>
        await Cdp!.SendAsync("WebAuthn.setAutomaticPresenceSimulation", new Dictionary<string, object>
        {
            ["authenticatorId"] = AuthenticatorId,
            ["enabled"] = answers,
        });

    public List<string> ConsoleErrors { get; } = [];

    public static async Task<PasskeyBrowser> StartAsync(string kind, int width = 1280, int height = 900)
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = SignUpTests.Channel, Headless = true });
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            IgnoreHTTPSErrors = true, // Caddy's local certificate authority is not trusted by the test browser.
            Locale = "lt-LT",
            ViewportSize = new ViewportSize { Width = width, Height = height },
        });
        if (kind != "native")
        {
            await context.AddInitScriptAsync(PasswordManagerScript.Replace("__MODE__", kind, StringComparison.Ordinal));
        }

        var page = await context.NewPageAsync();
        var result = new PasskeyBrowser(playwright, browser, page);
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                result.ConsoleErrors.Add(message.Text);
            }
        };

        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("WebAuthn.enable", new Dictionary<string, object> { ["enableUI"] = false });
        var added = await cdp.SendAsync("WebAuthn.addVirtualAuthenticator", new Dictionary<string, object>
        {
            ["options"] = new Dictionary<string, object>
            {
                ["protocol"] = "ctap2",
                ["transport"] = "internal",
                ["hasResidentKey"] = true,
                ["hasUserVerification"] = true,
                ["isUserVerified"] = true,
                ["automaticPresenceSimulation"] = true,
            },
        });
        result.Cdp = cdp;
        result.AuthenticatorId = added!.Value.GetProperty("authenticatorId").GetString()!;
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        // The session the browser ends with, for deleting its account after the test (TestAccounts), and its last screen,
        // kept if the test failed.
        await TestAccounts.SessionOfAsync(Page.Context);
        await E2ETest.KeepScreenAsync(Page);
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }
}
