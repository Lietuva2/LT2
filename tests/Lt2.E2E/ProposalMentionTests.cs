using System.Text.Json;
using Microsoft.Playwright;

namespace Lt2.E2E;

/// <summary>
/// Design 8.33.7 against the running stack: "@" in an argument lists the bill's proposals, and the keys choose one. The keys are
/// pressed and released as a person does: the release of an arrow must not move the choice back to the first proposal. The two
/// proposals are the test's own, put in by SQL and removed in a <c>finally</c>.
/// </summary>
public sealed class ProposalMentionTests : E2ETest
{
    private const string Bill = "XVP-0412";
    private const string Words = "Bandomasis klavišų";

    private readonly Guid[] _proposals = [Guid.NewGuid(), Guid.NewGuid()];

    [E2EFact]
    public async Task The_arrows_choose_a_proposal_after_the_at_sign_and_it_is_the_one_written_and_sent()
    {
        try
        {
            await E2ESteps.SqlAsync(string.Concat(_proposals.Select((id, i) =>
                $"""
                INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
                SELECT '{id}', id, number, date '2026-11-0{i + 1}', 'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/{id:N}', false, 'Pavyzdinė asociacija' FROM parliament.bill WHERE number = '{Bill}';
                INSERT INTO parliament.proposal_description (proposal_id, title, text, source, written_at, first_written_at)
                VALUES ('{id}', '{Words} pasiūlymas {i + 1}', 'Kas keistųsi.', 'ai', now(), now());
                """)));
            await using var author = await PasskeyBrowser.StartAsync("native", 1280, 900);
            var page = author.Page;
            await PasskeyTests.RegisterAsync(page, "Minintis Narys");
            await page.GotoAsync($"{E2ESteps.Base}/seimas/{Bill}");
            await Assertions.Expect(page.Locator("#add-reason")).ToBeEnabledAsync(new() { Timeout = E2ESteps.Slow });
            await page.Locator("#add-reason").ClickAsync();
            await page.Locator("#reason-side .switch__half--against").ClickAsync();
            var text = page.Locator("#reason-text");

            var second = await ChooseAsync("ArrowDown", "Enter");
            await Assertions.Expect(text).ToHaveValueAsync($"Bandymas (E2E): „{second.Title}“");
            await page.Locator($"#reason-proposal-remove-{second.Id}").ClickAsync();
            // Up from the first goes round to the last of the two.
            (await ChooseAsync("ArrowUp", "Tab")).ShouldBe(second);
            await Assertions.Expect(text).ToHaveValueAsync($"Bandymas (E2E): „{second.Title}“");
            await Assertions.Expect(page.Locator("#reason-proposal-chosen li")).ToHaveCountAsync(1);

            var sent = await page.RunAndWaitForRequestAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = "Paskelbti", Exact = true }).ClickAsync(),
                r => r.Method == "POST" && r.Url.EndsWith("/reasons", StringComparison.Ordinal));
            JsonDocument.Parse(sent.PostData!).RootElement.GetProperty("proposalIds").EnumerateArray().Select(p => p.GetGuid()).ShouldBe([second.Id]);

            async Task<(Guid Id, string Title)> ChooseAsync(string arrow, string choose)
            {
                await text.FillAsync("");
                await text.PressSequentiallyAsync($"Bandymas (E2E): @{Words}");
                var options = page.Locator("#reason-proposal-list [role=option]");
                await Assertions.Expect(options).ToHaveCountAsync(2);
                var wanted = await options.Nth(1).GetAttributeAsync("id");
                await Assertions.Expect(text).ToHaveAttributeAsync("aria-activedescendant", (await options.Nth(0).GetAttributeAsync("id"))!);
                await page.Keyboard.DownAsync(arrow);
                await Assertions.Expect(text).ToHaveAttributeAsync("aria-activedescendant", wanted!);
                await page.Keyboard.UpAsync(arrow);
                await page.WaitForTimeoutAsync(300); // what the release would have changed
                await Assertions.Expect(text).ToHaveAttributeAsync("aria-activedescendant", wanted!);
                var title = await options.Nth(1).Locator("span").First.InnerTextAsync();
                await page.Keyboard.PressAsync(choose);
                await Assertions.Expect(options).ToHaveCountAsync(0);
                return (Guid.Parse(wanted!["reason-proposal-option-".Length..]), title);
            }
        }
        finally
        {
            await E2ESteps.SqlAsync($"DELETE FROM parliament.bill_proposal WHERE id IN ('{_proposals[0]}', '{_proposals[1]}')");
        }
    }
}
