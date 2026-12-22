using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.2, 8.12.1 (owner, 2026-12-16) over HTTP: a bill adopted by the Seimas shows the act the Register of Legal Acts
/// lists for it, matched by the adoption day and the title. Each test invents, in a sitting of the seed, one vote on a group
/// of three bills at the adoption stage: one with a title of its own, two with the same title; a fourth bill with no such
/// vote; and the day's acts, one for the first bill's title and one for the two others' title.
/// </summary>
public sealed class LegalActsTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const long Vote = 99404001;

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), 'XVP-9881', 'Pavyzdinio įstatymo Nr. I-9881 3 straipsnio pakeitimo įstatymo projektas'),
                (gen_random_uuid(), 'XVP-9882', 'Seimo nutarimo „Dėl bandomosios komisijos sudarymo“ projektas'),
                (gen_random_uuid(), 'XVP-9883', 'Seimo nutarimo „Dėl bandomosios komisijos sudarymo“ projektas'),
                (gen_random_uuid(), 'XVP-9884', 'Pavyzdinio įstatymo Nr. I-9881 3 straipsnio pakeitimo įstatymo projektas');
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT 99404101, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-9881'), NULL, 'Klausimų grupė', 'Priėmimas', NULL, true;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats)
            VALUES (@vote, 99404101, (SELECT id FROM parliament.bill WHERE number = 'XVP-9881'), timestamptz '2026-09-17 09:41:00+00',
                    'Pritarta – dėl šio įstatymo priėmimo', NULL, 'StageResult', 'Adoption', true, false, NULL, NULL, NULL, NULL, 141);
            INSERT INTO parliament.vote_bill (vote_id, bill_id)
            SELECT @vote, id FROM parliament.bill WHERE number IN ('XVP-9881', 'XVP-9882', 'XVP-9883');
            INSERT INTO parliament.legal_act (id, number, kind, title, adopted_on, published_on, tar_code, in_force_on, in_force_note, repealed_on, url) VALUES
                ('lt2test9881', 'XV-9881', 'Įstatymas', 'Lietuvos Respublikos pavyzdinio įstatymo Nr. I-9881 3 straipsnio pakeitimo įstatymas',
                 date '2026-09-17', date '2026-09-24', '2026-99881', date '2099-01-01', 'Įstatymo 2 straipsnis įsigalioja 2026-09-25.', NULL,
                 'https://e-tar.lt/portal/lt/legalAct/lt2test9881'),
                ('lt2test9882', 'XV-9882', 'Nutarimas', 'Dėl bandomosios komisijos sudarymo',
                 date '2026-09-17', date '2026-09-17', '2026-99882', date '2026-09-18', NULL, NULL, 'https://e-tar.lt/portal/lt/legalAct/lt2test9882');
            """,
            ("vote", Vote));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await RemoveAsync();

    private async Task RemoveAsync()
    {
        await Database.ExecuteAsync("DELETE FROM parliament.legal_act WHERE id LIKE 'lt2test%'");
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id = 99404001");
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_item WHERE id = 99404101");
        await Database.DeleteBillsAsync("XVP-988%");
    }

    private async Task<BillResponse> BillAsync(string number)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.BillByNumber(number));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<BillResponse>())!;
    }

    [Fact]
    public async Task An_adopted_bill_carries_the_act_of_its_adoption_day_with_the_same_title()
    {
        var act = (await BillAsync("XVP-9881")).Act.ShouldNotBeNull();

        act.ShouldBe(new BillActResponse(
            "Įstatymas", "XV-9881", "Lietuvos Respublikos pavyzdinio įstatymo Nr. I-9881 3 straipsnio pakeitimo įstatymas", new DateOnly(2026, 9, 17),
            new DateOnly(2026, 9, 24), new DateOnly(2099, 1, 1), "Įstatymo 2 straipsnis įsigalioja 2026-09-25.", null, "2026-99881",
            "https://e-tar.lt/portal/lt/legalAct/lt2test9881"));
    }

    [Fact]
    public async Task Two_bills_of_the_day_with_the_same_title_and_a_bill_not_adopted_carry_none()
    {
        (await BillAsync("XVP-9882")).Act.ShouldBeNull();
        (await BillAsync("XVP-9883")).Act.ShouldBeNull();
        (await BillAsync("XVP-9884")).Act.ShouldBeNull("the same title, but no adoption-stage result");
    }

    [Fact]
    public async Task The_act_e_seimas_names_is_the_bills_whatever_the_titles_and_one_not_in_the_register_leaves_none()
    {
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill_outcome (bill_id, outcome, decided_on, act_number, attempts)
            SELECT id, 'adopted', date '2026-09-17', CASE number WHEN 'XVP-9882' THEN 'XV-9882' ELSE 'XV-9899' END, 0
            FROM parliament.bill WHERE number IN ('XVP-9881', 'XVP-9882')
            """);

        (await BillAsync("XVP-9882")).Act.ShouldNotBeNull().Number.ShouldBe("XV-9882", "two bills of the day share its title");
        (await BillAsync("XVP-9881")).Act.ShouldBeNull("the title matches XV-9881, but e-seimas names another act");
    }

    [Fact]
    public async Task The_bills_page_shows_the_act_under_its_stages()
    {
        using var browser = NewBrowser();
        var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/XVP-9881"));

        page.ShouldContain("id=\"act\"");
        page.ShouldContain("id=\"stage-in-force\"");
        page.ShouldContain("Įsigaliojimas");
        page.ShouldContain("Įstatymas Nr. XV-9881");
        page.ShouldContain("href=\"https://e-tar.lt/portal/lt/legalAct/lt2test9881\"");
        page.ShouldContain("Paskelbta TAR 2026 m. rugsėjo 24 d.");
        page.ShouldContain("Įsigalioja 2099 m. sausio 1 d.");
        page.ShouldContain("Kitos įsigaliojimo datos");
        page.ShouldContain("Įstatymo 2 straipsnis įsigalioja 2026-09-25.");

        (await browser.Client.GetStringAsync("/seimas/XVP-9882")).ShouldNotContain("id=\"act\"");
    }
}
