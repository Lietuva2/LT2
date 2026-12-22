using System.Net;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>
/// The invented bills of design 8.13.3, in a sitting of the seed: XVP-9891 with a consideration-stage result of 2026-09-15 and
/// XVP-9892 adopted, its act (<c>lt2test9892</c>, Nr. XV-9892) published 2026-09-24. Made and removed around each test.
/// </summary>
public abstract class DescriptionCheckData(DatabaseFixture database) : ApiTest(database), IAsyncLifetime
{
    protected const string Considered = "XVP-9891";
    protected const string Adopted = "XVP-9892";

    public async ValueTask InitializeAsync()
    {
        await RemoveAsync();
        await Database.ExecuteAsync(
            """
            INSERT INTO parliament.bill (id, number, title) VALUES
                (gen_random_uuid(), 'XVP-9891', 'Bandomojo įstatymo Nr. I-9891 2 straipsnio pakeitimo įstatymo projektas'),
                (gen_random_uuid(), 'XVP-9892', 'Pavyzdinio įstatymo Nr. I-9892 4 straipsnio pakeitimo įstatymo projektas');
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT 99405101, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-9891'), NULL, 'Svarstymas', 'Svarstymas', NULL, true;
            INSERT INTO parliament.agenda_item (id, sitting_id, bill_id, number, title, stage, position, listed)
            SELECT 99405102, (SELECT a.sitting_id FROM parliament.vote v JOIN parliament.agenda_item a ON a.id = v.agenda_item_id WHERE v.id = 99100101),
                   (SELECT id FROM parliament.bill WHERE number = 'XVP-9892'), NULL, 'Priėmimas', 'Priėmimas', NULL, true;
            INSERT INTO parliament.vote (id, agenda_item_id, bill_id, held_at, wording, type, kind, stage, is_consensus, has_result, "for", against, abstain, voted, seats) VALUES
                (99405001, 99405101, (SELECT id FROM parliament.bill WHERE number = 'XVP-9891'), timestamptz '2026-09-15 09:41:00+00',
                 'Pritarta – dėl pritarimo po svarstymo', NULL, 'StageResult', 'Consideration', true, false, NULL, NULL, NULL, NULL, 141),
                (99405002, 99405102, (SELECT id FROM parliament.bill WHERE number = 'XVP-9892'), timestamptz '2026-09-17 09:41:00+00',
                 'Pritarta – dėl šio įstatymo priėmimo', NULL, 'StageResult', 'Adoption', true, false, NULL, NULL, NULL, NULL, 141);
            INSERT INTO parliament.vote_bill (vote_id, bill_id)
            SELECT 99405001, id FROM parliament.bill WHERE number = 'XVP-9891'
            UNION ALL SELECT 99405002, id FROM parliament.bill WHERE number = 'XVP-9892';
            INSERT INTO parliament.legal_act (id, number, kind, title, adopted_on, published_on, tar_code, in_force_on, in_force_note, repealed_on, url) VALUES
                ('lt2test9892', 'XV-9892', 'Įstatymas', 'Lietuvos Respublikos pavyzdinio įstatymo Nr. I-9892 4 straipsnio pakeitimo įstatymas',
                 date '2026-09-17', date '2026-09-24', '2026-99892', date '2027-01-01', NULL, NULL, 'https://e-tar.lt/portal/lt/legalAct/lt2test9892');
            """);
        await Database.RefreshBillCardsAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await RemoveAsync();
        GC.SuppressFinalize(this);
    }

    private async Task RemoveAsync()
    {
        await Database.FreeBillAsync(Considered);
        await Database.FreeBillAsync(Adopted);
        await Database.ExecuteAsync("DELETE FROM appeals.description_check_attempt");
        await Database.ExecuteAsync("DELETE FROM parliament.legal_act WHERE id = 'lt2test9892'");
        await Database.ExecuteAsync("DELETE FROM parliament.vote WHERE id IN (99405001, 99405002)");
        await Database.ExecuteAsync("DELETE FROM parliament.agenda_item WHERE id IN (99405101, 99405102)");
        await Database.DeleteBillsAsync("XVP-989%");
    }

    protected static async Task DescribeAsync(TestBrowser moderator, string number, string text)
    {
        using var described = await moderator.SendAsync(
            HttpMethod.Put, AppealRoutes.BillDescriptionOf(number), new ModeratorDescriptionRequest { Description = text, Statement = "Bandymas." });
        described.StatusCode.ShouldBe(HttpStatusCode.NoContent, await described.Content.ReadAsStringAsync());
    }

    /// <summary>Puts the description's day before both points, as if it had been written early in September.</summary>
    protected Task MadeEarlyAsync(string number) =>
        Database.ExecuteAsync("UPDATE appeals.bill_record SET description_at = timestamptz '2026-09-01 08:00:00+00' WHERE bill_number = @n", ("n", number));
}
