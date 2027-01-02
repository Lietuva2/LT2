using Lt2.Parliament.ImportTests.StandIn;
using Lt2.SeimasStandIn;
using Npgsql;

namespace Lt2.Parliament.ImportTests.Import;

[CollectionDefinition(Name)]
public sealed class ImportDatabaseGroup : ICollectionFixture<ImportDatabase>
{
    public const string Name = "import database";
}

/// <summary>
/// Design 7.2 against the stand-in and a real PostgreSQL: the import fills the model, running it again changes nothing,
/// an outage mid-import is resumed, and a changed response updates rows by Seimas identifier.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed class ImportTests(ImportDatabase database) : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<long> CountAsync(string table) => database.ScalarAsync<long>($"SELECT count(*) FROM parliament.{table}");

    /// <summary>The agenda of the one committee sitting that is over by the first import (design 8.32.2), asked for once.</summary>
    private const string PastAgenda = "/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300008";

    [Fact]
    public async Task A_full_import_fills_the_parliament_from_the_stand_in_and_marks_it_invented()
    {
        await using var import = new ImportHarness(database);
        (await import.IsInventedAsync()).ShouldBeFalse();

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        outcome.Synthetic.ShouldBeTrue();
        outcome.Requests.ShouldBe(27);
        (await CountAsync("raw_document")).ShouldBe(27);
        (await CountAsync("term")).ShouldBe(2);
        (await CountAsync("person")).ShouldBe(14);
        (await CountAsync("mandate")).ShouldBe(14);
        (await CountAsync("body")).ShouldBe(6);
        (await CountAsync("membership")).ShouldBe(29);
        (await CountAsync("contact")).ShouldBe(14);
        (await CountAsync("session")).ShouldBe(2);
        (await CountAsync("sitting")).ShouldBe(4);
        (await CountAsync("agenda_item")).ShouldBe(7);
        (await CountAsync("bill")).ShouldBe(3);
        (await CountAsync("vote")).ShouldBe(8);
        (await CountAsync("vote_bill")).ShouldBe(6, "one for each vote on a bill");
        (await CountAsync("ballot")).ShouldBe(91);
        (await CountAsync("faction_position")).ShouldBe(21);
        (await CountAsync("mp_stat")).ShouldBe(14);
        (await database.ScalarAsync<bool>("SELECT bool_and(synthetic) FROM parliament.raw_document")).ShouldBeTrue();

        // The answer is cached for a minute on the site; a fresh process sees the stand-in's data as invented.
        await using var site = new ImportHarness(database);
        (await site.IsInventedAsync()).ShouldBeTrue();
    }

    [Fact]
    public async Task The_proceedings_supply_a_bill_and_vote_absent_from_the_published_agenda()
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001101", StandInResponses.EmptyDocument);
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101", """
            <posedziai><posedis pos_id="99001101"><posedzio-eiga>
              <darbotvarkes-klausimas kl_stad_id="99010102">
                <nr>2</nr><pavadinimas>Atliekų tvarkymo įstatymo pataisa (Nr. XVP-0618)</pavadinimas><stadija>Svarstymas</stadija>
                <balsavimai>
                  <balsavimas bals_id="99100102"><nuo>2026-09-15 11:05:44</nuo><aprasas>Pritarta – dėl pritarimo po svarstymo</aprasas></balsavimas>
                </balsavimai>
              </darbotvarkes-klausimas>
            </posedzio-eiga></posedis></posedziai>
            """);
        await using var import = new ImportHarness(database, responses);
        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        (await database.RowsAsync("""
            SELECT v.agenda_item_id, b.number, v.kind, v.stage, v.has_result
            FROM parliament.vote v JOIN parliament.bill b ON b.id = v.bill_id
            WHERE v.id = 99100102
            """)).ShouldBe(["99010102 | XVP-0618 | StageResult | Consideration | True"]);
    }

    [Fact]
    public async Task The_proceedings_add_only_the_bill_to_an_agenda_item_listed_without_one()
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001101", """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15">
                <DarbotvarkėsKlausimas numeris="2" pavadinimas="Atliekų tvarkymo įstatymo pataisa, visas pavadinimas" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010102" pavadinimas="Svarstymas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101", """
            <posedziai><posedis pos_id="99001101"><posedzio-eiga>
              <darbotvarkes-klausimas kl_stad_id="99010102">
                <nr>2.1</nr><pavadinimas>Atliekų tvarkymo įst. pataisa (Nr. XVP-0618)</pavadinimas><stadija>Priėmimas</stadija>
                <balsavimai>
                  <balsavimas bals_id="99100102"><nuo>2026-09-15 11:05:44</nuo><aprasas>Pritarta – dėl pritarimo po svarstymo</aprasas></balsavimas>
                </balsavimai>
              </darbotvarkes-klausimas>
            </posedzio-eiga></posedis></posedziai>
            """);
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.RowsAsync("""
            SELECT i.sitting_id, i.number, i.title, i.stage, b.number
            FROM parliament.agenda_item i JOIN parliament.bill b ON b.id = i.bill_id
            WHERE i.id = 99010102
            """)).ShouldBe(["99001101 | 2 | Atliekų tvarkymo įstatymo pataisa, visas pavadinimas | Svarstymas | XVP-0618"]);
        (await database.ScalarAsync<string>("SELECT b.number FROM parliament.vote v JOIN parliament.bill b ON b.id = v.bill_id WHERE v.id = 99100102"))
            .ShouldBe("XVP-0618");
    }

    /// <summary>
    /// Design 7.2 (owner, 2026-12-01): the proceedings list a vote on a group of items only under the group's own discussion
    /// ("Klausimų grupė", no <c>kl_stad_id</c>), whose <c>nr</c> names its items by their agenda numbers; the vote is on every bill
    /// of the group, the first by the agenda's order its main bill, and importing again changes nothing.
    /// </summary>
    [Fact]
    public async Task A_vote_on_a_group_of_items_is_on_every_bill_of_the_group()
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001101", """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15">
                <DarbotvarkėsKlausimas numeris="1 -  5. 1." pavadinimas="Gyventojų pajamų mokesčio įstatymo pataisa (Nr. XVP-0412(2))" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010103" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
                <DarbotvarkėsKlausimas numeris="1 -  5. 2." pavadinimas="Atliekų tvarkymo įstatymo pataisa (Nr. XVP-0618)" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010104" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
                <DarbotvarkėsKlausimas numeris="1 -  5. 3." pavadinimas="Kito įstatymo pataisa (Nr. XVP-0533)" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010105" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101", """
            <posedziai><posedis pos_id="99001101"><posedzio-eiga>
              <darbotvarkes-klausimas svarst_kl_stad_id="99100111" kl_stad_id="99010104" kl_gr_id="99100120">
                <nr>1 -  5. 2</nr><pavadinimas>Atliekų tvarkymo įstatymo pataisa (Nr. XVP-0618)</pavadinimas><stadija>Pateikimas</stadija>
              </darbotvarkes-klausimas>
              <darbotvarkes-klausimas svarst_kl_stad_id="99100110" kl_gr_id="99100120">
                <nr>1 -  5. 1, 1 -  5. 2, 1 -  5. 3</nr><pavadinimas>Klausimų grupė</pavadinimas><stadija>Pateikimas</stadija>
                <balsavimai>
                  <balsavimas bals_id="99100102"><nuo>2026-09-15 11:05:44</nuo><aprasas>Pritarta – dėl pritarimo po pateikimo</aprasas></balsavimas>
                </balsavimai>
              </darbotvarkes-klausimas>
            </posedzio-eiga></posedis></posedziai>
            """);
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.RowsAsync("""
            SELECT i.title, b.number, v.kind, v.stage
            FROM parliament.vote v JOIN parliament.agenda_item i ON i.id = v.agenda_item_id JOIN parliament.bill b ON b.id = v.bill_id
            WHERE v.id = 99100102
            """)).ShouldBe(["Klausimų grupė | XVP-0412 | StageResult | Presentation"], "the group's first item by the agenda's order is the main bill");
        (await database.RowsAsync("SELECT b.number FROM parliament.vote_bill l JOIN parliament.bill b ON b.id = l.bill_id WHERE l.vote_id = 99100102 ORDER BY 1"))
            .ShouldBe(["XVP-0412", "XVP-0533", "XVP-0618"]);

        var first = await database.SnapshotAsync();
        (await database.ScalarAsync<int>(
                "WITH u AS (UPDATE parliament.fetch_state SET parser_version = 0 WHERE request LIKE '%p2b.ad_seimo_posedzio_eiga_full%' RETURNING 1) SELECT count(*)::int FROM u"))
            .ShouldBe(4);
        (await import.RunAsync()).Changes.ShouldBe(0, "applying the same proceedings again changes no bill of the vote");
        (await database.SnapshotAsync()).ShouldBe(first);
    }

    /// <summary>
    /// Design 7.2: a package listed for the afternoon and voted on in the morning ("2 -  4. 1, 2 -  4. 2" in the morning's
    /// proceedings) is found in the afternoon's agenda, on the first import too, whatever items the morning's own agenda holds.
    /// </summary>
    [Fact]
    public async Task A_vote_on_a_group_moved_to_the_days_other_sitting_is_on_every_bill_of_the_group()
    {
        await using var import = new ImportHarness(database, MovedPackage());
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.RowsAsync("SELECT b.number FROM parliament.vote_bill l JOIN parliament.bill b ON b.id = l.bill_id WHERE l.vote_id = 99100102 ORDER BY 1"))
            .ShouldBe(["XVP-0412", "XVP-0618"]);
        (await database.ScalarAsync<string>("SELECT b.number FROM parliament.vote v JOIN parliament.bill b ON b.id = v.bill_id WHERE v.id = 99100102"))
            .ShouldBe("XVP-0412", "the group's first item by the agenda's order is the main bill");
    }

    /// <summary>
    /// Design 7.2: the day's other agenda finds a moved package's items only while it lists them. Item "2 -  4. 2." goes to
    /// another bill or is withdrawn after the first import, and the morning's proceedings are applied again.
    /// </summary>
    [Theory]
    [InlineData("XVP-0533", new[] { "XVP-0412", "XVP-0533" })]
    [InlineData(null, new[] { "XVP-0412" })]
    public async Task A_vote_on_a_moved_group_is_not_on_a_bill_the_other_sitting_no_longer_lists(string? instead, string[] bills)
    {
        var responses = MovedPackage();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await VoteBillsAsync()).ShouldBe(["XVP-0412", "XVP-0618"]);

        ReplaceAgenda(responses, 99001102, [("2 -  4. 1.", 99010104, "XVP-0412(2)"), .. instead is null ? [] : new[] { ("2 -  4. 2.", 99010106L, instead) }]);
        await database.RowsAsync("UPDATE parliament.fetch_state SET parser_version = 0 RETURNING 1");
        (await import.RunAsync(ImportParts.Sittings)).Status.ShouldBe("succeeded");

        (await database.ScalarAsync<bool>("SELECT listed FROM parliament.agenda_item WHERE id = 99010105")).ShouldBeFalse("the withdrawn item is kept");
        (await VoteBillsAsync()).ShouldBe(bills);
    }

    /// <summary>Two other sittings that give one number to different bills: the import does not guess which was voted on.</summary>
    [Fact]
    public async Task A_number_two_other_sittings_give_to_different_bills_finds_none()
    {
        var responses = MovedPackage(evening: true);
        ReplaceAgenda(responses, 99001103, ("2 -  4. 2.", 99010106, "XVP-0533"));
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await VoteBillsAsync()).ShouldBe(["XVP-0412"], "the item the proceedings name by its ID stays");
    }

    private Task<List<string>> VoteBillsAsync() =>
        database.RowsAsync("SELECT b.number FROM parliament.vote_bill l JOIN parliament.bill b ON b.id = l.bill_id WHERE l.vote_id = 99100102 ORDER BY 1");

    /// <summary>A day whose afternoon package, items "2 -  4. 1." (XVP-0412) and "2 -  4. 2." (XVP-0618), was voted on in the morning.</summary>
    private static StandInResponses MovedPackage(bool evening = false)
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_seimo_posedziai?sesijos_id=99000102", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija><SeimoSesija sesijos_id="99000102">
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15"/>
              <SeimoPosėdis posėdžio_id="99001102" numeris="242" tipas="Vakarinis" pradžia="2026-09-15 14:00" pabaiga="2026-09-15 16:00"/>
              {(evening ? "<SeimoPosėdis posėdžio_id=\"99001103\" numeris=\"243\" tipas=\"Vakarinis\" pradžia=\"2026-09-15 17:00\" pabaiga=\"2026-09-15 18:00\"/>" : "")}
            </SeimoSesija></SeimoInformacija>
            """);
        responses.Replace("p2b.ad_sp_darbotvarke?posedzio_id=99001101", """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15">
                <DarbotvarkėsKlausimas numeris="1 -  4. 1." pavadinimas="Kito įstatymo pataisa (Nr. XVP-0533)" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="99010103" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        ReplaceAgenda(responses, 99001102, ("2 -  4. 1.", 99010104, "XVP-0412(2)"), ("2 -  4. 2.", 99010105, "XVP-0618"));
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101", """
            <posedziai><posedis pos_id="99001101"><posedzio-eiga>
              <darbotvarkes-klausimas svarst_kl_stad_id="99100111" kl_stad_id="99010104" kl_gr_id="99100120">
                <nr>2 -  4. 1</nr><pavadinimas>Gyventojų pajamų mokesčio įstatymo pataisa (Nr. XVP-0412(2))</pavadinimas><stadija>Pateikimas</stadija>
              </darbotvarkes-klausimas>
              <darbotvarkes-klausimas svarst_kl_stad_id="99100110" kl_gr_id="99100120">
                <nr>2 -  4. 1, 2 -  4. 2</nr><pavadinimas>Klausimų grupė</pavadinimas><stadija>Pateikimas</stadija>
                <balsavimai>
                  <balsavimas bals_id="99100102"><nuo>2026-09-15 11:46:11</nuo><aprasas>Pritarta – dėl pritarimo po pateikimo</aprasas></balsavimas>
                </balsavimai>
              </darbotvarkes-klausimas>
            </posedzio-eiga></posedis></posedziai>
            """);
        responses.Replace("p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001102", """
            <posedziai><posedis pos_id="99001102"><posedzio-eiga></posedzio-eiga></posedis></posedziai>
            """);
        return responses;
    }

    private static void ReplaceAgenda(StandInResponses responses, long sittingId, params (string Number, long Id, string Bill)[] items) =>
        responses.Replace($"p2b.ad_sp_darbotvarke?posedzio_id={sittingId}", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="{sittingId}" pradžia="2026-09-15 14:00" pabaiga="2026-09-15 16:00">
                {string.Concat(items.Select(i => $"""
                <DarbotvarkėsKlausimas numeris="{i.Number}" pavadinimas="Įstatymo pataisa (Nr. {i.Bill})" laikas_nuo="14:45">
                  <KlausimoStadija darbotvarkės_klausimo_id="{i.Id}" pavadinimas="Pateikimas" dokumento_nuoroda=""/>
                </DarbotvarkėsKlausimas>
                """))}
              </SeimoPosėdis>
            </SeimoInformacija>
            """);

    /// <summary>
    /// Design 8.13.3: the agenda's link to another document in place of the one before is the bill's newer version, with the moment
    /// the site was given it. An earlier sitting's agenda that changes later does not bring the earlier version back.
    /// </summary>
    [Fact]
    public async Task A_later_agendas_link_to_another_document_is_the_bills_newer_version_and_an_earlier_agenda_does_not_bring_the_old_one_back()
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_seimo_posedziai?sesijos_id=99000102", """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija><SeimoSesija sesijos_id="99000102">
              <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15"/>
              <SeimoPosėdis posėdžio_id="99001102" numeris="242" tipas="Rytinis" pradžia="2026-09-17 10:00" pabaiga="2026-09-17 13:15"/>
            </SeimoSesija></SeimoInformacija>
            """);
        void Agenda(long sitting, string day, long item, string? document) => responses.Replace($"p2b.ad_sp_darbotvarke?posedzio_id={sitting}", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="{sitting}" pradžia="{day} 10:00" pabaiga="{day} 13:15">
                <DarbotvarkėsKlausimas numeris="1" pavadinimas="Bandomojo įstatymo pataisa (Nr. XVP-0801)" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="{item}" pavadinimas="Pateikimas" dokumento_nuoroda="{(document is null ? "" : "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/" + document)}"/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        foreach (var sitting in new[] { 99001101, 99001102 })
        {
            responses.Replace($"p2b.ad_seimo_posedzio_eiga_full?posedzio_id={sitting}", $"""<posedziai><posedis pos_id="{sitting}"><posedzio-eiga></posedzio-eiga></posedis></posedziai>""");
        }

        Agenda(99001101, "2026-09-15", 99010103, "00000000000000000000000000000801");
        Agenda(99001102, "2026-09-17", 99010104, "00000000000000000000000000000801");
        Task<List<string>> VersionAsync() => database.RowsAsync("SELECT right(e_seimas_url, 4), version_changed_at IS NOT NULL FROM parliament.bill WHERE number = 'XVP-0801'");
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = new DateTimeOffset(2026, 9, 17, 9, 0, 0, TimeSpan.Zero);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await VersionAsync()).ShouldBe(["0801 | False"], "the first version changed nothing");

        Agenda(99001102, "2026-09-17", 99010104, "00000000000000000000000000000802");
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await VersionAsync()).ShouldBe(["0802 | True"]);
        var changedAt = await database.ScalarAsync<DateTime>("SELECT version_changed_at FROM parliament.bill WHERE number = 'XVP-0801'");
        changedAt.ShouldBe(import.Clock.Now.UtcDateTime);

        // The earlier sitting's agenda is corrected afterwards, still with the first version.
        Agenda(99001101, "2026-09-15", 99010105, "00000000000000000000000000000801");
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await VersionAsync()).ShouldBe(["0802 | True"]);
        (await database.ScalarAsync<DateTime>("SELECT version_changed_at FROM parliament.bill WHERE number = 'XVP-0801'")).ShouldBe(changedAt);
    }

    /// <summary>
    /// Design 8.13.3: a later sitting's agenda that lists the bill without a link says nothing of its version, so the earlier one's
    /// correction counts; one that gave a document still does when it is read again without the link.
    /// </summary>
    [Fact]
    public async Task A_later_agenda_without_a_link_does_not_keep_an_earlier_ones_newer_version_out()
    {
        var responses = StandInFixture.Responses();
        responses.Replace("p2b.ad_seimo_posedziai?sesijos_id=99000102", """
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija><SeimoSesija sesijos_id="99000102">
              <SeimoPosėdis posėdžio_id="99001103" numeris="243" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15"/>
              <SeimoPosėdis posėdžio_id="99001104" numeris="244" tipas="Rytinis" pradžia="2026-09-17 10:00" pabaiga="2026-09-17 13:15"/>
            </SeimoSesija></SeimoInformacija>
            """);
        void Agenda(long sitting, string? document) => responses.Replace($"p2b.ad_sp_darbotvarke?posedzio_id={sitting}", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <SeimoInformacija>
              <SeimoPosėdis posėdžio_id="{sitting}">
                <DarbotvarkėsKlausimas numeris="1" pavadinimas="Bandomojo įstatymo pataisa (Nr. XVP-0802)" laikas_nuo="10:10">
                  <KlausimoStadija darbotvarkės_klausimo_id="{sitting + 9100}" pavadinimas="Pateikimas" dokumento_nuoroda="{(document is null ? "" : "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/0000000000000000000000000000" + document)}"/>
                </DarbotvarkėsKlausimas>
              </SeimoPosėdis>
            </SeimoInformacija>
            """);
        foreach (var sitting in new[] { 99001103, 99001104 })
        {
            responses.Replace($"p2b.ad_seimo_posedzio_eiga_full?posedzio_id={sitting}", $"""<posedziai><posedis pos_id="{sitting}"><posedzio-eiga></posedzio-eiga></posedis></posedziai>""");
        }

        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = new DateTimeOffset(2026, 9, 17, 9, 0, 0, TimeSpan.Zero);
        async Task<string> VersionAsync(long sitting, string? document)
        {
            Agenda(sitting, document);
            import.Clock.Advance(TimeSpan.FromHours(1));
            (await import.RunAsync()).Status.ShouldBe("succeeded");
            return (await database.RowsAsync("SELECT right(e_seimas_url, 4), version_changed_at FROM parliament.bill WHERE number = 'XVP-0802'")).ShouldHaveSingleItem();
        }

        const long Earlier = 99001103;
        const long Later = 99001104;
        Agenda(Later, null);
        (await VersionAsync(Earlier, "0811")).ShouldStartWith("0811 | ");
        var second = await VersionAsync(Earlier, "0812");
        second.ShouldStartWith("0812 | ");
        (await database.ScalarAsync<DateTime>("SELECT version_changed_at FROM parliament.bill WHERE number = 'XVP-0802'")).ShouldBe(import.Clock.Now.UtcDateTime);

        var third = await VersionAsync(Later, "0813");
        third.ShouldStartWith("0813 | ");
        (await VersionAsync(Earlier, "0811")).ShouldBe(third, "an earlier sitting's agenda, read again");
        (await VersionAsync(Later, null)).ShouldBe(third);
        (await VersionAsync(Earlier, "0812")).ShouldBe(third, "the later agenda gave its document before");
    }

    [Fact]
    public async Task Bill_XVP_0412_has_its_stage_votes_and_the_awkward_cases_are_stored_as_the_design_says()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();

        var votes = await database.RowsAsync(
            "SELECT v.id, v.kind, coalesce(v.stage, '-'), v.for, v.against, v.is_consensus, v.has_result FROM parliament.vote v " +
            "JOIN parliament.bill b ON b.id = v.bill_id WHERE b.number = 'XVP-0412' ORDER BY v.held_at");
        votes.ShouldBe(
        [
            "99100002 | StageResult | Presentation | 71 | 38 | False | True",
            "99100005 | Amendment | Consideration | 40 | 60 | False | True",
            "99100006 | StageResult | Consideration | 74 | 44 | False | True",
        ]);

        // Consensus: stored as a vote, no result, no ballots.
        (await database.RowsAsync("SELECT kind, stage, is_consensus, has_result, (SELECT count(*) FROM parliament.ballot WHERE vote_id = 99100003) FROM parliament.vote WHERE id = 99100003"))
            .ShouldBe(["StageResult | Presentation | True | False | 0"]);

        // The official mismatch note is kept with the result.
        (await database.ScalarAsync<string>("SELECT official_note FROM parliament.vote WHERE id = 99100004")).ShouldContain("neatitinka protokole");

        // Faction change: Liepaitis votes in PSF in March and in RAF in May, and the ballot knows the faction body of the day.
        (await database.RowsAsync(
            "SELECT x.vote_id, x.faction_label, f.name FROM parliament.ballot x JOIN parliament.person p ON p.id = x.person_id " +
            "JOIN parliament.body f ON f.id = x.faction_id WHERE p.seimas_person_id = 99000007 AND x.vote_id IN (99100002, 99100006) ORDER BY 1"))
            .ShouldBe(["99100002 | PSF | Pilietinės sąjungos frakcija", "99100006 | RAF | Regionų aljanso frakcija"]);

        // Ended mandate: a former MP keeps the profile with the end date.
        (await database.ScalarAsync<DateOnly>("SELECT m.\"to\" FROM parliament.mandate m JOIN parliament.person p ON p.id = m.person_id WHERE p.seimas_person_id = 99000011"))
            .ShouldBe(new DateOnly(2026, 4, 15));

        // Faction positions: a free vote, and exactly two thirds.
        (await database.RowsAsync("SELECT vote_id, faction_label, position FROM parliament.faction_position WHERE (vote_id, faction_label) IN ((99100002, 'RAF'), (99100102, 'PSF'), (99100102, 'RAF')) ORDER BY 1, 2"))
            .ShouldBe(["99100002 | RAF | Free", "99100102 | PSF | Against", "99100102 | RAF | Free"]);
        (await database.ScalarAsync<string>("SELECT slug FROM parliament.person WHERE seimas_person_id = 99000001")).ShouldBe("jonas-petraitis");

        // The mixed group is not a faction: its label gets no position row, and its member's ballot no faction body.
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.faction_position WHERE faction_label = 'MG'")).ShouldBe(0);
        (await database.ScalarAsync<string>("SELECT kind FROM parliament.body WHERE seimas_id = 99100009")).ShouldBe("Group");
        (await database.RowsAsync(
            "SELECT x.vote_id, x.faction_label, coalesce(f.name, '-') FROM parliament.ballot x JOIN parliament.person p ON p.id = x.person_id " +
            "LEFT JOIN parliament.body f ON f.id = x.faction_id WHERE p.seimas_person_id = 99000014 AND x.vote_id IN (99100004, 99100005) ORDER BY 1"))
            .ShouldBe(["99100004 | RPF | Reformų partijos frakcija", "99100005 | MG | -"]);
    }

    [Fact]
    public async Task The_statistics_match_the_hand_calculation_for_five_mps()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();

        var stats = await database.RowsAsync(
            "SELECT p.last_name, s.votes_held, s.votes_taken_part, s.voted_with_faction, s.votes_with_faction_position, s.free_votes " +
            "FROM parliament.mp_stat s JOIN parliament.person p ON p.id = s.person_id " +
            "WHERE p.seimas_person_id IN (99000001, 99000005, 99000007, 99000011, 99000013, 99000014) ORDER BY p.seimas_person_id");

        // Hand calculation: Seimas/Synthetic/README.md, "Statistics by hand".
        stats.ShouldBe(
        [
            "Petraitis | 7 | 7 | 5 | 7 | 0",
            "Jonaitienė | 7 | 7 | 5 | 6 | 1",
            "Liepaitis | 7 | 6 | 3 | 4 | 2",
            "Alksninis | 3 | 2 | 1 | 1 | 1",
            "Kadagytė | 4 | 4 | 2 | 2 | 2",
            "Ievaitė | 7 | 7 | 3 | 3 | 0",
        ]);
    }

    [Fact]
    public async Task The_statistics_streamed_one_mp_at_a_time_are_those_of_reading_the_whole_term_at_once()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();

        // Every MP's counts as the recompute gave them when it read every ballot of the term into memory.
        (await database.RowsAsync(
            "SELECT p.seimas_person_id, s.votes_held, s.votes_taken_part, s.votes_with_faction_position, s.voted_with_faction, s.free_votes " +
            "FROM parliament.mp_stat s JOIN parliament.person p ON p.id = s.person_id ORDER BY 1"))
            .ShouldBe(
            [
                "99000001 | 7 | 7 | 7 | 5 | 0", "99000002 | 7 | 7 | 7 | 7 | 0", "99000003 | 7 | 6 | 6 | 6 | 0",
                "99000004 | 7 | 6 | 6 | 6 | 0", "99000005 | 7 | 7 | 6 | 5 | 1", "99000006 | 7 | 7 | 6 | 5 | 1",
                "99000007 | 7 | 6 | 4 | 3 | 2", "99000008 | 7 | 7 | 6 | 5 | 1", "99000009 | 7 | 7 | 4 | 4 | 3",
                "99000010 | 7 | 7 | 4 | 4 | 3", "99000011 | 3 | 2 | 1 | 1 | 1", "99000012 | 7 | 6 | 3 | 3 | 3",
                "99000013 | 4 | 4 | 2 | 2 | 2", "99000014 | 7 | 7 | 3 | 3 | 0",
            ]);
    }

    [Fact]
    public async Task Importing_twice_changes_nothing_even_when_every_response_is_fetched_again()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var first = await database.SnapshotAsync();
        import.TakeRequests();

        var second = await import.RunAsync();
        second.Status.ShouldBe("succeeded");
        second.Changes.ShouldBe(0);
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102"], "only the open session's sittings are asked for again");

        // A day later the daily lists are fetched again too; still nothing changes.
        import.Clock.Advance(TimeSpan.FromHours(25));
        var third = await import.RunAsync();
        third.Changes.ShouldBe(0);
        import.TakeRequests().Count.ShouldBe(10, "terms, MPs, sessions, the open session's sittings, the committee sittings and the four agendas ahead, and the TAIS projects");

        (await database.SnapshotAsync()).ShouldBe(first);
        (await CountAsync("raw_document")).ShouldBe(27, "an unchanged response is not stored twice");
    }

    [Fact]
    public async Task A_raised_parser_version_applies_the_stored_responses_again_without_asking_the_service()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var expected = await database.SnapshotAsync();

        // As if the parser changed: every stored response was applied by an older version, and the data drifted.
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.fetch_state SET parser_version = 0 RETURNING 1) SELECT count(*)::int FROM u");
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.bill SET title = 'Pasenęs pavadinimas' RETURNING 1) SELECT count(*)::int FROM u");
        import.TakeRequests();

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102"], "only what is due anyway is asked for; the rest is re-applied from storage");
        (await database.SnapshotAsync()).ShouldBe(expected);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.fetch_state WHERE parser_version <> " + global::Lt2.Parliament.Import.ParliamentImporter.ParserVersion)).ShouldBe(0);
    }

    /// <summary>
    /// Design 7.2: a moderator's correction of a vote's classification is kept apart from the rules' result and wins over it
    /// on every re-parse and every re-import: the import writes the effective classification and never touches the correction.
    /// </summary>
    [Fact]
    public async Task A_moderators_correction_of_a_votes_classification_survives_a_re_parse_and_a_full_re_import()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        const string Vote = "SELECT kind, stage, coalesce(kind_override, '-'), coalesce(stage_override, '-'), coalesce(override_statement, '-') FROM parliament.vote WHERE id = 99100005";
        (await database.RowsAsync(Vote)).ShouldBe(["Amendment | Consideration | - | - | -"], "the rules' classification");

        // As the moderators' action stores it: the correction in its own columns, the effective classification in kind and stage.
        await database.ScalarAsync<int>(
            "WITH u AS (UPDATE parliament.vote SET kind_override = 'StageResult', stage_override = 'Adoption', overridden_at = now(), override_statement = 'Bandymas.', " +
            "kind = 'StageResult', stage = 'Adoption' WHERE id = 99100005 RETURNING 1) SELECT count(*)::int FROM u");
        var corrected = await database.SnapshotAsync();

        // Re-parsed from storage by a newer parser: the rules run again over the wording, and the correction still wins.
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.fetch_state SET parser_version = 0 RETURNING 1) SELECT count(*)::int FROM u");
        var reparsed = await import.RunAsync();
        reparsed.Status.ShouldBe("succeeded");
        reparsed.Changes.ShouldBe(0, "the import does not write the rules' result over the correction, not even for a moment");
        (await database.RowsAsync(Vote)).ShouldBe(["StageResult | Adoption | StageResult | Adoption | Bandymas."]);

        // Every response fetched again (an administrator's full re-read): the same.
        import.Clock.Advance(TimeSpan.FromDays(2));
        (await import.RunAsync(ImportParts.All)).Status.ShouldBe("succeeded");
        (await database.RowsAsync(Vote)).ShouldBe(["StageResult | Adoption | StageResult | Adoption | Bandymas."]);
        (await database.SnapshotAsync()).ShouldBe(corrected);

        // Without the correction the next re-parse writes the rules' classification again.
        await database.ScalarAsync<int>(
            "WITH u AS (UPDATE parliament.vote SET kind_override = NULL, stage_override = NULL, overridden_at = NULL, override_statement = NULL WHERE id = 99100005 RETURNING 1) SELECT count(*)::int FROM u");
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.fetch_state SET parser_version = 0 RETURNING 1) SELECT count(*)::int FROM u");
        await import.RunAsync();
        (await database.RowsAsync(Vote)).ShouldBe(["Amendment | Consideration | - | - | -"]);
    }

    [Fact]
    public async Task A_run_cut_off_with_its_process_is_marked_failed_by_the_next_run()
    {
        await database.ScalarAsync<int>(
            "WITH i AS (INSERT INTO parliament.import_run (id, started_at, status, source, synthetic, requests, changes) VALUES (gen_random_uuid(), now() - interval '2 hours', 'running', 'x', true, 3, 0) RETURNING 1) SELECT count(*)::int FROM i");
        await using var import = new ImportHarness(database);

        await import.RunAsync();

        (await database.RowsAsync("SELECT status, error FROM parliament.import_run WHERE source = 'x'")).ShouldBe(["failed | abandoned"]);
    }

    [Fact]
    public async Task After_a_run_cut_off_with_its_process_the_next_one_makes_the_statistics_though_nothing_changed_since()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var expected = await database.RowsAsync("SELECT * FROM parliament.mp_stat ORDER BY 1, 2");

        // What the stopped run had stored, without the statistics it would have made at its end.
        await database.ScalarAsync<int>("WITH d AS (DELETE FROM parliament.mp_stat RETURNING 1) SELECT count(*)::int FROM d");
        (await import.RunAsync()).Changes.ShouldBe(0);
        (await CountAsync("mp_stat")).ShouldBe(0, "a run that changes nothing leaves the statistics");
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.import_run SET status = 'running', finished_at = NULL WHERE id = (SELECT id FROM parliament.import_run ORDER BY started_at DESC LIMIT 1) RETURNING 1) SELECT count(*)::int FROM u");
        (await import.RunAsync()).Changes.ShouldBe(0);
        (await database.RowsAsync("SELECT * FROM parliament.mp_stat ORDER BY 1, 2")).Count.ShouldBe(expected.Count);
    }

    [Fact]
    public async Task A_run_told_to_stop_is_marked_as_cut_off_not_as_a_fault()
    {
        using var stop = new CancellationTokenSource();
        await using var import = new ImportHarness(database);
        import.StandIn.FailWhen = _ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        };

        await Should.ThrowAsync<OperationCanceledException>(() => import.RunAsync(cancellationToken: stop.Token));

        (await database.RowsAsync("SELECT status, error, finished_at IS NOT NULL FROM parliament.import_run")).ShouldBe(["failed | abandoned | True"]);
    }

    [Fact]
    public async Task A_vote_result_missing_when_first_asked_is_asked_for_again_later_however_old_the_vote()
    {
        var responses = StandInFixture.Responses();
        const string result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
        var published = responses.Text(result);
        responses.Replace(result, StandInResponses.EmptyDocument);
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        (await database.ScalarAsync<bool>("SELECT has_result FROM parliament.vote WHERE id = 99100102")).ShouldBeFalse();

        // The 15 September vote is long past the refetch window; the result appears in open data later.
        responses.Replace(result, published);
        import.Clock.Advance(TimeSpan.FromHours(2));
        import.TakeRequests();
        await import.RunAsync();
        import.TakeRequests().ShouldNotContain("/sip/" + result, "not again within the day");

        import.Clock.Advance(TimeSpan.FromDays(1));
        await import.RunAsync();

        import.TakeRequests().ShouldContain("/sip/" + result);
        (await database.ScalarAsync<bool>("SELECT has_result FROM parliament.vote WHERE id = 99100102")).ShouldBeTrue();
    }

    /// <summary>
    /// Design 7.2 (owner, 2026-12-22): the numbers come after the proceedings, so an adoption the open data words as no
    /// decision becomes the bill's adoption once its result is read, and stays so when the proceedings are applied again.
    /// </summary>
    [Fact]
    public async Task An_adoption_worded_as_no_decision_becomes_the_adoption_when_its_result_is_read()
    {
        const string proceedings = "p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101";
        const string result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
        const string classified = "SELECT kind, coalesce(stage, '-') FROM parliament.vote WHERE id = 99100102";
        var responses = StandInFixture.Responses();
        var published = responses.Text(result);
        responses.Replace(proceedings, """
            <posedziai><posedis pos_id="99001101"><posedzio-eiga>
              <darbotvarkes-klausimas kl_stad_id="99010102">
                <nr>2</nr><pavadinimas>Atliekų tvarkymo įstatymo pataisa (Nr. XVP-0618)</pavadinimas><stadija>Priėmimas</stadija>
                <balsavimai>
                  <balsavimas bals_id="99100102"><nuo>2026-09-15 11:05:44</nuo><aprasas>Sprendimas nepriimtas – dėl šio įstatymo priėmimo</aprasas></balsavimas>
                </balsavimai>
              </darbotvarkes-klausimas>
            </posedzio-eiga></posedis></posedziai>
            """);
        responses.Replace(result, StandInResponses.EmptyDocument);
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        (await database.RowsAsync(classified)).ShouldBe(["Other | -"], "without the numbers there is no telling");

        responses.Replace(result, published);
        import.Clock.Advance(TimeSpan.FromDays(1));
        await import.RunAsync();
        (await database.RowsAsync("SELECT \"for\" * 2 > \"for\" + against + abstain AND \"for\" + against + abstain >= 71 FROM parliament.vote WHERE id = 99100102"))
            .ShouldBe(["True"], "the synthetic result has a quorum and a majority for");
        (await database.RowsAsync(classified)).ShouldBe(["StageResult | Adoption"]);

        await database.ScalarAsync<int>(
            "WITH u AS (UPDATE parliament.fetch_state SET parser_version = 0 WHERE request LIKE '%p2b.ad_seimo_posedzio_eiga_full%' RETURNING 1) SELECT count(*)::int FROM u");
        await import.RunAsync();
        (await database.RowsAsync(classified)).ShouldBe(["StageResult | Adoption"], "the proceedings read the stored numbers");
    }

    [Fact]
    public async Task An_outage_mid_import_fails_the_run_keeps_what_was_stored_and_the_next_run_resumes()
    {
        string expected;
        await using (var clean = new ImportHarness(database))
        {
            await clean.RunAsync();
            expected = await database.SnapshotAsync();
        }

        await database.ResetAsync();
        await using var import = new ImportHarness(database);
        import.StandIn.FailWhen = r => r.RequestUri!.Query.Contains("balsavimo_id=99100005", StringComparison.Ordinal);

        var broken = await import.RunAsync();

        broken.Status.ShouldBe("failed");
        broken.Error.ShouldNotBeNull().ShouldContain("balsavimo_id=99100005");
        (await CountAsync("ballot")).ShouldBe(39, "the three newer votes before the outage are stored");
        (await database.ScalarAsync<string>("SELECT status FROM parliament.import_run ORDER BY started_at LIMIT 1")).ShouldBe("failed");

        import.StandIn.FailWhen = null;
        import.TakeRequests();
        var resumed = await import.RunAsync();

        resumed.Status.ShouldBe("succeeded");
        var asked = import.TakeRequests();
        asked.ShouldNotContain(r => r.Contains("posedzio_id=99001001", StringComparison.Ordinal) || r.Contains("balsavimo_id=99100006", StringComparison.Ordinal),
            "what was parsed before the outage is not asked for again");
        asked.ShouldContain("/sip/p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100002", "an older vote, after the outage in the newest-first walk");
        asked.ShouldContain("/sip/p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100005");
        (await database.SnapshotAsync()).ShouldBe(expected);
    }

    [Fact]
    public async Task A_service_that_is_down_fails_the_run_quietly_and_leaves_the_stored_data_as_it_was()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var before = await database.SnapshotAsync();

        import.StandIn.FailWhen = _ => true;
        import.Clock.Advance(TimeSpan.FromDays(2));
        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("failed");
        (await database.SnapshotAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task A_changed_mp_record_updates_the_same_rows_by_asmens_id()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        var ids = await database.RowsAsync("SELECT seimas_person_id, id FROM parliament.person ORDER BY 1");

        const string members = "p2b.ad_seimo_nariai?kadencijos_id=10";
        var changed = responses.Text(members)
            .Replace(
                "asmens_id=\"99000005\" vardas=\"Ona\" pavardė=\"Jonaitienė\" lytis=\"M\" data_nuo=\"2024-11-14\" data_iki=\"\"",
                "asmens_id=\"99000005\" vardas=\"Ona\" pavardė=\"Jonaitienė\" lytis=\"M\" data_nuo=\"2024-11-14\" data_iki=\"2026-11-01\"",
                StringComparison.Ordinal)
            .Replace("pareigos=\"Frakcijos narys\" data_nuo=\"2024-11-14\" data_iki=\"\"/>\n      <Pareigos padalinio_id=\"99200001\" padalinio_pavadinimas=\"Biudžeto ir finansų komitetas\" pareigos=\"Komiteto narys\"",
                "pareigos=\"Frakcijos narys\" data_nuo=\"2024-11-14\" data_iki=\"\"/>\n      <Pareigos padalinio_id=\"99200001\" padalinio_pavadinimas=\"Biudžeto ir finansų komitetas\" pareigos=\"Komiteto pirmininko pavaduotojas\"",
                StringComparison.Ordinal)
            .Replace("reikšmė=\"pavyzdys.jonas.petraitis@lrs.lt\"", "reikšmė=\"pavyzdys.j.petraitis@lrs.lt\"", StringComparison.Ordinal);
        changed.ShouldNotBe(responses.Text(members));
        responses.Replace(members, changed);

        import.Clock.Advance(TimeSpan.FromHours(25));
        var outcome = await import.RunAsync();

        outcome.Changes.ShouldBeGreaterThan(0);
        (await database.RowsAsync("SELECT seimas_person_id, id FROM parliament.person ORDER BY 1")).ShouldBe(ids, "no person is created twice");
        (await database.ScalarAsync<DateOnly>("SELECT m.\"to\" FROM parliament.mandate m JOIN parliament.person p ON p.id = m.person_id WHERE p.seimas_person_id = 99000005"))
            .ShouldBe(new DateOnly(2026, 11, 1));
        (await database.RowsAsync("SELECT m.role FROM parliament.membership m JOIN parliament.person p ON p.id = m.person_id JOIN parliament.body b ON b.id = m.body_id WHERE p.seimas_person_id = 99000001 AND b.seimas_id = 99200001"))
            .ShouldBe(["Komiteto pirmininko pavaduotojas"]);
        (await database.RowsAsync("SELECT c.value FROM parliament.contact c JOIN parliament.person p ON p.id = c.person_id WHERE p.seimas_person_id = 99000001"))
            .ShouldBe(["pavyzdys.j.petraitis@lrs.lt"]);
        (await CountAsync("raw_document")).ShouldBe(28, "both versions of the response are kept");

        // Ona's mandate now ends on 1 November; no recorded vote falls after it, so her counts stay.
        (await database.RowsAsync("SELECT s.votes_held FROM parliament.mp_stat s JOIN parliament.person p ON p.id = s.person_id WHERE p.seimas_person_id = 99000005"))
            .ShouldBe(["7"]);
    }

    [Fact]
    public async Task A_changed_recent_vote_result_updates_the_ballot_the_faction_position_and_the_statistics()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = new DateTimeOffset(2026, 9, 16, 12, 0, 0, TimeSpan.Zero); // the 15 September vote's result is still re-read
        await import.RunAsync();

        const string result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
        responses.Replace(result, responses.Text(result).Replace(
            "pavardė=\"Šermukšnytė\" frakcija=\"RAF\" kaip_balsavo=\"Susilaikė\"",
            "pavardė=\"Šermukšnytė\" frakcija=\"RAF\" kaip_balsavo=\"Už\"",
            StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));

        var outcome = await import.RunAsync();

        outcome.Changes.ShouldBeGreaterThan(0);
        (await database.ScalarAsync<string>("SELECT x.choice FROM parliament.ballot x JOIN parliament.person p ON p.id = x.person_id WHERE x.vote_id = 99100102 AND p.seimas_person_id = 99000012"))
            .ShouldBe("For");
        (await database.ScalarAsync<string>("SELECT position FROM parliament.faction_position WHERE vote_id = 99100102 AND faction_label = 'RAF'"))
            .ShouldBe("For", "4 of 5 voting RAF members now chose for");
        (await database.RowsAsync("SELECT s.voted_with_faction, s.votes_with_faction_position, s.free_votes FROM parliament.mp_stat s JOIN parliament.person p ON p.id = s.person_id WHERE p.seimas_person_id = 99000007"))
            .ShouldBe(["4 | 5 | 1"], "Liepaitis voted for, now with his faction");
        (await CountAsync("ballot")).ShouldBe(91);
    }

    /// <summary>
    /// Design 7.2: a stored vote result is asked for again only on the sitting day and the next
    /// (<c>Seimas:ResultRefetchDays</c>), while the sitting's agenda and proceedings are for <c>Seimas:RefetchDays</c>, and a
    /// result still missing is asked for on every run within those days.
    /// </summary>
    [Fact]
    public async Task A_stored_result_past_its_short_window_is_not_asked_for_again_while_the_sittings_agenda_and_a_missing_result_are()
    {
        var responses = StandInFixture.Responses();
        const string stored = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100101";
        const string missing = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
        var published = responses.Text(missing);
        responses.Replace(missing, StandInResponses.EmptyDocument);
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = new DateTimeOffset(2026, 9, 16, 9, 0, 0, TimeSpan.Zero); // the day after the 15 September sitting
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        import.TakeRequests();

        // Within the short window both results are asked for again.
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        await import.RunAsync();
        var asked = import.TakeRequests();
        asked.ShouldContain("/sip/" + stored);
        asked.ShouldContain("/sip/" + missing);

        // Past it, but within the refetch days: the agenda, the proceedings and the missing result, not the stored one.
        responses.Replace(stored, responses.Text(stored).Replace(
            "pavardė=\"Petraitis\" frakcija=\"RPF\" kaip_balsavo=\"Už\"", "pavardė=\"Petraitis\" frakcija=\"RPF\" kaip_balsavo=\"Prieš\"", StringComparison.Ordinal));
        responses.Text(stored).ShouldContain("kaip_balsavo=\"Prieš\"");
        responses.Replace(missing, published);
        import.Clock.Now = new DateTimeOffset(2026, 9, 18, 12, 0, 0, TimeSpan.Zero);
        var later = await import.RunAsync();
        asked = import.TakeRequests();
        asked.ShouldContain("/sip/p2b.ad_sp_darbotvarke?posedzio_id=99001101");
        asked.ShouldContain("/sip/p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001101");
        asked.ShouldContain("/sip/" + missing);
        asked.ShouldNotContain("/sip/" + stored);
        later.Changes.ShouldBeGreaterThan(0, "the missing result arrived");
        (await database.ScalarAsync<bool>("SELECT has_result FROM parliament.vote WHERE id = 99100102")).ShouldBeTrue();
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.ballot WHERE vote_id = 99100101 AND choice = 'Against'"))
            .ShouldBe(0, "the stored result's change is not read");
    }

    [Fact]
    public async Task The_vote_results_are_asked_for_newest_first_after_every_agenda_and_proceedings()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();

        var asked = import.TakeRequests();
        asked.Where(r => r.Contains("balsavimo_id=", StringComparison.Ordinal)).ShouldBe(
            new[] { 99100102, 99100101, 99100006, 99100005, 99100004, 99100002, 99100001 }.Select(id => $"/sip/p2b.ad_sp_balsavimo_rezultatai?balsavimo_id={id}"));
        asked.FindLastIndex(r => r.Contains("p2b.ad_seimo_posedzio_eiga_full?", StringComparison.Ordinal))
            .ShouldBeLessThan(asked.FindIndex(r => r.Contains("balsavimo_id=", StringComparison.Ordinal)));
        asked.Where(r => r.Contains("p2b.ad_sp_darbotvarke?", StringComparison.Ordinal)).ShouldBe(
            new[] { 99001001, 99001002, 99001003, 99001101 }.Select(id => $"/sip/p2b.ad_sp_darbotvarke?posedzio_id={id}"),
            "the agendas oldest first, so the latest agenda's title and link of a bill stand");
    }

    [Theory]
    [InlineData(ImportParts.None)]
    [InlineData(ImportParts.Members)]
    [InlineData(ImportParts.All)]
    public async Task Only_one_import_runs_at_a_time_a_forced_one_included(ImportParts force)
    {
        await using var import = new ImportHarness(database);
        await using var other = new NpgsqlConnection(database.UnpooledAdminConnectionString);
        await other.OpenAsync();
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_lock(" + 0x4C54_3250_4152_4C + ")", other))
        {
            await command.ExecuteScalarAsync();
        }

        var outcome = await import.RunAsync(force);

        outcome.Status.ShouldBe("skipped");
        outcome.RunId.ShouldBeNull();
        import.TakeRequests().ShouldBeEmpty();
        (await CountAsync("import_run")).ShouldBe(0, "a run that did not start leaves no record");
    }

    [Fact]
    public async Task Forcing_the_members_asks_for_the_terms_the_mp_list_and_the_sessions_again_however_fresh()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();

        const string members = "p2b.ad_seimo_nariai?kadencijos_id=10";
        responses.Replace(members, responses.Text(members)
            .Replace("reikšmė=\"pavyzdys.jonas.petraitis@lrs.lt\"", "reikšmė=\"pavyzdys.j.petraitis@lrs.lt\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        import.TakeRequests();

        // The scheduled run leaves the hour-old MP list alone; the hour-old committee sittings, the agendas of those ahead and
        // the TAIS projects are due.
        (await import.RunAsync()).Changes.ShouldBe(0);
        import.TakeRequests().ShouldBe([
            "/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102", "/sip/p2b.ad_seimo_kk_posedziai",
            "/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300001", "/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300002",
            "/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300003", "/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300004", "/sip/p2b.tais_docs"]);

        import.Clock.Advance(TimeSpan.FromMinutes(1));
        var forced = await import.RunAsync(ImportParts.Members);

        forced.Status.ShouldBe("succeeded");
        forced.Changes.ShouldBeGreaterThan(0);
        import.TakeRequests().ShouldBe(
        [
            "/sip/p2b.ad_seimo_kadencijos",
            "/sip/" + members,
            "/sip/p2b.ad_seimo_sesijos?kadencijos_id=10",
            "/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102",
        ], "the forced part, then the rest of the walk by its own rules");
        (await database.RowsAsync("SELECT c.value FROM parliament.contact c JOIN parliament.person p ON p.id = c.person_id WHERE p.seimas_person_id = 99000001"))
            .ShouldBe(["pavyzdys.j.petraitis@lrs.lt"]);
        (await database.RowsAsync("SELECT status, source FROM parliament.import_run ORDER BY started_at DESC LIMIT 1"))
            .ShouldBe(["succeeded | http://seimas-standin.test/sip/ forced: members"]);
    }

    [Fact]
    public async Task Forcing_the_sittings_asks_for_every_sitting_list_agenda_and_proceedings_however_old()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();

        // The 17 March sitting is long past the refetch window.
        const string agenda = "p2b.ad_sp_darbotvarke?posedzio_id=99001001";
        responses.Replace(agenda, responses.Text(agenda)
            .Replace("pavadinimas=\"Dėl posėdžio darbotvarkės\"", "pavadinimas=\"Dėl posėdžio darbotvarkės tvirtinimo\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        (await database.ScalarAsync<string>("SELECT title FROM parliament.agenda_item WHERE id = 99010001")).ShouldBe("Dėl posėdžio darbotvarkės");
        import.TakeRequests();

        import.Clock.Advance(TimeSpan.FromMinutes(1));
        var forced = await import.RunAsync(ImportParts.Sittings);

        forced.Status.ShouldBe("succeeded");
        var asked = import.TakeRequests();
        asked.Count(r => r.Contains("p2b.ad_seimo_posedziai?", StringComparison.Ordinal)).ShouldBe(2, "both sessions, the closed one too");
        asked.Count(r => r.Contains("p2b.ad_sp_darbotvarke?", StringComparison.Ordinal)).ShouldBe(4);
        asked.Count(r => r.Contains("p2b.ad_seimo_posedzio_eiga_full?", StringComparison.Ordinal)).ShouldBe(4);
        asked.Count.ShouldBe(15, "no MP list and no vote result: those parts keep their own rules; the committee sittings and their agendas are the sittings' part");
        (await database.ScalarAsync<string>("SELECT title FROM parliament.agenda_item WHERE id = 99010001")).ShouldBe("Dėl posėdžio darbotvarkės tvirtinimo");
        (await CountAsync("raw_document")).ShouldBe(28, "only the changed response is stored again");
    }

    [Fact]
    public async Task Forcing_the_votes_asks_for_every_recorded_result_however_old_and_applies_a_change()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();

        // The 15 September vote is long past the refetch window, and its result is there: the schedule never asks again.
        const string result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
        responses.Replace(result, responses.Text(result).Replace(
            "pavardė=\"Šermukšnytė\" frakcija=\"RAF\" kaip_balsavo=\"Susilaikė\"",
            "pavardė=\"Šermukšnytė\" frakcija=\"RAF\" kaip_balsavo=\"Už\"",
            StringComparison.Ordinal));
        const string choice = "SELECT x.choice FROM parliament.ballot x JOIN parliament.person p ON p.id = x.person_id WHERE x.vote_id = 99100102 AND p.seimas_person_id = 99000012";
        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        (await database.ScalarAsync<string>(choice)).ShouldBe("Abstain");
        import.TakeRequests();

        import.Clock.Advance(TimeSpan.FromMinutes(1));
        var forced = await import.RunAsync(ImportParts.Votes);

        forced.Status.ShouldBe("succeeded");
        var asked = import.TakeRequests();
        asked.Count(r => r.Contains("p2b.ad_sp_balsavimo_rezultatai?", StringComparison.Ordinal)).ShouldBe(7, "every vote with per-MP results; not the consensus one");
        asked.ShouldNotContain(r => r.Contains("p2b.ad_seimo_nariai", StringComparison.Ordinal) || r.Contains("p2b.ad_sp_darbotvarke", StringComparison.Ordinal));
        (await database.ScalarAsync<string>(choice)).ShouldBe("For");
        (await database.ScalarAsync<string>("SELECT position FROM parliament.faction_position WHERE vote_id = 99100102 AND faction_label = 'RAF'")).ShouldBe("For");
        (await database.RowsAsync("SELECT s.voted_with_faction, s.votes_with_faction_position, s.free_votes FROM parliament.mp_stat s JOIN parliament.person p ON p.id = s.person_id WHERE p.seimas_person_id = 99000007"))
            .ShouldBe(["4 | 5 | 1"], "the statistics are recomputed after a forced run that changed something");
    }

    [Fact]
    public async Task Forcing_everything_asks_for_every_request_in_the_first_imports_order_and_changes_nothing_that_did_not_change()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var first = import.TakeRequests();
        var expected = await database.SnapshotAsync();
        import.Clock.Advance(TimeSpan.FromHours(1));

        var forced = await import.RunAsync(ImportParts.All);

        forced.Status.ShouldBe("succeeded");
        forced.Requests.ShouldBe(26);
        forced.Changes.ShouldBe(0, "a body already applied by this parser is not applied again");
        var asked = import.TakeRequests();
        asked.ShouldBe(first.Where(r => r != PastAgenda), "a full re-read as on an empty database: the MPs before the sittings, the sittings before the votes; only a past committee agenda is read once");
        asked.IndexOf("/sip/p2b.ad_seimo_nariai?kadencijos_id=10").ShouldBeLessThan(asked.FindIndex(r => r.Contains("balsavimo_id=", StringComparison.Ordinal)));
        (await database.SnapshotAsync()).ShouldBe(expected);
        (await CountAsync("raw_document")).ShouldBe(27, "an unchanged response is not stored twice");
        (await database.ScalarAsync<string>("SELECT source FROM parliament.import_run ORDER BY started_at DESC LIMIT 1")).ShouldEndWith(" forced: members, sittings, votes");
    }

    [Fact]
    public async Task The_import_is_due_at_once_when_it_never_succeeded_and_hourly_after_a_success_on_a_day_without_sittings()
    {
        await using var import = new ImportHarness(database);
        (await import.IsDueAsync()).ShouldBeTrue();
        (await import.DueAsync()).LastStart.ShouldBeNull();

        await import.RunAsync();
        (await import.DueAsync()).ShouldBe(new ImportDue(false, import.Clock.Now), "not due, and the last start is said");

        import.Clock.Advance(TimeSpan.FromMinutes(59));
        (await import.IsDueAsync()).ShouldBeTrue();
    }

    /// <summary>Design 7.2: the day's TAIS projects create a bill the site does not know and fill only what a known bill lacks.</summary>
    [Fact]
    public async Task The_tais_projects_create_an_unknown_bill_and_fill_only_a_known_bills_missing_title_and_link()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        const string Bills = "SELECT number, title, coalesce(e_seimas_url, '-') FROM parliament.bill ORDER BY number";
        const string Link = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-";
        (await database.RowsAsync(Bills)).ShouldBe(
        [
            $"XVP-0412 | Gyventojų pajamų mokesčio įstatymo pataisa | {Link}XVP-0412",
            $"XVP-0533 | Vietinių rinkliavų įstatymo pataisa | {Link}XVP-0533",
            $"XVP-0618 | Atliekų tvarkymo įstatymo pataisa | {Link}XVP-0618",
        ], "the stand-in's TAIS answer names known bills only, whose agenda title and link stand");

        // A bill the agendas gave without a title or a link; then a later TAIS answer of the day.
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.bill SET e_seimas_url = NULL, title = '' WHERE number = 'XVP-0533' RETURNING 1) SELECT count(*)::int FROM u");
        responses.Replace("p2b.tais_docs", """
            <?xml version="1.0" encoding="UTF-8"?>
            <TAISProjEvents eventsDate="2026-11-12" creationDate="2026-11-12 16:00:00"><Events/><Documents>
              <Document title="Gyventojų pajamų mokesčio įstatymo pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0412(3)" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0412-3"/>
              <Document title="Vietinių rinkliavų įstatymo 3 straipsnio pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0533" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0533-TAIS"/>
              <Document title="Vietos savivaldos įstatymo pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0745" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0745"/>
              <Document title="Miškų įstatymo 2 straipsnio pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0746" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0746-1"/>
              <Document title="Miškų įstatymo 2 ir 4 straipsnių pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0746(2)" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0746-2"/>
              <Document title="" projectRegistrationNo="XVP-0747" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0747"/>
              <Document title="Dėl išgalvoto tvarkos aprašo patvirtinimo" projectRegistrationNo="26-00745" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-26-00745"/>
            </Documents></TAISProjEvents>
            """);
        import.Clock.Advance(TimeSpan.FromHours(1));
        import.TakeRequests();

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldContain("/sip/p2b.tais_docs");
        (await database.RowsAsync(Bills)).ShouldBe(
        [
            $"XVP-0412 | Gyventojų pajamų mokesčio įstatymo pataisa | {Link}XVP-0412",
            $"XVP-0533 | Vietinių rinkliavų įstatymo 3 straipsnio pakeitimo įstatymo projektas | {Link}XVP-0533-TAIS",
            $"XVP-0618 | Atliekų tvarkymo įstatymo pataisa | {Link}XVP-0618",
            $"XVP-0745 | Vietos savivaldos įstatymo pakeitimo įstatymo projektas | {Link}XVP-0745",
            $"XVP-0746 | Miškų įstatymo 2 ir 4 straipsnių pakeitimo įstatymo projektas | {Link}XVP-0746-2",
        ], "a known bill keeps its title and link; a missing one is filled; an unknown bill is created by its highest revision; no title, no bill; another institution's project is skipped");
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.agenda_item i JOIN parliament.bill b ON b.id = i.bill_id WHERE b.number IN ('XVP-0745', 'XVP-0746')"))
            .ShouldBe(0, "TAIS links no agenda item");
    }

    /// <summary>
    /// Design 7.2: the first answer about a bill may hold a later revision alone. The first registration in a later answer corrects the day
    /// kept until then, and nothing moves it later again.
    /// </summary>
    [Fact]
    public async Task An_earlier_registration_corrects_the_day_a_later_revision_gave()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        static string Tais(string time, params (string Number, string Title, string Day)[] rows) => $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <TAISProjEvents eventsDate="2026-11-12" creationDate="2026-11-12 {time}:00"><Events/><Documents>{string.Concat(rows.Select(r => $"""
              <Document title="{r.Title}" projectRegistrationNo="{r.Number}" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0745"><chronology><statusChronology>
                <entry><dateFrom>{r.Day} 00:00:00</dateFrom><operation clsValue="Projektas užregistruotas registre"/><notes>{r.Number}</notes></entry>
              </statusChronology></chronology></Document>
            """))}</Documents></TAISProjEvents>
            """;
        async Task<string> AfterAsync(string body)
        {
            responses.Replace("p2b.tais_docs", body);
            import.Clock.Advance(TimeSpan.FromHours(1));
            (await import.RunAsync()).Status.ShouldBe("succeeded");
            return (await database.RowsAsync("SELECT title, registered_on::text FROM parliament.bill WHERE number = 'XVP-0745'")).Single();
        }

        var second = ("XVP-0745(2)", "Antras variantas", "2026-11-12");
        (await AfterAsync(Tais("16:00", second))).ShouldBe("Antras variantas | 2026-11-12", "all that is known yet");
        (await AfterAsync(Tais("17:00", second, ("XVP-0745", "Pirmas variantas", "2026-09-04")))).ShouldBe("Antras variantas | 2026-09-04");
        (await AfterAsync(Tais("18:00", second))).ShouldBe("Antras variantas | 2026-09-04", "a later day changes nothing");
    }

    [Fact]
    public async Task A_main_committees_conclusion_tais_links_to_a_known_bill_is_noted_once_for_the_conclusions_reader()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        const string Tais = """
            <?xml version="1.0" encoding="UTF-8"?>
            <TAISProjEvents eventsDate="2026-11-12" creationDate="2026-11-12 16:00:00"><Events/><Documents>
              <Document title="Gyventojų pajamų mokesčio įstatymo pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0412(2)" url="https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/SINTETINIS-XVP-0412">
                <Links>
                  <Link typeValue="Projektą lydintis dokumentas"><relatedDoc sort="Pagrindinio komiteto išvada" registrationNo="XVP-0412(2)" itemType="TAK" oid="99AAAA0000000000000000000000041A"/></Link>
                  <Link typeValue="Projektą lydintis dokumentas"><relatedDoc sort="Pagrindinio komiteto papildoma išvada" registrationNo="XVP-0412(3)" itemType="TAK" oid="99aaaa0000000000000000000000041b"/></Link>
                  <Link typeValue="Projektą lydintis dokumentas"><relatedDoc sort="Teisės departamento išvada" registrationNo="XVP-0412(2)" itemType="TAK" oid="99aaaa0000000000000000000000041c"/></Link>
                  <Link typeValue="Projektą lydintis dokumentas"><relatedDoc sort="Pagrindinio komiteto išvada" registrationNo="XVP-0412(2)" itemType="TAK" oid="SINTETINIS-NE-ID"/></Link>
                </Links>
              </Document>
              <Document title="Dėl išgalvoto tvarkos aprašo patvirtinimo" projectRegistrationNo="26-00745">
                <Links><Link><relatedDoc sort="Pagrindinio komiteto išvada" registrationNo="26-00745" itemType="TAK" oid="99aaaa0000000000000000000000074d"/></Link></Links>
              </Document>
            </Documents></TAISProjEvents>
            """;
        responses.Replace("p2b.tais_docs", Tais);
        import.Clock.Advance(TimeSpan.FromHours(1));

        (await import.RunAsync()).Status.ShouldBe("succeeded");
        const string Noted = "SELECT id, bill_number, status, attempts FROM parliament.conclusion_document ORDER BY id";
        (await database.RowsAsync(Noted)).ShouldBe(
        [
            "99aaaa0000000000000000000000041a | XVP-0412 | pending | 0",
            "99aaaa0000000000000000000000041b | XVP-0412 | pending | 0",
        ], "a main committee's conclusion or additional conclusion of a Seimas bill; not another kind, an id that is not one, or another institution's project");

        // The same links in a later answer of the day add nothing.
        responses.Replace("p2b.tais_docs", Tais.Replace("16:00:00", "17:00:00", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.conclusion_document")).ShouldBe(2);
    }

    [Fact]
    public async Task A_status_in_the_tais_projects_is_stored_with_its_day_and_act_and_makes_a_no_decision_on_adoption_the_adoption()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        // One vote on the bill, the open data's own wording and numbers that alone do not make it the adoption.
        var vote = await database.ScalarAsync<long>("SELECT max(v.id) FROM parliament.vote v JOIN parliament.vote_bill l ON l.vote_id = v.id JOIN parliament.bill b ON b.id = l.bill_id WHERE b.number = 'XVP-0618'");
        await database.RowsAsync($"DELETE FROM parliament.vote_bill WHERE vote_id <> {vote} AND bill_id = (SELECT id FROM parliament.bill WHERE number = 'XVP-0618')");
        await database.RowsAsync($"""
            UPDATE parliament.vote SET wording = 'Sprendimas nepriimtas – dėl šio įstatymo priėmimo', kind = 'Other', stage = NULL, "for" = 40, against = 1, abstain = 2,
                held_at = '2026-11-10 10:00:00+00' WHERE id = {vote}
            """);
        const string Tais = """
            <?xml version="1.0" encoding="UTF-8"?>
            <TAISProjEvents eventsDate="2026-11-12" creationDate="2026-11-12 16:00:00"><Events/><Documents>
              <Document title="Atliekų tvarkymo įstatymo pataisa" projectRegistrationNo="XVP-0618(2)" currentStatus="preparedLA">
                <chronology><statusChronology>
                  <entry><dateFrom>2026-09-04 00:00:00</dateFrom><operation clsValue="Projektas užregistruotas registre"/><notes>XVP-0618</notes></entry>
                  <entry><dateFrom>2026-11-10 00:00:00</dateFrom><operation clsValue="Priimtas teisės aktas"/><notes>XV-9901</notes></entry>
                </statusChronology></chronology>
              </Document>
              <Document title="Gyventojų pajamų mokesčio įstatymo pataisa" projectRegistrationNo="XVP-0412">
                <chronology><statusChronology>
                  <entry><dateFrom>2026-11-11 00:00:00</dateFrom><operation clsValue="Projektas atmestas"/><notes>XVP-0412</notes></entry>
                </statusChronology></chronology>
              </Document>
              <Document title="Vietos savivaldos įstatymo pakeitimo įstatymo projektas" projectRegistrationNo="XVP-0745">
                <chronology><statusChronology>
                  <entry><dateFrom>2026-11-12 00:00:00</dateFrom><operation clsValue="Projektas užregistruotas registre"/><notes>XVP-0745</notes></entry>
                </statusChronology></chronology>
              </Document>
            </Documents></TAISProjEvents>
            """;
        responses.Replace("p2b.tais_docs", Tais);
        import.Clock.Advance(TimeSpan.FromHours(1));

        (await import.RunAsync()).Status.ShouldBe("succeeded");
        const string Outcomes = "SELECT b.number, o.outcome, o.decided_on::text, coalesce(o.act_number, '-') FROM parliament.bill_outcome o JOIN parliament.bill b ON b.id = o.bill_id ORDER BY b.number";
        // The registered XVP-0745 has none.
        List<string> stored = ["XVP-0412 | rejected | 2026-11-11 | -", "XVP-0618 | adopted | 2026-11-10 | XV-9901"];
        (await database.RowsAsync(Outcomes)).ShouldBe(stored);
        (await database.RowsAsync($"SELECT kind, stage, adopted_by_status FROM parliament.vote WHERE id = {vote}")).ShouldBe(["StageResult | Adoption | True"]);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.import_change WHERE kind = 'other' AND subject = 'bill-outcome'")).ShouldBe(1);

        // The same statuses in a later answer of the day change nothing.
        responses.Replace("p2b.tais_docs", Tais.Replace("16:00:00", "17:00:00", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Changes.ShouldBe(0);
        (await database.RowsAsync(Outcomes)).ShouldBe(stored);

        // The status known before its vote is read: as if the run above had found none, and the vote came with this one.
        await database.RowsAsync($"UPDATE parliament.vote SET kind = 'Other', stage = NULL, adopted_by_status = false WHERE id = {vote}");
        import.Clock.Advance(TimeSpan.FromMinutes(30));
        var late = await import.RunAsync();
        (late.Status, late.Changes).ShouldBe(("succeeded", 1));
        (await database.RowsAsync($"SELECT kind, stage, adopted_by_status FROM parliament.vote WHERE id = {vote}")).ShouldBe(["StageResult | Adoption | True"]);
        import.Clock.Advance(TimeSpan.FromMinutes(30));
        (await import.RunAsync()).Changes.ShouldBe(0, "marked once");
    }

    [Fact]
    public async Task The_tais_projects_are_asked_for_last_at_most_hourly_and_no_manual_job_forces_them()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        import.TakeRequests()[^2..].ShouldBe(["/sip/p2b.tais_docs", PastAgenda], "after the sittings and their votes; then the agendas of committees' past sittings");

        import.Clock.Advance(TimeSpan.FromMinutes(30));
        await import.RunAsync();
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102"], "not again within the hour");

        import.Clock.Advance(TimeSpan.FromMinutes(1));
        (await import.RunAsync(ImportParts.All)).Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldNotContain("/sip/p2b.tais_docs", "a full re-read forces the chain's parts, not the TAIS projects");

        import.Clock.Advance(TimeSpan.FromMinutes(29));
        await import.RunAsync();
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102", "/sip/p2b.tais_docs"], "an hour after it was last asked for (the events were read by the forced run)");
    }

    [Fact]
    public async Task An_outage_of_the_tais_projects_fails_the_run_only_after_everything_else_is_applied()
    {
        string expected;
        await using (var clean = new ImportHarness(database))
        {
            await clean.RunAsync();
            expected = await database.SnapshotAsync();
        }

        await database.ResetAsync();
        await using var import = new ImportHarness(database);
        import.StandIn.FailWhen = r => r.RequestUri!.AbsolutePath.EndsWith("/p2b.tais_docs", StringComparison.Ordinal);

        var broken = await import.RunAsync();

        broken.Status.ShouldBe("failed");
        broken.Error.ShouldNotBeNull().ShouldContain("p2b.tais_docs");
        (await database.SnapshotAsync()).ShouldBe(expected, "the chain before it is stored and applied, the statistics too");

        import.StandIn.FailWhen = null;
        import.TakeRequests();
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102", "/sip/p2b.tais_docs", PastAgenda], "never applied, so asked for again at once");
    }

    [Fact]
    public async Task Committee_sittings_come_from_their_list_one_per_committee_and_a_sitting_ahead_no_longer_listed_is_gone()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        const string Sittings = """
            SELECT s.seimas_id, b.name, to_char(s.starts_at AT TIME ZONE 'Europe/Vilnius', 'YYYY-MM-DD HH24:MI'), coalesce(s.room, '-'),
                   s.closed, s.remote, s.extraordinary, s.cancelled, s.gone_at IS NOT NULL
            FROM parliament.committee_sitting s JOIN parliament.body b ON b.id = s.body_id ORDER BY s.starts_at, b.name
            """;
        (await database.RowsAsync(Sittings)).ShouldBe(
        [
            "99300002 | Socialinių reikalų ir darbo komitetas | 2026-11-18 09:00 | Nuotoliniu būdu | False | True | False | False | False",
            "99300001 | Biudžeto ir finansų komitetas | 2026-11-18 10:00 | Seimo I rūmai, 315 kab. | False | False | False | False | False",
            "99300003 | Biudžeto ir finansų komitetas | 2026-11-19 15:00 | Seimo I rūmai, 315 kab., III r. 2 a. | True | False | False | False | False",
            "99300003 | Socialinių reikalų ir darbo komitetas | 2026-11-19 15:00 | Seimo I rūmai, 315 kab., III r. 2 a. | True | False | False | False | False",
            "99300004 | Biudžeto ir finansų komitetas | 2026-11-20 10:30 | Seimo I rūmai, 315 kab. | False | False | True | False | False",
            "99300006 | Biudžeto ir finansų komitetas | 2026-11-25 10:00 | Seimo I rūmai, 315 kab. | False | False | False | True | False",
        ], "hearings and a commission's sitting are no committee's; a joint one is each committee's; one more than a week past is not kept");

        const string List = "p2b.ad_seimo_kk_posedziai";
        var all = responses.Text(List);
        var extraordinary = all.Split('\n').Single(l => l.Contains("neeilinis", StringComparison.Ordinal));
        responses.Replace(List, all.Replace(extraordinary, "", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.RowsAsync(Sittings))[4].ShouldEndWith("| True", Case.Sensitive, "a sitting ahead no longer listed is gone");

        responses.Replace(List, all);
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.RowsAsync(Sittings))[4].ShouldEndWith("| False", Case.Sensitive, "listed again, it is back");
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_sitting")).ShouldBe(6);
    }

    [Fact]
    public async Task A_committee_sittings_agenda_enters_the_bills_it_leads_on_that_committees_day_once_and_follows_a_changed_agenda()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        const string Items = """
            SELECT b.name, i.day::text, bill.number, coalesce(i.stage, '-'), i.position, i.source_url, i.gone_at IS NOT NULL
            FROM parliament.committee_item i JOIN parliament.body b ON b.id = i.body_id JOIN parliament.bill bill ON bill.id = i.bill_id
            ORDER BY i.day, b.name, i.first_seen, i.position
            """;
        (await database.RowsAsync(Items)).ShouldBe(
        [
            "Biudžeto ir finansų komitetas | 2026-11-18 | XVP-0412 | consideration | 1 | https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=99300001 | False",
            "Biudžeto ir finansų komitetas | 2026-11-18 | XVP-0533 | consideration | 2 | https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=99300001 | False",
        ], "the main committee's bills only: not an additional committee's, an EU document, a joint sitting's or an agenda not drawn up");
        (await database.RowsAsync("SELECT entered_by IS NULL, rows, added, body FROM parliament.committee_entry")).ShouldBe(
            ["True | 2 | 2 | XVP-0412 | svarstymas | Gyventojų pajamų mokesčio įstatymo pataisa\nXVP-0533 | pasiūlymų svarstymas | Vietinių rinkliavų / įstatymo pataisa"]);
        (await database.ScalarAsync<string>(
            "SELECT b.name FROM parliament.bill bill JOIN parliament.body b ON b.id = bill.lead_committee_id WHERE bill.number = 'XVP-0533'")).ShouldBe("Biudžeto ir finansų komitetas");
        (await database.ScalarAsync<string>(
            "SELECT to_char(ends_at AT TIME ZONE 'Europe/Vilnius', 'HH24:MI') FROM parliament.committee_sitting WHERE seimas_id = 99300001")).ShouldBe("11:45");

        // An hour later the same agendas change nothing: no second save.
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Changes.ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_entry")).ShouldBe(1);

        // The agenda drops a bill, and the social committee's agenda is drawn up.
        const string Budget = "p2b.ad_seimo_kk_pos_darb?posedzio_id=99300001";
        var budget = responses.Text(Budget);
        responses.Replace(Budget, budget.Replace("projekto_nr=\"XVP-0533\"", "projekto_nr=\"\"", StringComparison.Ordinal));
        const string Social = "p2b.ad_seimo_kk_pos_darb?posedzio_id=99300002";
        responses.Replace(Social, responses.Text(Social).Replace(
            "</SeimoKomitetoArKomisijosPosėdžioDarbotvarkė>",
            "<SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas eil_nr=\"1\" projekto_nr=\"XVP-0618\" pavadinimas=\"Atliekų tvarkymo įstatymo pataisa\" stadija=\"pateikimas\" ar_pagrindinis=\"Pagrindinis\"/>\n</SeimoKomitetoArKomisijosPosėdžioDarbotvarkė>",
            StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.RowsAsync(Items)).ShouldBe(
        [
            "Biudžeto ir finansų komitetas | 2026-11-18 | XVP-0412 | consideration | 1 | https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=99300001 | False",
            "Biudžeto ir finansų komitetas | 2026-11-18 | XVP-0533 | consideration | 2 | https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=99300001 | True",
            "Socialinių reikalų ir darbo komitetas | 2026-11-18 | XVP-0618 | presentation | 1 | https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=99300002 | False",
        ]);
    }

    /// <summary>Design 8.32.2, "The bills a committee has had".</summary>
    [Fact]
    public async Task The_agenda_of_a_sitting_that_is_over_is_read_once_and_tells_which_committees_had_its_bills()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        await database.ScalarAsync<int>("WITH u AS (UPDATE parliament.bill SET lead_committee_id = NULL RETURNING 1) SELECT count(*)::int FROM u");
        const string Had = """
            SELECT bill.number, b.name, c.main, to_char(c.sitting_at AT TIME ZONE 'Europe/Vilnius', 'YYYY-MM-DD')
            FROM parliament.bill_committee c JOIN parliament.body b ON b.id = c.body_id JOIN parliament.bill bill ON bill.id = c.bill_id ORDER BY bill.number, b.name
            """;

        import.Clock.Advance(TimeSpan.FromDays(9));
        import.TakeRequests();
        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.RowsAsync(Had)).ShouldBe(
        [
            "XVP-0412 | Biudžeto ir finansų komitetas | True | 2026-11-18",
            "XVP-0533 | Biudžeto ir finansų komitetas | True | 2026-11-18",
            "XVP-0618 | Biudžeto ir finansų komitetas | False | 2026-11-19",
            "XVP-0618 | Socialinių reikalų ir darbo komitetas | False | 2026-11-19",
        ], "an additional committee's bills too and a joint sitting's, of each its latest day; none of a called off sitting");
        (await database.RowsAsync("SELECT number FROM parliament.bill WHERE lead_committee_id IS NOT NULL ORDER BY number")).ShouldBe(["XVP-0412", "XVP-0533"], "the main committee only");

        import.Clock.Advance(TimeSpan.FromHours(1));
        import.TakeRequests();
        (await import.RunAsync()).Changes.ShouldBe(0);
        import.TakeRequests().ShouldNotContain(r => r.Contains("kk_pos_darb", StringComparison.Ordinal), "each once after its day");
    }

    /// <summary>The services that never give one agenda, or give an answer that cannot be read for it, hold up neither the others nor the run.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Past_agendas_that_cannot_be_read_wait_a_day_behind_the_others(bool unavailable)
    {
        var responses = StandInFixture.Responses();
        const string List = "p2b.ad_seimo_kk_posedziai", Agenda = "p2b.ad_seimo_kk_pos_darb?posedzio_id=";

        // Three newer than the one that can be read: 99300008 is of 2026-10-01.
        const string Past = "<SeimoKomitetoArKomisijosPosėdis posėdžio_id=\"99300008\"";
        responses.Replace(List, responses.Text(List).Replace(Past, string.Concat(Enumerable.Range(1, 3).Select(n =>
            $"<SeimoKomitetoArKomisijosPosėdis posėdžio_id=\"9930010{n}\" pavadinimas=\"Biudžeto ir finansų komiteto posėdis\" laikas=\"2026-10-0{n + 1} 10:00:00\" patalpa=\"\" vieta=\"\" pirmininkas=\"\" sekretorius=\"\"/>\n")) + Past, StringComparison.Ordinal));
        string Of(long sitting) => responses.Text(Agenda + "99300001").Replace("99300001", sitting.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        responses.Replace(Agenda + "99300008", Of(99300008));
        for (var n = 1; n <= 3; n++)
        {
            responses.Replace(Agenda + "9930010" + n, Of(99300999));
        }

        await using var import = new ImportHarness(database, responses);
        import.StandIn.FailWhen = r => unavailable && r.RequestUri!.Query.Contains("9930010", StringComparison.Ordinal);
        List<string> Asked() => [.. import.TakeRequests().Where(r => r.Contains("kk_pos_darb", StringComparison.Ordinal)).Select(r => r[(r.LastIndexOf('=') + 1)..]).Distinct().Where(id => id is "99300008" || id.StartsWith("9930010", StringComparison.Ordinal))];

        (await import.RunAsync()).Status.ShouldBe("succeeded");
        Asked().ShouldBe(["99300103", "99300102", "99300101"], "after three the rest wait for the next run");

        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        Asked().ShouldBe(["99300008"]);
        (await database.RowsAsync("SELECT seimas_id::text FROM parliament.past_committee_sitting WHERE read_at IS NOT NULL")).ShouldBe(["99300008"]);

        import.Clock.Advance(TimeSpan.FromHours(1));
        await import.RunAsync();
        Asked().ShouldBeEmpty();

        import.StandIn.FailWhen = null;
        for (var n = 1; n <= 3; n++)
        {
            responses.Replace(Agenda + "9930010" + n, Of(99300100 + n));
        }

        import.Clock.Advance(TimeSpan.FromHours(23));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        Asked().Order().ShouldBe(["99300101", "99300102", "99300103"]);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.past_committee_sitting WHERE read_at IS NOT NULL AND failed_at IS NULL")).ShouldBe(4);
    }

    [Fact]
    public async Task A_called_off_committee_sitting_takes_its_bills_off_that_committees_day()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        const string List = "p2b.ad_seimo_kk_posedziai";
        responses.Replace(List, responses.Text(List).Replace(
            "pavadinimas=\"Biudžeto ir finansų komiteto posėdis\" laikas=\"2026-11-18 10:00:00\"",
            "pavadinimas=\"Biudžeto ir finansų komiteto posėdis (ATŠAUKTA)\" laikas=\"2026-11-18 10:00:00\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(1));

        (await import.RunAsync()).Status.ShouldBe("succeeded");

        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_item WHERE gone_at IS NULL")).ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_entry")).ShouldBe(2);
    }
}
