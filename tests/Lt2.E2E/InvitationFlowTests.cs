using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 6.2 (decided 2026-11-13): a member's invitation link opens the registration form with the code filled in;
/// once the invited person completes registration, the member's count rises. The account page shows the code without
/// JavaScript. With the setting that asks for a code off, the form has no code field and a link's code still counts.
/// </summary>
public sealed class InvitationFlowTests(AdministratorFixture administrator) : E2ETest, IClassFixture<AdministratorFixture>
{
    private static string Base => SignUpTests.BaseUrl!.TrimEnd('/');

    [E2EFact]
    public async Task A_members_link_opens_registration_with_the_code_and_the_count_rises_when_the_invited_person_completes()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var a = member.Page;
        await PasskeyTests.RegisterAsync(a, "Kviečianti Narė");
        await a.GotoAsync($"{Base}/paskyra/dalyvavimas");
        var link = a.Locator("#invite-link");
        await Assertions.Expect(link).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(a.Locator("#invite-count")).ToHaveTextAsync("Su jūsų kodu užsiregistravo: 0.");
        var url = await link.InnerTextAsync();
        var code = await a.Locator("#invite-code").InnerTextAsync();
        url.ShouldEndWith("/prisijungti#kodas=" + code, Case.Sensitive, "design 6.8: the code after the #, never sent by the browser");
        await a.ScreenshotAsync(new() { Path = Shot("invitation-account-1280.png"), FullPage = true });

        // The invited person follows the link: registration, with the code filled in and the plain notice.
        await using var invited = await PasskeyBrowser.StartAsync("native", 390, 844);
        var b = invited.Page;
        var email = E2ESteps.NewEmail("pakviesta");
        await b.GotoAsync(url);
        await SignUpTests.WaitForInteractivityAsync(b);
        await Assertions.Expect(b.GetByLabel("Kvietimo kodas")).ToHaveValueAsync(code);
        await Assertions.Expect(b.GetByText("Kvietėjas matys tik bendrą registracijų su jo kodu skaičių.", new() { Exact = false })).ToBeVisibleAsync();
        await E2ESteps.RegisterHereAsync(b, email, "Pakviesta Asmenybė");
        await b.WaitForURLAsync(new Regex("/paskyra#po-registracijos$"), new() { Timeout = E2ESteps.Slow });

        // The inviter's count rises; nothing names the invited person.
        await a.ReloadAsync();
        await Assertions.Expect(a.Locator("#invite-count")).ToHaveTextAsync("Su jūsų kodu užsiregistravo: 1.", new() { Timeout = 30_000 });
        (await a.ContentAsync()).ShouldNotContain("Pakviesta Asmenybė");
        member.ConsoleErrors.ShouldBeEmpty();
        invited.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task The_account_page_shows_the_code_and_count_without_javascript()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var a = member.Page;
        await PasskeyTests.RegisterAsync(a, "Be Scenarijų Narė");
        var cookies = await a.Context.CookiesAsync();

        var browser = await E2ERun.BrowserAsync();
        await using var context = await browser.NewContextAsync(new() { JavaScriptEnabled = false, IgnoreHTTPSErrors = true, Locale = "lt-LT" });
        await context.AddCookiesAsync(cookies.Select(c => new Cookie { Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path, Secure = c.Secure, HttpOnly = c.HttpOnly, SameSite = c.SameSite, Expires = c.Expires }));
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{Base}/paskyra/dalyvavimas");
        await Assertions.Expect(page.Locator("#invite-code")).ToHaveTextAsync(new Regex("^[2-9A-HJKMNP-TV-Z]{4}-[2-9A-HJKMNP-TV-Z]{4}$"));
        await Assertions.Expect(page.Locator("#invite-count")).ToHaveTextAsync("Su jūsų kodu užsiregistravo: 0.");
    }

    [E2EFact]
    public async Task With_registration_open_to_all_no_code_is_asked_and_a_links_code_still_counts()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 800);
        var a = member.Page;
        await PasskeyTests.RegisterAsync(a, "Kviečianti Narė");
        await a.GotoAsync($"{Base}/paskyra/dalyvavimas");
        await Assertions.Expect(a.Locator("#invite-link")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        var url = await a.Locator("#invite-link").InnerTextAsync();
        var before = await administrator.ChangeSettingAsync("Registration:RequireInvitation", "ne");
        try
        {
            // Without a link: no field, no word about a code, and the registration completes.
            await using var visitor = await PasskeyBrowser.StartAsync("native", 390, 844);
            var v = visitor.Page;
            await v.GotoAsync($"{Base}/prisijungti?registruotis=true");
            await SignUpTests.WaitForInteractivityAsync(v);
            await Assertions.Expect(v.GetByLabel("El. paštas")).ToBeVisibleAsync();
            await Assertions.Expect(v.Locator("#reg-invite")).ToHaveCountAsync(0);
            await Assertions.Expect(v.Locator("#reg-invited")).ToHaveCountAsync(0);
            (await v.Locator("main").InnerTextAsync()).ShouldNotContain("kvietim", Case.Insensitive);
            await E2ESteps.RegisterHereAsync(v, E2ESteps.NewEmail("atejusi"), "Atėjusi Asmenybė");

            // With a member's link: said that they came by it, and counted.
            await using var invited = await PasskeyBrowser.StartAsync("native", 390, 844);
            var b = invited.Page;
            await b.GotoAsync(url);
            await SignUpTests.WaitForInteractivityAsync(b);
            await Assertions.Expect(b.Locator("#reg-invited")).ToBeVisibleAsync();
            await Assertions.Expect(b.Locator("#reg-invite")).ToHaveCountAsync(0);
            await E2ESteps.RegisterHereAsync(b, E2ESteps.NewEmail("pakviesta"), "Pakviesta Asmenybė");
            await a.ReloadAsync();
            await Assertions.Expect(a.Locator("#invite-count")).ToHaveTextAsync("Su jūsų kodu užsiregistravo: 1.", new() { Timeout = E2ESteps.Slow });

            // A link that holds no code at all, longer than any: passed over, not a form nobody can send.
            await using var broken = await PasskeyBrowser.StartAsync("native", 390, 844);
            var c = broken.Page;
            await c.GotoAsync($"{Base}/prisijungti#kodas={new string('A', 200)}");
            await SignUpTests.WaitForInteractivityAsync(c);
            await Assertions.Expect(c.GetByRole(AriaRole.Button, new() { Name = "Registruotis", Exact = true })).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(c.Locator("#reg-invited")).ToHaveCountAsync(0);
            await E2ESteps.RegisterHereAsync(c, E2ESteps.NewEmail("netikra.nuoroda"), "Su Netikra Nuoroda");

            visitor.ConsoleErrors.ShouldBeEmpty();
            invited.ConsoleErrors.ShouldBeEmpty();
            broken.ConsoleErrors.ShouldBeEmpty();
        }
        finally
        {
            await administrator.RestoreSettingAsync(before);
        }
    }

    private static string Shot(string name)
    {
        Directory.CreateDirectory(Path.Combine("output", "invitations"));
        return Path.Combine("output", "invitations", name);
    }
}
