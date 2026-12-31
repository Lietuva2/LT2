using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 6.2, "Confirming identity" and "Speaking for an organisation", against a stack with the invented identity provider
/// (deploy/standin.env): the way to the provider's page and back, which no other test makes in a browser, and what an
/// organisation's representative meets once a confirmed identity and a passkey are needed.
/// </summary>
public sealed class IdentityTests(AdministratorFixture administrator) : E2ETest, IClassFixture<AdministratorFixture>
{
    private const string RepresentativesFrom = "Identity:RepresentativesFrom";

    private static string Base => E2ESteps.Base;

    /// <summary>An invented adult of this test: the invented provider's numbers under 9000.</summary>
    private static string NewPerson() => Random.Shared.Next(1_000, 9_000).ToString(CultureInfo.InvariantCulture);

    [E2EFact]
    public async Task A_member_confirms_at_the_provider_and_removes_it_and_a_minor_or_a_second_account_is_refused()
    {
        var person = NewPerson();
        await using var member = await PasskeyBrowser.StartAsync("native", 390, 844);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Tvirtinanti Narė");
        await Assertions.Expect(page.Locator("#identity-start")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await E2ESteps.NoSidewaysScrollAsync(page);

        // Under 18: refused, and the account is as it was.
        await AnswerAtProviderAsync(page, page.Locator("#identity-start"), "9001");
        await Assertions.Expect(page.Locator("#identity-failed")).ToContainTextAsync("tik 18 metų ir vyresni", new() { Timeout = E2ESteps.Slow });
        await page.Locator("#identity-to-account").ClickAsync();
        await Assertions.Expect(page.Locator("#identity-start")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });

        // An adult: confirmed, and neither the page's address nor the history keeps the provider's answer.
        await AnswerAtProviderAsync(page, page.Locator("#identity-start"), person);
        await Assertions.Expect(page.Locator("#identity-confirmed")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        page.Url.ShouldBe(Base + "/paskyra/saugumas#identity", "back where it was started, without the one-time code (design 6.8)");
        await E2ESteps.NoSidewaysScrollAsync(page);

        // The same person on another account is refused.
        await using var other = await PasskeyBrowser.StartAsync("native");
        var second = other.Page;
        await PasskeyTests.RegisterAsync(second, "Antra Paskyra");
        await AnswerAtProviderAsync(second, second.Locator("#identity-start"), person);
        await Assertions.Expect(second.Locator("#identity-failed")).ToContainTextAsync("jau patvirtino kitą", new() { Timeout = E2ESteps.Slow });

        // Removed on the first, the person may confirm the second.
        await page.Locator("#identity-remove").ClickAsync();
        await page.Locator("#identity-remove-confirm").ClickAsync();
        await Assertions.Expect(page.Locator("#identity-start")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await second.Locator("#identity-to-account").ClickAsync();
        await AnswerAtProviderAsync(second, second.Locator("#identity-start"), person);
        await Assertions.Expect(second.Locator("#identity-confirmed")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });

        // The server answers a refusal with an error status, which the browser itself writes to the console.
        member.ConsoleErrors.ShouldAllBe(e => e.StartsWith("Failed to load resource"));
        other.ConsoleErrors.ShouldAllBe(e => e.StartsWith("Failed to load resource"));
    }

    [E2EFact]
    public async Task An_administrator_confirms_a_person_by_hand_and_takes_it_back()
    {
        await using var member = await PasskeyBrowser.StartAsync("native");
        var page = member.Page;
        var email = await PasskeyTests.RegisterAsync(page, "Dokumentą Parodęs");
        var admin = await administrator.PageAsync();
        await admin.GotoAsync(Base + "/administravimas/paskyros");
        var confirm = admin.Locator("#acc-identity-confirm");
        await Assertions.Expect(confirm).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await admin.Locator("#acc-identity-address").FillAsync(email);
        await admin.Locator("#acc-identity-code").FillAsync(NewPerson());
        await confirm.ClickAsync();
        await Assertions.Expect(admin.GetByText("Į skaičius žmogus bus įtrauktas naktį")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });

        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#identity-confirmed")).ToContainTextAsync("Pagal asm", new() { Timeout = E2ESteps.Slow });

        await admin.Locator("#acc-identity-address").FillAsync(email);
        await admin.Locator("#acc-identity-remove").ClickAsync();
        await Assertions.Expect(admin.GetByText("Patvirtinimas pašalintas.")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#identity-start")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        member.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task A_representative_confirms_identity_makes_a_passkey_and_replaces_a_lost_one_in_another_browser()
    {
        var person = NewPerson();
        await using var representative = await PasskeyBrowser.StartAsync("native");
        var page = representative.Page;
        var email = await PasskeyTests.RegisterAsync(page, "Atstovaujanti Narė");
        var profile = await RegisterOrganisationAsync(page);
        var before = await administrator.ChangeSettingAsync(RepresentativesFrom, "2026-01-01");
        try
        {
            // 1. The organisation's part says the one step missing, and leads to it.
            await page.GotoAsync(Base + profile);
            var identity = page.Locator("#manage-representing-identity a");
            await Assertions.Expect(identity).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(page.Locator("#confirm-address")).ToHaveCountAsync(0);
            await identity.ClickAsync();
            await page.WaitForURLAsync(new Regex("/paskyra/saugumas#identity&tikslas=[^&]+$"), new() { Timeout = E2ESteps.Slow });
            await AnswerAtProviderAsync(page, page.Locator("#identity-start"), person);

            // 2. Then, back on the organisation's page, the passkey: made and signed in with in place.
            await page.WaitForURLAsync(Base + profile, new() { Timeout = E2ESteps.Slow });
            var create = page.Locator("#manage-representing-create-passkey");
            await Assertions.Expect(create).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await create.ClickAsync();
            await page.Locator("#manage-passkey-step-confirm").ClickAsync();
            await Assertions.Expect(page.Locator("#confirm-address")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            page.Url.ShouldEndWith(profile);

            // 3. Another browser, signed in by the emailed code, has no passkey: they are locked until the person shows again who they are.
            await using var replacement = await PasskeyBrowser.StartAsync("native");
            var other = replacement.Page;
            await SignInByCodeAsync(other, email);
            await other.GotoAsync(Base + "/paskyra/saugumas");
            await Assertions.Expect(other.Locator("#passkeys-locked")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(other.Locator("#add-passkey")).ToHaveCountAsync(0);
            await other.Locator("#passkey-lost > summary").ClickAsync();
            await AnswerAtProviderAsync(other, other.Locator("#passkey-lost-start"), NewPersonBut(person));
            await Assertions.Expect(other.Locator("#identity-failed")).ToContainTextAsync("ne tas asmuo", new() { Timeout = E2ESteps.Slow });
            await other.GotoAsync(Base + "/paskyra/saugumas");
            await other.Locator("#passkey-lost > summary").ClickAsync();
            await AnswerAtProviderAsync(other, other.Locator("#passkey-lost-start"), person);
            await Assertions.Expect(other.Locator("#identity-shown")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            await other.Locator("#identity-to-passkeys").ClickAsync();
            await Assertions.Expect(other.Locator("#passkeys-replace")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            await PasskeyTests.AddPasskeyAsync(other);

            // The new passkey replaced the first, whose session ended; this session speaks for the organisation.
            (await Mailpit.MailAsync(email, "prieigos raktas pakeistas kitu")).ShouldNotBeEmpty();
            (await E2ESteps.ApiAsync(page, "GET", "/api/v1/me")).Status.ShouldBe(401, "the sessions of the lost passkey end");
            await other.GotoAsync(Base + profile);
            await Assertions.Expect(other.Locator("#confirm-address")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        }
        finally
        {
            await administrator.RestoreSettingAsync(before);
        }
    }

    /// <summary>
    /// Design 6.2: the page to go back to is the visit's that carried it. One left without confirming, before or at the provider, leads
    /// neither a later visit nor a sign-in away.
    /// </summary>
    [E2EFact]
    public async Task A_page_confirming_was_not_finished_from_is_not_gone_back_to_later()
    {
        const string FromBill = "/paskyra/saugumas#identity&tikslas=%2Fseimas%2FXVP-0412";
        await using var member = await PasskeyBrowser.StartAsync("native");
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Apsigalvojanti Narė");
        var start = page.Locator("#identity-start");
        Task<string?> KeptAsync() => page.EvaluateAsync<string?>("() => sessionStorage.getItem('lt2.return-path')");

        // Come from a bill, and left again: nothing is kept.
        await page.GotoAsync(Base + "/projektai");
        await page.GotoAsync(Base + FromBill);
        await Assertions.Expect(start).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        (await KeptAsync()).ShouldBeNull();

        // Given up at the provider, then a visit of its own: its answer leads back to that visit, refused and retried or not.
        await start.ClickAsync();
        await page.WaitForURLAsync(new Regex(@"/paskyra/tapatybe/bandymas\?"), new() { Timeout = E2ESteps.Slow });
        (await KeptAsync()).ShouldBe("identity:/seimas/XVP-0412");
        await page.GotoAsync(Base + "/paskyra/saugumas");
        await AnswerAtProviderAsync(page, start, "9001");
        await Assertions.Expect(page.Locator("#identity-failed")).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await Assertions.Expect(page.Locator("#identity-back")).ToHaveCountAsync(0);

        // From the bill again: refused, retried from there, and back on the bill.
        await page.GotoAsync(Base + "/projektai");
        await page.GotoAsync(Base + FromBill);
        await AnswerAtProviderAsync(page, start, "9001");
        await Assertions.Expect(page.Locator("#identity-back")).ToHaveAttributeAsync("href", "/seimas/XVP-0412", new() { Timeout = E2ESteps.Slow });
        await page.Locator("#identity-to-account").ClickAsync();
        await AnswerAtProviderAsync(page, start, NewPerson());
        await page.WaitForURLAsync(Base + "/seimas/XVP-0412#side-confirmed", new() { Timeout = E2ESteps.Slow });
        (await KeptAsync()).ShouldBeNull();
    }

    /// <summary>Presses <paramref name="start"/>, answers as the invented <paramref name="person"/> on the provider's page and is sent back.</summary>
    private static async Task AnswerAtProviderAsync(IPage page, ILocator start, string person)
    {
        await Assertions.Expect(start).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await start.ClickAsync();
        await page.WaitForURLAsync(new Regex(@"/paskyra/tapatybe/bandymas\?"), new() { Timeout = E2ESteps.Slow });
        await page.Locator("#invented-person").FillAsync(person);
        await page.Locator("#invented-confirm").ClickAsync();
    }

    private static string NewPersonBut(string person)
    {
        var other = NewPerson();
        return other == person ? NewPersonBut(person) : other;
    }

    /// <summary>Registers an organisation with a website, whose confirming form then shows whether its representative may act; returns its page's path.</summary>
    internal static async Task<string> RegisterOrganisationAsync(IPage page)
    {
        var run = Guid.NewGuid().ToString("N")[..8];
        await page.GotoAsync(Base + "/organizacijos/nauja");
        await Assertions.Expect(page.Locator("#org-name")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
        await page.Locator("#org-name").FillAsync($"Bandomoji atstovų bendrija {run} {OrganisationFlowTests.Marker}");
        await page.Locator("#org-description").FillAsync("Išgalvota organizacija (E2E bandymas).");
        await page.Locator("#org-website").FillAsync($"https://www.e2e-{run}.pavyzdys.test");
        await page.Locator("#org-submit").ClickAsync();
        await page.WaitForURLAsync(new Regex("/o/bandomoji-atstovu-bendrija-"), new() { Timeout = E2ESteps.Slow });
        return new Uri(page.Url).AbsolutePath;
    }

    private static async Task SignInByCodeAsync(IPage page, string email)
    {
        await page.GotoAsync(Base + "/prisijungti");
        await SignUpTests.WaitForInteractivityAsync(page);
        await page.GetByLabel("El. paštas").FillAsync(email);
        var codes = await Mailpit.IdsAsync(Mailpit.CodeQuery(email));
        await page.GetByRole(AriaRole.Button, new() { Name = "Tęsti", Exact = true }).ClickAsync();
        await page.GetByLabel("Šešių skaitmenų kodas").FillAsync(await Mailpit.NewCodeAsync(email, codes));
        await page.GetByRole(AriaRole.Button, new() { Name = "Prisijungti", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => !new Uri(url).AbsolutePath.StartsWith("/prisijungti", StringComparison.Ordinal), new() { Timeout = E2ESteps.Slow });
    }
}
