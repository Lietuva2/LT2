using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.5.1 to 8.5.3 against the running stack, whose open data is the stand-in's (invented MPs) and whose email is
/// caught by Mailpit: a person registers with a stand-in MP's official address without an invitation (the local stack has
/// <c>Registration:OfficialAddressesWithoutInvitation</c> on, migrator <c>--official-addresses-without-invitation</c>), gets
/// the take-over link in place of the code and completes the registration with it, sees the offer until the take-over,
/// takes the profile over with the same link and a passkey made by the virtual authenticator, sees
/// the line on the profile and adds an office member by a one-time link. Screenshots at 1280 and 390 px go to
/// <c>output/mp/shots</c>. The MP's account is deleted at the end, whatever happened (which ends the link); the office
/// member is an ordinary <c>@pavyzdys.test</c> account, deleted when the test is over (<see cref="E2ETest"/>).
/// </summary>
public sealed class MpTakeoverTests : E2ETest
{
    /// <summary>An invented MP of the stand-in's open data; this address exists only there and in Mailpit.</summary>
    private const string Official = "pavyzdys.gintare.sermuksnyte@lrs.lt";
    private const string Name = "Gintarė Šermukšnytė";
    private const string Slug = "gintare-sermuksnyte";

    private static string Base => E2ESteps.Base;

    private static string Shots => Path.Combine("output", "mp", "shots");

    [E2EFact]
    public async Task An_mp_registers_without_an_invitation_takes_the_profile_over_and_adds_an_office_member()
    {
        await using var mp = await PasskeyBrowser.StartAsync("native", 1280, 900);
        var page = mp.Page;
        try
        {
            // 1. Registration without an invitation: the official address is the proof. Its email is the take-over link
            // (design 8.5.2), which signs the pending account in and completes the registration on the take-over page.
            await page.GotoAsync(Base + "/prisijungti");
            var link = await E2ESteps.RegisterWithOfficialAddressHereAsync(page, Official, Name);

            // 2. Until the profile is taken over, the account's pages say so, with one button (design 8.5.1, 8.21: the MP part
            // is on "Profilis").
            await page.GotoAsync(Base + "/paskyra");
            var offer = page.Locator("#mp-offer");
            await Assertions.Expect(offer).ToContainTextAsync($"Prisijungėte oficialiu Seimo nario adresu. Seimo narys: {Name}.", new() { Timeout = E2ESteps.Slow });
            await E2ESteps.ShootBothAsync(page, Shots, "offer", offer);
            await Assertions.Expect(page.Locator("#mp-claim")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });

            // Nothing is public before the take-over is finished.
            using (var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }))
            {
                var html = System.Net.WebUtility.HtmlDecode(await http.GetStringAsync($"{Base}/p/{Slug}"));
                html.ShouldContain("Šermukšnytė", customMessage: "the swept page is the profile");
                html.ShouldNotContain("Profilį tvarko");
            }

            // 3. The registration's link again: what taking over means, then the passkey.
            await page.GotoAsync(link);
            var takeover = page.Locator("#takeover");
            await Assertions.Expect(takeover).ToContainTextAsync("bus atsiimtos iš šios paskyros pateiktos pozicijos", new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(takeover).ToContainTextAsync("vienintelis šios paskyros raktas");
            await E2ESteps.ShootBothAsync(page, Shots, "takeover", takeover);
            var submit = page.Locator("#takeover-submit");
            await Assertions.Expect(submit).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await submit.ClickAsync();
            await page.WaitForURLAsync(new Regex("/paskyra#mp-link$"), new() { Timeout = E2ESteps.Slow });

            // 4. Linked, in a passkey session, with one passkey. The page opens at the MP's part, which comes with the island, after the
            // browser has looked for it; so it does from the office's email, also when the account's answer is late.
            var linked = page.Locator("#mp-link");
            async Task OpensAtItAsync() => await page.WaitForFunctionAsync(
                "() => { const part = document.querySelector('#mp-link'); return part && Math.abs(part.getBoundingClientRect().top) < 150; }", null, new() { Timeout = 20_000 });
            await OpensAtItAsync();
            await page.GotoAsync(Base + "/metodika");
            await page.RouteAsync("**/api/v1/me", async route =>
            {
                await Task.Delay(1500);
                await route.ContinueAsync();
            });
            await page.GotoAsync(Base + "/paskyra#mp-link");
            await Assertions.Expect(linked).ToHaveCountAsync(0);
            await OpensAtItAsync();

            // A reader who has scrolled meanwhile stays where they are.
            await page.GotoAsync(Base + "/metodika");
            await page.GotoAsync(Base + "/paskyra#mp-link");
            await page.Mouse.WheelAsync(0, 40);
            await Assertions.Expect(linked).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
            (await page.EvaluateAsync<double>("() => scrollY")).ShouldBeLessThan(60);
            await page.UnrouteAsync("**/api/v1/me");
            await Assertions.Expect(linked).ToContainTextAsync($"Tvarkote Seimo nario profilį: {Name}.", new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(page.Locator("#mp-passkey-step")).ToHaveCountAsync(0);
            await page.GotoAsync(Base + "/paskyra/saugumas");
            await Assertions.Expect(page.Locator(".rows li").Filter(new() { HasText = "Ši sesija" })).ToContainTextAsync("prisijungta prieigos raktu");
            await Assertions.Expect(page.GetByText("Sukurta prieigos raktų: 1")).ToBeVisibleAsync();

            // Design 8.21: an MP's account has its list as an item of the header.
            var mpBills = page.Locator("#nav-mp-bills");
            await Assertions.Expect(mpBills).ToBeVisibleAsync();
            await Assertions.Expect(mpBills).ToHaveTextAsync("Kreipimaisi");
            await Assertions.Expect(page.Locator("#staff-menu")).ToHaveCountAsync(0);

            // 5. The line on the profile, for everyone.
            using (var http = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }))
            {
                System.Net.WebUtility.HtmlDecode(await http.GetStringAsync($"{Base}/p/{Slug}")).ShouldContain("Profilį tvarko Seimo narys arba jo biuras");
            }

            await page.GotoAsync($"{Base}/p/{Slug}");
            await Assertions.Expect(page.Locator("#managed-by")).ToContainTextAsync("Profilį tvarko Seimo narys arba jo biuras");
            await E2ESteps.ShootBothAsync(page, Shots, "profile");

            // 6. An office member: a one-time link, opened by a member in a passkey session.
            await page.GotoAsync(Base + "/paskyra");
            var invite = page.Locator("#mp-office-invite");
            await Assertions.Expect(invite).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await invite.ClickAsync();
            var officeLink = await page.Locator("#mp-office-link").GetAttributeAsync("href");
            officeLink.ShouldNotBeNull();
            officeLink.ShouldStartWith("/seimo-narys/biuras#", Case.Sensitive, "design 6.8: the token after the #");
            await E2ESteps.ShootBothAsync(page, Shots, "office-invitation", page.Locator("#mp-link"));

            await using (var member = await PasskeyBrowser.StartAsync("native", 1280, 900))
            {
                var m = member.Page;
                await PasskeyTests.RegisterAsync(m, "Biuro Narė (E2E)");
                await PasskeyTests.AddPasskeyAsync(m);
                await E2ESteps.SignOutOnAccountAsync(m);
                await m.WaitForURLAsync(new Regex("/$"));
                await PasskeyTests.SignInWithPasskeyAsync(m);
                await m.GotoAsync(Base + officeLink);
                var accept = m.Locator("#office-accept");
                await Assertions.Expect(accept).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
                await E2ESteps.ShootBothAsync(m, Shots, "office-acceptance");
                await accept.ClickAsync();
                await Assertions.Expect(m.Locator("#office-joined")).ToContainTextAsync($"Esate Seimo nario biuro narys. Seimo narys: {Name}.");
                member.ConsoleErrors.ShouldBeEmpty();
            }

            // 7. The MP's account sees its office by name.
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#mp-office-members")).ToContainTextAsync("Biuro Narė (E2E)", new() { Timeout = E2ESteps.Slow });
            await E2ESteps.ShootBothAsync(page, Shots, "office", page.Locator("#mp-link"));
            mp.ConsoleErrors.ShouldBeEmpty();
        }
        finally
        {
            // Deleting the MP's account ends the link (design 8.5.2); never throws, so it cannot hide the failure.
            try
            {
                var (status, body) = await E2ESteps.ApiAsync(page, "DELETE", "/api/v1/me");
                if (status != 204)
                {
                    Console.Error.WriteLine($"Clean-up: deleting the MP's account answered {status}: {body}");
                }
            }
            catch (PlaywrightException ex)
            {
                Console.Error.WriteLine($"Clean-up: deleting the MP's account failed: {ex.Message}");
            }
        }
    }
}
