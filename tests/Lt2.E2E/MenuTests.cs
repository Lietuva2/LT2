using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.21 against the stack: the menu on one line at 768 and 1280 px and the phone's bar at 360 and 390 px, in both themes, for a
/// visitor and a member; the sections reaching each other and "Daugiau", with and without script; the views of "Projektai"; the
/// account item with the keyboard. Screenshots go to <c>output/menu</c>.
/// </summary>
public sealed class MenuTests : E2ETest
{
    private static readonly int[] Widths = [360, 390, 768, 1280];

    private static string Shots => Path.Combine("output", "menu");

    /// <summary>
    /// Null when the brand and every visible item of the menu share one line and, under 48rem, the bar with its items (four, a member's five) stands at
    /// the bottom of the window; otherwise what is wrong.
    /// </summary>
    private static Task<string?> MenuProblemAsync(IPage page) =>
        page.EvaluateAsync<string?>(
            """
            () => {
              const box = e => e.getBoundingClientRect();
              const visible = e => box(e).width > 0;
              const brand = box(document.querySelector('.top__brand'));
              const phone = matchMedia('(max-width: 47.99rem)').matches;
              const shown = [...document.querySelectorAll('.top__nav > *')].map(e => e.matches('details') ? e.querySelector('summary') : e).filter(visible);
              if (shown.length !== (phone ? 1 : 6)) return 'found ' + shown.length + ' menu items';
              const middles = [brand, ...shown.map(box)].map(r => Math.round(r.top + r.height / 2));
              if (Math.max(...middles) - Math.min(...middles) > 8) return 'not one line: ' + middles.join(',');
              if (Math.min(...shown.map(e => box(e).left)) < brand.right) return 'an item runs into the brand';
              const bar = document.querySelector('#phone-bar');
              if (visible(bar) !== phone) return phone ? 'no bar on a phone' : 'a bar on a wide screen';
              if (!phone) return null;
              if (Math.abs(box(bar).bottom - innerHeight) > 1) return 'the bar is not at the bottom';
              const items = [...bar.querySelectorAll('.bar__item')];
              if (items.length !== (document.querySelector('#bar-activity') ? 5 : 4) || items.some(e => box(e).height < 44 || e.scrollWidth > e.clientWidth)) return 'the items of the bar';
              return null;
            }
            """);

    private static async Task ShootMenuAsync(IPage page, string who)
    {
        Directory.CreateDirectory(Shots);
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await page.EmulateMediaAsync(new() { ColorScheme = scheme });
            foreach (var width in Widths)
            {
                await page.SetViewportSizeAsync(width, width >= 768 ? 900 : 780);
                foreach (var path in new[] { "/", "/seimas/XVP-0412" })
                {
                    await page.GotoAsync(E2ESteps.Base + path);
                    await Assertions.Expect(page.Locator("#appeal-title, main h1").First).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
                    (await MenuProblemAsync(page)).ShouldBeNull($"{who} {path} at {width} px");
                    await E2ESteps.NoSidewaysScrollAsync(page);
                }

                var name = $"{who}-{width}-{(scheme == ColorScheme.Dark ? "dark" : "light")}";
                await page.Locator("header").ScreenshotAsync(new() { Path = Path.Combine(Shots, $"header-{name}.png") });
                await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"bill-{name}.png"), FullPage = true });
            }
        }

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.SetViewportSizeAsync(1280, 900);
    }

    [E2EFact]
    public async Task For_a_visitor_the_menu_and_the_phones_bar_fit_in_both_themes()
    {
        await using var visitor = await PasskeyBrowser.StartAsync("native", 1280, 900);
        await ShootMenuAsync(visitor.Page, "visitor");
        await Assertions.Expect(visitor.Page.Locator("nav.top__nav > a")).ToHaveTextAsync(["Projektai", "Balsavimai", "Seimo nariai", "Suvestinės", "Statistika", "Prisijungti"]);
        visitor.ConsoleErrors.ShouldBeEmpty();
    }

    /// <summary>Owner, 2026-12-28: "Daugiau" opens by a press, also without script; a press outside closes it, and it stands over the page's end.</summary>
    [E2EFact]
    public async Task On_a_phone_Daugiau_opens_the_rest_of_the_menu_and_a_press_outside_closes_it()
    {
        await using var visitor = await PasskeyBrowser.StartAsync("native", 1280, 900);
        foreach (var script in new[] { true, false })
        {
            await using var context = await visitor.Page.Context.Browser!.NewContextAsync(new()
            {
                IgnoreHTTPSErrors = true, Locale = "lt-LT", JavaScriptEnabled = script, HasTouch = true, IsMobile = true,
                ViewportSize = new() { Width = 340, Height = 780 },
            });
            var page = await context.NewPageAsync();
            await page.GotoAsync(E2ESteps.Base + "/metodika");
            var digests = page.Locator("#bar-digests");
            await Assertions.Expect(digests).ToBeHiddenAsync();
            await page.Locator("#bar-more-toggle").TapAsync();
            await Assertions.Expect(digests).ToBeVisibleAsync();
            await E2ESteps.NoSidewaysScrollAsync(page, "\"Daugiau\" open at 340 px");
            Directory.CreateDirectory(Shots);
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "more-340.png") });
            if (script)
            {
                await page.Locator("main h1").TapAsync();
                await Assertions.Expect(digests).ToBeHiddenAsync();
                await page.Locator("#bar-more-toggle").TapAsync();
            }

            await digests.TapAsync();
            await page.WaitForURLAsync(new Regex("/suvestines$"), new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(page.Locator("#bar-more-toggle")).ToHaveAttributeAsync("aria-current", "true");
        }

        visitor.ConsoleErrors.ShouldBeEmpty();
    }

    /// <summary>Design 8.21: one's organisations are told apart by their whole names; the menu never scrolls sideways.</summary>
    [E2EFact]
    public async Task Long_names_of_organisations_wrap_in_the_account_menu()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 900);
        var page = member.Page;
        await PasskeyTests.RegisterAsync(page, "Meniu Narė");
        foreach (var width in new[] { 864, 1280 })
        {
            await page.SetViewportSizeAsync(width, 900);
            await page.GotoAsync(E2ESteps.Base + "/metodika");

            // As AccountMenu.razor writes them: two names of 120 characters that differ only at their ends.
            var problem = await page.EvaluateAsync<string?>(
                """
                () => {
                  const menu = document.querySelector('#account-menu');
                  menu.open = true;
                  const after = menu.querySelector('a[href="/paskyra/organizacijos"]').closest('li');
                  const start = 'Lietuvos savivaldybių viešųjų paslaugų naudotojų ir bendruomenių asociacijų sąjungos ';
                  for (const end of ['Kauno skyrius', 'Alytaus skyrius']) {
                    const item = document.createElement('li');
                    item.className = 'account__sub';
                    const link = item.appendChild(document.createElement('a'));
                    link.href = '/o/' + end.length;
                    link.dataset.ownOrganisation = '';
                    link.textContent = (start + 'x'.repeat(120)).slice(0, 119 - end.length) + ' ' + end;
                    after.after(item);
                  }
                  const panel = menu.querySelector('.account__panel');
                  if (panel.scrollWidth > panel.clientWidth) return 'the menu scrolls sideways';
                  const right = panel.getBoundingClientRect().right;
                  for (const link of panel.querySelectorAll('[data-own-organisation]')) {
                    const range = document.createRange();
                    range.selectNodeContents(link);
                    if (range.getBoundingClientRect().right > right) return 'a name is cut';
                    link.focus();
                    if (document.activeElement !== link || !menu.open) return 'a link cannot be reached';
                  }
                  return null;
                }
                """);
            problem.ShouldBeNull($"at {width} px");
        }
    }

    [E2EFact]
    public async Task For_a_member_the_menu_and_the_phones_bar_fit_in_both_themes()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 1280, 900);
        await PasskeyTests.RegisterAsync(member.Page, "Meniu Narė");
        await ShootMenuAsync(member.Page, "member");
        await Assertions.Expect(member.Page.Locator("#account-toggle")).ToHaveTextAsync("Paskyra: Meniu Narė");
        member.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task The_bar_leads_to_its_sections_and_the_views_of_projektai_to_each_other()
    {
        await using var visitor = await PasskeyBrowser.StartAsync("native", 390, 844);
        var page = visitor.Page;
        await page.GotoAsync(E2ESteps.Base + "/metodika");
        foreach (var (slug, path, name) in new[] { ("votes", "/seimas/balsavimai", "Balsavimai"), ("mps", "/seimo-nariai", "Seimo nariai"), ("projects", "/darbotvarke", "Projektai") })
        {
            await page.Locator("#bar-" + slug).ClickAsync();
            await page.WaitForURLAsync(new Regex(Regex.Escape(path) + "$"), new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync(name);
            await Assertions.Expect(page.Locator("#bar-" + slug)).ToHaveAttributeAsync("aria-current", "page");
        }

        foreach (var (id, path) in new[] { ("tab-active", "/projektai"), ("tab-proposals", "/projektai/pasiulymai"), ("tab-closed", "/projektai/uzdaryti"), ("view-agenda", "/darbotvarke") })
        {
            await page.Locator("#" + id).ClickAsync();
            await page.WaitForURLAsync(new Regex(Regex.Escape(path) + "$"), new() { Timeout = E2ESteps.Slow });
            await Assertions.Expect(page.Locator("#" + id)).ToHaveAttributeAsync("aria-current", "page");
        }

        visitor.ConsoleErrors.ShouldBeEmpty();
    }

    [E2EFact]
    public async Task The_account_item_opens_whole_and_opens_and_closes_with_the_keyboard()
    {
        await using var member = await PasskeyBrowser.StartAsync("native", 390, 844);
        var page = member.Page;
        const string Name = "Klaviatūros Narė";
        await PasskeyTests.RegisterAsync(page, Name);
        await page.GotoAsync(E2ESteps.Base + "/projektai");

        // The page as served has the person's own name: on the button, and in a narrow window as the panel's first line.
        var served = await E2ESteps.ApiAsync(page, "GET", "/projektai");
        served.Status.ShouldBe(200);
        System.Net.WebUtility.HtmlDecode(served.Body).ShouldContain($"data-account-name>{Name}<");
        served.Body.ShouldContain("id=\"account-menu\"");

        var item = page.Locator("#account-menu");
        var toggle = page.Locator("#account-toggle");
        await Assertions.Expect(item).Not.ToHaveAttributeAsync("open", "");

        // Keyboard: focus the toggle, Enter opens; Tab moves through the links.
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(item).ToHaveAttributeAsync("open", "");
        await Assertions.Expect(page.Locator("#account-name")).ToHaveTextAsync(Name);
        await Assertions.Expect(item.Locator("a:visible")).ToHaveTextAsync(["Profilis", "Pranešimai", "Organizacijos", "Saugumas ir duomenys"]);
        Directory.CreateDirectory(Shots);
        await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "account-open-390.png") });
        foreach (var link in new[] { "#nav-profile", "#nav-notices", "#nav-organisations", "#nav-security", "#nav-sign-out button" })
        {
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator(link)).ToBeFocusedAsync();
        }

        // Escape closes and gives the focus back to "Paskyra".
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(item).Not.ToHaveAttributeAsync("open", "");
        await Assertions.Expect(toggle).ToBeFocusedAsync();

        // Space opens it again; leaving it with Tab closes it.
        await page.Keyboard.PressAsync(" ");
        await Assertions.Expect(item).ToHaveAttributeAsync("open", "");
        for (var i = 0; i < 7; i++)
        {
            await page.Keyboard.PressAsync("Tab");
        }

        await Assertions.Expect(item).Not.ToHaveAttributeAsync("open", "");

        // A press outside closes it.
        await toggle.ClickAsync();
        await Assertions.Expect(item).ToHaveAttributeAsync("open", "");
        await page.Mouse.ClickAsync(8, 600);
        await Assertions.Expect(item).Not.ToHaveAttributeAsync("open", "");

        // "Profilis" leads to the account page and the item closes; nothing about it is stored.
        await toggle.ClickAsync();
        await page.Locator("#nav-profile").ClickAsync();
        await page.WaitForURLAsync(new Regex("/paskyra$"), new() { Timeout = E2ESteps.Slow });

        // Design 8.21 (owner, 2026-11-16): the account is four screens; the tabs lead from one to another and mark the
        // screen they stand on; on a phone they are one row, each by its first word (owner, 2026-12-31).
        await Assertions.Expect(item).Not.ToHaveAttributeAsync("open", "");
        var notices = page.Locator("#account-parts").GetByRole(AriaRole.Link, new() { Name = "Pranešimai", Exact = true });
        await Assertions.Expect(notices).ToBeVisibleAsync(new() { Timeout = E2ESteps.Slow });
        await notices.ClickAsync();
        await page.WaitForURLAsync(new Regex("/paskyra/pranesimai$"), new() { Timeout = E2ESteps.Slow });
        await Assertions.Expect(page.Locator("#account-notices-title")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#part-notices")).ToHaveAttributeAsync("aria-current", "page");
        await Assertions.Expect(page.Locator("#account-parts")).ToBeVisibleAsync();
        member.ConsoleErrors.ShouldBeEmpty();
    }
}
