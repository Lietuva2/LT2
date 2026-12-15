using System.Net;
using System.Net.Http.Json;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 7.3 (owner, 2026-12-15) over HTTP: an MP's profile lists the bills the MP made proposals to, one row per bill, the
/// latest first, five at first and more on request, without a total of proposals. Each test invents seven bills with
/// proposals by Indrė Eglaitė (two of them on the first bill, one withdrawn, one made with Laima Uosytė).
/// </summary>
public sealed class MpProposalsTests(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    private const long Eglaite = 99000010;
    private const long Uosyte = 99000006;
    private const long Gluosnis = 99000009;

    public async ValueTask InitializeAsync()
    {
        await Database.DeleteBillsAsync("XVP-985%");
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title)
            SELECT gen_random_uuid(), 'XVP-985' || n, 'Bandomoji pataisa ' || n FROM generate_series(1, 7) AS n;
            INSERT INTO parliament.bill_proposal (id, bill_id, revision, registered_on, url, withdrawn, institution)
            SELECT ('00000000-0000-4000-8000-0000000097' || lpad(n::text, 2, '0'))::uuid,
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-985' || least(n, 7)),
                   'XVP-985' || least(n, 7), date '2026-10-01' + CASE WHEN n = 8 THEN 30 ELSE n END,
                   'https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/mp-pavyzdys' || n, n = 1, NULL
            FROM generate_series(1, 8) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id)
            SELECT ('00000000-0000-4000-8000-0000000097' || lpad(n::text, 2, '0'))::uuid, 1, 'Indrė Eglaitė',
                   (SELECT id FROM parliament.person WHERE seimas_person_id = @eglaite)
            FROM generate_series(1, 8) AS n;
            INSERT INTO parliament.bill_proposal_author (proposal_id, position, name, person_id)
            VALUES ('00000000-0000-4000-8000-000000009708', 2, 'Laima Uosytė', (SELECT id FROM parliament.person WHERE seimas_person_id = @uosyte));
            """,
            ("eglaite", Eglaite), ("uosyte", Uosyte));
    }

    public async ValueTask DisposeAsync() => await Database.DeleteBillsAsync("XVP-985%");

    private async Task<string> SlugAsync(long seimasPersonId) =>
        (await Database.ScalarAsync<string>($"SELECT slug FROM parliament.person WHERE seimas_person_id = {seimasPersonId}"))!;

    private async Task<MpProposalsResponse> ProposalsAsync(long seimasPersonId, int? limit = null)
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.MpProposalsBySlug(await SlugAsync(seimasPersonId), limit));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<MpProposalsResponse>())!;
    }

    [Fact]
    public async Task One_row_per_bill_the_latest_first()
    {
        var page = await ProposalsAsync(Eglaite);

        page.Total.ShouldBe(7, "bills, not proposals");
        page.Items.Select(r => r.Bill.Number).ShouldBe(["XVP-9857", "XVP-9856", "XVP-9855", "XVP-9854", "XVP-9853"]);
        var first = page.Items[0];
        first.LatestOn.ShouldBe(new DateOnly(2026, 10, 31));
        first.Count.ShouldBe(2);
        first.Joint.ShouldBe(1);
        first.Withdrawn.ShouldBe(0);
        first.Bill.Title.ShouldBe("Bandomoji pataisa 7");
        (await ProposalsAsync(Eglaite, 10)).Items[^1].ShouldSatisfyAllConditions(
            r => r.Bill.Number.ShouldBe("XVP-9851"),
            r => r.Withdrawn.ShouldBe(1));
        (await ProposalsAsync(Uosyte)).Items.Select(r => r.Bill.Number).ShouldBe(["XVP-9857"]);
    }

    [Fact]
    public async Task An_mp_without_proposals_has_none_and_an_unknown_mp_is_not_found()
    {
        (await ProposalsAsync(Gluosnis)).ShouldSatisfyAllConditions(p => p.Total.ShouldBe(0), p => p.Items.ShouldBeEmpty());

        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(ParliamentRoutes.MpProposalsBySlug("nera-tokio-nario"));
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_profile_lists_the_bills_without_a_total()
    {
        using var browser = NewBrowser();
        var page = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/p/" + await SlugAsync(Eglaite)));

        page.ShouldContain("id=\"proposals\"");
        page.ShouldContain("Pasiūlymai projektams");
        page.ShouldContain("href=\"/seimas/XVP-9857#proposals\"");
        page.ShouldContain("Pasiūlymų: 2");
        page.ShouldContain("kartu su kitais");
        page.ShouldContain("id=\"proposals-more\"");
        page.ShouldNotContain("XVP-9851#proposals", Case.Sensitive, "the sixth and seventh bills wait for \"Rodyti daugiau\"");

        var all = WebUtility.HtmlDecode(await browser.Client.GetStringAsync("/p/" + await SlugAsync(Eglaite) + "?pasiulymai=10"));
        all.ShouldContain("XVP-9851#proposals");
        all.ShouldContain("atsiimta: 1");
        all.ShouldNotContain("id=\"proposals-more\"");

        (await browser.Client.GetStringAsync("/p/" + await SlugAsync(Gluosnis))).ShouldNotContain("id=\"proposals\"");
    }
}
