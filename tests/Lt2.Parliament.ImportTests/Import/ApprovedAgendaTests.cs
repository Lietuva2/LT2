using Lt2.Parliament.ImportTests.StandIn;
using Lt2.SeimasStandIn;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>
/// Design 8.4, "The approved agenda" (owner, 2026-11-29): the open data lists a sitting's agenda items once the Seimas has
/// approved it. From then on the day's planned bills are the approved ones: the draft entered for the day gives way, a
/// moderator's date stays, and other days are not touched.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed class ApprovedAgendaTests(ImportDatabase database) : IAsyncLifetime
{
    // The stand-in's sitting 99001101 is on 2026-09-15 from 10:00 Vilnius time; 09:00 UTC is 12:00 there, during it.
    private static readonly DateTimeOffset SittingDay = new(2026, 9, 15, 9, 0, 0, TimeSpan.Zero);

    private const string Agenda = "p2b.ad_sp_darbotvarke?posedzio_id=99001101";

    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<List<string>> Planned(string number, string day, string? stage, string source) => database.RowsAsync($"""
        INSERT INTO parliament.planned_item (id, bill_number, planned_date, stage, source_url, source, first_seen, last_seen)
        VALUES (gen_random_uuid(), '{number}', DATE '{day}', {(stage is null ? "NULL" : $"'{stage}'")},
                'https://e-seimas.lrs.lt/pavyzdys', '{source}', TIMESTAMPTZ '2026-09-05 08:00Z', TIMESTAMPTZ '2026-09-05 08:00Z')
        """);

    private Task<List<string>> InForceAsync() => database.RowsAsync("""
        SELECT bill_number, planned_date, coalesce(stage, '∅'), source FROM parliament.planned_item
        WHERE gone_at IS NULL ORDER BY planned_date, bill_number, source
        """);

    private async Task EnterDraftAsync()
    {
        await Planned("XVP-0618", "2026-09-15", "presentation", "entry");
        await Planned("XVP-0412", "2026-09-15", "consideration", "entry");
        await Planned("XVP-0700", "2026-09-15", "presentation", "moderator");
        await Planned("XVP-0412", "2026-09-17", "adoption", "entry");
    }

    [Fact]
    public async Task On_the_sitting_day_the_approved_agenda_replaces_the_draft_and_a_moderators_date_stays()
    {
        await EnterDraftAsync();
        await using var import = new ImportHarness(database);
        import.Clock.Now = SittingDay;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        // XVP-0618 is on the approved agenda at consideration; XVP-0412 is not, so it leaves the day and keeps its later one.
        (await InForceAsync()).ShouldBe(
        [
            "XVP-0618 | 09/15/2026 | consideration | approved",
            "XVP-0700 | 09/15/2026 | presentation | moderator",
            "XVP-0412 | 09/17/2026 | adoption | entry",
        ]);
        var planned = await import.PlannedAsync(new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 30));
        planned.Select(p => (p.BillNumber, p.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), p.Approved, p.SetByModerator, p.SourceUrl)).ShouldBe(
        [
            ("XVP-0618", "2026-09-15", true, false, (string?)null),
            ("XVP-0700", "2026-09-15", false, true, "https://e-seimas.lrs.lt/pavyzdys"),
            ("XVP-0412", "2026-09-17", false, false, "https://e-seimas.lrs.lt/pavyzdys"),
        ]);
    }

    [Fact]
    public async Task A_changed_approved_agenda_takes_off_what_it_no_longer_lists_and_adds_what_it_does()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = SittingDay;
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        responses.Replace(Agenda, """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15">
                <DarbotvarkėsKlausimas numeris="3" pavadinimas="Gyventojų pajamų mokesčio įstatymo pataisa (Nr. XVP-0412)" laikas_nuo="11:00">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010103" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                  <KlausimoStadija darbotvarkės_klausimo_id="99010104" pavadinimas="Svarstymas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await InForceAsync()).ShouldBe(["XVP-0412 | 09/15/2026 | consideration | approved"]);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE bill_number = 'XVP-0618' AND gone_at IS NOT NULL")).ShouldBe(1);
    }

    [Fact]
    public async Task An_approved_agenda_without_a_bill_changes_nothing()
    {
        await EnterDraftAsync();
        var responses = StandInFixture.Responses();
        responses.Replace(Agenda, """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15">
                <DarbotvarkėsKlausimas numeris="1" pavadinimas="Dėl posėdžio darbotvarkės" laikas_nuo="10:00">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010101" pavadinimas="" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101", StandInResponses.EmptyDocument);
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = SittingDay;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE source = 'approved'")).ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE gone_at IS NOT NULL")).ShouldBe(0);
    }

    [Fact]
    public async Task A_past_sittings_agenda_changes_no_planned_date()
    {
        await EnterDraftAsync();
        await using var import = new ImportHarness(database);

        (await import.RunAsync()).Status.ShouldBe("succeeded"); // the harness's clock is in November, after the sitting

        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE source = 'approved'")).ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE gone_at IS NOT NULL")).ShouldBe(0);
    }
}
