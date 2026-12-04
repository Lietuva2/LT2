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

    // ---- 2026-12-01 as seen live (owner, 2026-12-01): the open data lists the day's sittings before they start, without a
    // start time, and their agendas already hold the proposed items, with the planned time on the agenda's sitting.

    private const string Sittings = "p2b.ad_seimo_posedziai?sesijos_id=99000102";

    // 10:00 Vilnius is 08:00 UTC in December.
    private static readonly DateTimeOffset BeforeTheDay = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MorningBeforeStart = new(2026, 12, 1, 7, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset MorningStarted = new(2026, 12, 1, 8, 20, 0, TimeSpan.Zero);

    /// <summary>The autumn session's sittings: the stand-in's September one, then 1 December's morning (242, started when
    /// <paramref name="morningStarted"/>) and evening (243, not started), and the next ones (244 to 247, not started).</summary>
    private static string SessionSittings(bool morningStarted) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <SeimoInformacija>
          <SeimoSesija sesijos_id="99000102" pavadinimas="Rudens sesija" data_nuo="2026-09-10" data_iki="">
            <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15"/>
            <SeimoPosėdis posėdžio_id="99001150" numeris="242" tipas="Rytinis" pradžia="{(morningStarted ? "2026-12-01 10:00" : "")}" pabaiga=""/>
            <SeimoPosėdis posėdžio_id="99001151" numeris="243" tipas="Vakarinis" pradžia="" pabaiga=""/>
            <SeimoPosėdis posėdžio_id="99001152" numeris="244" tipas="Rytinis" pradžia="" pabaiga=""/>
            <SeimoPosėdis posėdžio_id="99001153" numeris="245" tipas="Vakarinis" pradžia="" pabaiga=""/>
            <SeimoPosėdis posėdžio_id="99001154" numeris="246" tipas="Rytinis" pradžia="" pabaiga=""/>
            <SeimoPosėdis posėdžio_id="99001155" numeris="247" tipas="Vakarinis" pradžia="" pabaiga=""/>
          </SeimoSesija>
        </SeimoInformacija>
        """;

    private static string ProposedAgenda(long sitting, string number, string from, string to, params (long Id, string Bill, string Stage)[] items) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <SeimoInformacija>
          <SeimoPosėdis posėdžio_id="{sitting}" numeris="{number}" laikas_nuo="{from}" laikas_iki="{to}">
            <DarbotvarkėsKlausimas numeris="1" pavadinimas="Dienos darbotvarkės tvirtinimas" laikas_nuo="10:00">
              <KlausimoStadija darbotvarkės_klausimo_id="{sitting * 10}" pavadinimas="" dokumento_nuoroda=""/>
            </DarbotvarkėsKlausimas>
            {string.Concat(items.Select((i, n) => $"""
            <DarbotvarkėsKlausimas numeris="{n + 2}" pavadinimas="Įstatymo pataisa (Nr. {i.Bill})" laikas_nuo="10:10">
              <KlausimoStadija darbotvarkės_klausimo_id="{i.Id}" pavadinimas="{i.Stage}" dokumento_nuoroda=""/>
            </DarbotvarkėsKlausimas>
            """))}
          </SeimoPosėdis>
        </SeimoInformacija>
        """;

    private static string Morning() => ProposedAgenda(99001150, "242", "2026-12-01 10:00", "2026-12-01 13:00", (99015001, "XVP-0412", "Pateikimas"));

    private static string Evening(params (long Id, string Bill, string Stage)[] items) => ProposedAgenda(99001151, "243", "2026-12-01 14:00", "2026-12-01 18:00", items);

    private static StandInResponses FirstOfDecember(bool morningStarted)
    {
        var responses = StandInFixture.Responses();
        responses.Replace(Sittings, SessionSittings(morningStarted));
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001150", Morning());
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001151", Evening((99015101, "XVP-0618", "Svarstymas"), (99015102, "XVP-0700", "Pateikimas")));
        return responses;
    }

    private async Task EnterFirstOfDecemberAsync()
    {
        await Planned("XVP-0412", "2026-12-01", "presentation", "entry");
        await Planned("XVP-0618", "2026-12-01", "consideration", "entry");
        await Planned("XVP-0801", "2026-12-01", "presentation", "entry");
    }

    [Fact]
    public async Task Once_the_morning_sitting_started_the_day_holds_the_bills_of_the_evening_sitting_that_has_not_started_too()
    {
        await EnterFirstOfDecemberAsync();
        await using var import = new ImportHarness(database, FirstOfDecember(morningStarted: true));
        import.Clock.Now = MorningStarted;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        // The evening's XVP-0618 and XVP-0700 keep the day; only XVP-0801, on neither sitting's agenda, leaves it.
        (await InForceAsync()).ShouldBe(
        [
            "XVP-0412 | 12/01/2026 | presentation | approved",
            "XVP-0618 | 12/01/2026 | consideration | approved",
            "XVP-0700 | 12/01/2026 | presentation | approved",
        ]);
        (await database.RowsAsync("""
            SELECT id, coalesce(to_char(starts_at AT TIME ZONE 'Europe/Vilnius', 'YYYY-MM-DD HH24:MI'), '∅'),
                   coalesce(to_char(planned_starts_at AT TIME ZONE 'Europe/Vilnius', 'YYYY-MM-DD HH24:MI'), '∅')
            FROM parliament.sitting WHERE id >= 99001150 ORDER BY id
            """)).ShouldBe(
        [
            "99001150 | 2026-12-01 10:00 | 2026-12-01 10:00",
            "99001151 | ∅ | 2026-12-01 14:00",
            "99001152 | ∅ | ∅",
            "99001153 | ∅ | ∅",
            "99001154 | ∅ | ∅",
            "99001155 | ∅ | ∅",
        ]);
    }

    /// <summary>
    /// Design 8.11.1, "The order within a day" (owner, 2026-12-01): each approved bill keeps its place in the day's agenda, the
    /// morning sitting's items before the evening's, each sitting in its agenda's own order (not the bills' numbers); an
    /// agenda read again in another order moves the places.
    /// </summary>
    [Fact]
    public async Task An_approved_bill_keeps_its_place_in_the_days_agenda_the_morning_before_the_evening_and_follows_a_new_order()
    {
        var responses = FirstOfDecember(morningStarted: true);
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001151", Evening((99015102, "XVP-0700", "Pateikimas"), (99015101, "XVP-0618", "Svarstymas")));
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = MorningStarted;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.RowsAsync(
            "SELECT bill_number, position FROM parliament.planned_item WHERE gone_at IS NULL AND source = 'approved' ORDER BY position"))
            .ShouldBe(["XVP-0412 | 1", "XVP-0700 | 2", "XVP-0618 | 3"]);

        // The evening's agenda read again in another order (owner, 2026-12-04): the places follow it.
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001151", Evening((99015101, "XVP-0618", "Svarstymas"), (99015102, "XVP-0700", "Pateikimas")));
        import.Clock.Now = MorningStarted.AddMinutes(15);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.RowsAsync(
            "SELECT bill_number, position FROM parliament.planned_item WHERE gone_at IS NULL AND source = 'approved' ORDER BY position"))
            .ShouldBe(["XVP-0412 | 1", "XVP-0618 | 2", "XVP-0700 | 3"]);
    }

    [Fact]
    public async Task What_the_approval_changed_is_against_both_sittings_so_the_evening_bills_are_not_counted_as_left_out()
    {
        await EnterFirstOfDecemberAsync();
        await using var import = new ImportHarness(database, FirstOfDecember(morningStarted: true));
        import.Clock.Now = MorningStarted;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        var changes = (await import.ApprovedChangesAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1))).ShouldHaveSingleItem();
        changes.Added.ShouldBe(["XVP-0700"]);
        changes.Dropped.ShouldBe(["XVP-0801"]);
    }

    [Fact]
    public async Task Before_the_days_first_sitting_starts_the_proposed_agendas_date_the_sittings_and_the_entered_draft_stands()
    {
        await EnterFirstOfDecemberAsync();
        await using var import = new ImportHarness(database, FirstOfDecember(morningStarted: false));
        import.Clock.Now = MorningBeforeStart;

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE source = 'approved'")).ShouldBe(0);
        (await InForceAsync()).ShouldBe(
        [
            "XVP-0412 | 12/01/2026 | presentation | entry",
            "XVP-0618 | 12/01/2026 | consideration | entry",
            "XVP-0801 | 12/01/2026 | presentation | entry",
        ]);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.sitting WHERE planned_starts_at IS NOT NULL AND starts_at IS NULL")).ShouldBe(2);
    }

    [Fact]
    public async Task A_sitting_that_has_not_started_holds_no_vote_and_its_bills_were_not_discussed()
    {
        await using var import = new ImportHarness(database, FirstOfDecember(morningStarted: true));
        import.Clock.Now = MorningStarted;
        import.TakeRequests();

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        var asked = import.TakeRequests();
        asked.ShouldContain("/sip/p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001150", "the morning has started: its proceedings are read");
        asked.ShouldNotContain("/sip/p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001151", "nothing has happened in the evening sitting yet");
        (await import.BillsDiscussedAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1))).ShouldBe(["XVP-0412"]);
        (await database.ScalarAsync<long>("""
            SELECT count(*) FROM parliament.vote v JOIN parliament.agenda_item i ON i.id = v.agenda_item_id WHERE i.sitting_id = 99001151
            """)).ShouldBe(0);
    }

    [Fact]
    public async Task Only_the_next_sittings_agendas_are_read_every_run_and_never_their_proceedings()
    {
        await using var import = new ImportHarness(database, FirstOfDecember(morningStarted: false));
        import.Clock.Now = BeforeTheDay;
        import.TakeRequests();

        (await import.RunAsync(ImportParts.Sittings)).Status.ShouldBe("succeeded");

        // Seimas:UpcomingSittings (4): 242 to 245, not 246 or 247, even in a forced run.
        var agendas = import.TakeRequests().Where(r => r.Contains("posedzio_id=990011", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        agendas.ShouldBe(
        [
            "/sip/p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101",
            "/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001101",
            "/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001150",
            "/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001151",
            "/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001152",
            "/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001153",
        ]);

        // A day with a sitting dated by its agenda is a sitting day: the import runs every 15 minutes from midnight.
        import.Clock.Now = new DateTimeOffset(2026, 11, 30, 22, 20, 0, TimeSpan.Zero); // 00:20 on 1 December in Vilnius
        await database.RowsAsync("UPDATE parliament.import_run SET started_at = TIMESTAMPTZ '2026-11-30 22:00Z'");
        (await import.IsDueAsync()).ShouldBeTrue();
    }

    [Fact]
    public async Task The_evening_agenda_changed_before_its_start_takes_off_what_it_no_longer_lists()
    {
        var responses = FirstOfDecember(morningStarted: true);
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = MorningStarted;
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001151", Evening((99015101, "XVP-0618", "Svarstymas"), (99015103, "XVP-0705", "Pateikimas")));
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await InForceAsync()).ShouldBe(
        [
            "XVP-0412 | 12/01/2026 | presentation | approved",
            "XVP-0618 | 12/01/2026 | consideration | approved",
            "XVP-0705 | 12/01/2026 | presentation | approved",
        ]);

        // A later run that reads the evening's agenda unchanged keeps it so: the item it left out stays off the agenda.
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.planned_item WHERE gone_at IS NULL AND bill_number = 'XVP-0700'")).ShouldBe(0);
        (await database.ScalarAsync<bool>("SELECT listed FROM parliament.agenda_item WHERE id = 99015102")).ShouldBeFalse();
    }
}
