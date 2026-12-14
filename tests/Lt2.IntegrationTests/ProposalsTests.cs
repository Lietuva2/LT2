using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.2, 8.12.1 (owner, 2026-12-14) over HTTP: a bill's proposals from data.gov.lt, newest first, five at first and
/// more on request, with MPs linked, an institution named and a withdrawn one marked. Each test invents a bill with seven
/// proposals and one with none.
/// </summary>
public sealed class ProposalsTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const string Bill = "XVP-9861";
    private const string Bare = "XVP-9862";

    public async ValueTask InitializeAsync()
    {
        await Database.DeleteBillsAsync("XVP-986%");
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), @bill, 'Bandomoji pataisa su pasiūlymais'), (gen_random_uuid(), @bare, 'Bandomoji pataisa be pasiūlymų');
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-0000000098' || lpad(n::text, 2, '0'))::uuid, (SELECT id FROM parliament.bill WHERE number = @bill),
                   CASE WHEN n = 7 THEN @bill || '(2)' ELSE @bill END, date '2026-09-01' + n,
                   'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pavyzdys' || n, n = 6, CASE WHEN n = 5 THEN 'Pavyzdinė asociacija' END
            FROM generate_series(1, 7) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id)
            VALUES ('00000000-0000-4000-8000-000000009807', 1, 'Jonas Petraitis', (SELECT id FROM parliament.person WHERE seimas_person_id = 99000001)),
                   ('00000000-0000-4000-8000-000000009807', 2, 'Ona Jonaitienė', (SELECT id FROM parliament.person WHERE seimas_person_id = 99000005)),
                   ('00000000-0000-4000-8000-000000009807', 3, 'Petras Pavyzdys', NULL),
                   ('00000000-0000-4000-8000-000000009807', 4, 'Eglė Beržinytė', (SELECT id FROM parliament.person WHERE seimas_person_id = 99000003)),
                   ('00000000-0000-4000-8000-000000009807', 5, 'Marius Ąžuolaitis', (SELECT id FROM parliament.person WHERE seimas_person_id = 99000002)),
                   ('00000000-0000-4000-8000-000000009806', 1, 'Petras Pavyzdys', NULL);
            """,
            ("bill", Bill), ("bare", Bare));
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync() => await Database.DeleteBillsAsync("XVP-986%");

    private async Task<BillProposalsResponse> ProposalsAsync(string number, int? limit = null)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.BillProposalsByNumber(number, limit));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<BillProposalsResponse>())!;
    }

    [Fact]
    public async Task The_five_newest_come_first_with_their_authors_in_order()
    {
        var page = await ProposalsAsync(Bill);

        page.Total.ShouldBe(7);
        page.Items.Select(p => p.RegisteredOn).ShouldBe(
            [new DateOnly(2026, 9, 8), new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 6), new DateOnly(2026, 9, 5), new DateOnly(2026, 9, 4)]);
        var group = page.Items[0];
        group.Revision.ShouldBe(Bill + "(2)");
        group.Authors.Select(a => a.Name).ShouldBe(["Jonas Petraitis", "Ona Jonaitienė", "Petras Pavyzdys", "Eglė Beržinytė", "Marius Ąžuolaitis"]);
        group.Authors[0].Mp.ShouldNotBeNull();
        group.Authors[2].Mp.ShouldBeNull("an author who is no MP is named, not linked");
        page.Items[1].Withdrawn.ShouldBeTrue();
        page.Items[2].Institution.ShouldBe("Pavyzdinė asociacija");
        page.Items[2].Authors.ShouldBeEmpty();
    }

    [Fact]
    public async Task More_are_shown_on_request_and_a_bill_without_any_has_none()
    {
        (await ProposalsAsync(Bill, 6)).Items.Count.ShouldBe(6);
        (await ProposalsAsync(Bill, 100)).Items.Count.ShouldBe(7);
        (await ProposalsAsync(Bill, 0)).Items.Count.ShouldBe(ProposalLimits.First);
        var bare = await ProposalsAsync(Bare);
        bare.Total.ShouldBe(0);
        bare.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unknown_bill_is_not_found()
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.BillProposalsByNumber("XVP-9869", null));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_bills_page_lists_the_proposals_under_its_stages()
    {
        using var browser = NewBrowser();
        var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/" + Bill));

        page.ShouldContain("id=\"proposals\"");
        page.ShouldContain("Pasiūlymai projektui (7):");
        page.ShouldContain("ir dar 2");
        page.ShouldContain("atsiimtas");
        page.ShouldContain("Pavyzdinė asociacija");
        page.ShouldContain("href=\"https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/pavyzdys7\"");
        page.ShouldContain("id=\"proposals-more\"");
        page.ShouldContain("pasiulymai=");
        page.ShouldNotContain("pavyzdys2\"", Case.Sensitive, "the sixth and seventh newest wait for \"Rodyti daugiau\"");

        var all = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/seimas/" + Bill + "?pasiulymai=10"));
        all.ShouldContain("pavyzdys1\"");
        all.ShouldNotContain("id=\"proposals-more\"");

        (await browser.Client.GetStringAsync("/seimas/" + Bare)).ShouldNotContain("id=\"proposals\"");
    }
}
