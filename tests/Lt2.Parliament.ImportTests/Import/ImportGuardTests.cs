using System.Text.RegularExpressions;
using Lt2.Parliament.ImportTests.StandIn;
using Lt2.SeimasStandIn;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>
/// Design 7.2: an answer that cannot be applied as it stands neither loses data for good nor stops everything behind it. A
/// ballot row of an MP the MP list does not hold yet waits for the list to be read again; an unreadable sitting's or vote's
/// answer is passed over and fails the run at its end; an MP list or events answer whose shape changed changes nothing.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed partial class ImportGuardTests(ImportDatabase database) : IAsyncLifetime
{
    private const string Members = "p2b.ad_seimo_nariai?kadencijos_id=10";
    private const string Result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100102";
    private const string RasaBallot = "SELECT count(*) FROM parliament.ballot x JOIN parliament.person p ON p.id = x.person_id WHERE x.vote_id = 99100102 AND p.seimas_person_id = 99000014";

    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [GeneratedRegex("""\s*<SeimoNarys asmens_id="99000014".*?</SeimoNarys>""", RegexOptions.Singleline)]
    private static partial Regex RasaRecord();

    private static string WithoutRasa(string members)
    {
        var without = RasaRecord().Replace(members, "");
        without.ShouldNotBe(members);
        return without;
    }

    private Task<long> UnparsedAsync(string request) =>
        database.ScalarAsync<long>($"SELECT count(*) FROM parliament.fetch_state WHERE parsed_at IS NULL AND request = '{request}'");

    [Fact]
    public async Task A_ballot_of_an_mp_not_yet_in_the_mp_list_is_applied_once_the_list_is_read_again_on_the_next_run()
    {
        string expected;
        await using (var clean = new ImportHarness(database))
        {
            await clean.RunAsync();
            expected = await database.SnapshotAsync();
        }

        await database.ResetAsync();
        var responses = StandInFixture.Responses();
        var members = responses.Text(Members);
        responses.Replace(Members, WithoutRasa(members));
        await using var import = new ImportHarness(database, responses);
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.ScalarAsync<long>(RasaBallot)).ShouldBe(0);
        (await UnparsedAsync(Result)).ShouldBe(1, "the result waits for the MP list");

        // The MP list lists her a little later the same day; it was read under a day ago, and is read again all the same.
        responses.Replace(Members, members);
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        import.TakeRequests();
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        var asked = import.TakeRequests();
        asked.ShouldContain("/sip/" + Members);
        asked.ShouldContain("/sip/" + Result);
        (await database.ScalarAsync<long>(RasaBallot)).ShouldBe(1);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.fetch_state WHERE parsed_at IS NULL")).ShouldBe(0);
        (await database.SnapshotAsync()).ShouldBe(expected, "as if she had been listed from the start");

        // Then the daily rule again, and nothing changes.
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        var again = await import.RunAsync();
        again.Changes.ShouldBe(0);
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102"]);
    }

    [Fact]
    public async Task A_ballot_row_that_still_matches_no_mp_after_the_list_was_read_again_is_skipped_and_the_result_parsed()
    {
        var responses = StandInFixture.Responses();
        responses.Replace(Members, WithoutRasa(responses.Text(Members)));
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        (await UnparsedAsync(Result)).ShouldBe(1);

        import.Clock.Advance(TimeSpan.FromMinutes(15));
        import.TakeRequests();
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        import.TakeRequests().ShouldContain("/sip/" + Members);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.fetch_state WHERE parsed_at IS NULL")).ShouldBe(0, "no endless loop");
        var settled = await database.SnapshotAsync();

        import.Clock.Advance(TimeSpan.FromMinutes(15));
        var again = await import.RunAsync();
        again.Changes.ShouldBe(0);
        import.TakeRequests().ShouldBe(["/sip/p2b.ad_seimo_posedziai?sesijos_id=99000102"], "neither the MP list nor the result is asked for again");
        (await database.SnapshotAsync()).ShouldBe(settled);
    }

    [Fact]
    public async Task An_unreadable_sittings_or_votes_answer_is_passed_over_the_rest_is_read_and_the_run_fails_at_its_end()
    {
        string expected;
        await using (var clean = new ImportHarness(database))
        {
            await clean.RunAsync();
            expected = await database.SnapshotAsync();
        }

        await database.ResetAsync();
        var responses = StandInFixture.Responses();
        const string proceedings = "p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001002";
        const string result = "p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100006";
        var goodProceedings = responses.Text(proceedings);
        var goodResult = responses.Text(result);
        responses.Replace(proceedings, goodProceedings.Replace("bals_id=\"99100004\"", "bals_id=\"x\"", StringComparison.Ordinal));
        responses.Replace(result, goodResult.Replace("balsavimo_id=\"99100006\"", "balsavimo_id=\"99100007\"", StringComparison.Ordinal));
        await using var import = new ImportHarness(database, responses);

        var broken = await import.RunAsync();

        broken.Status.ShouldBe("failed");
        broken.Error.ShouldNotBeNull().ShouldContain(proceedings);
        broken.Error.ShouldContain(result);
        var asked = import.TakeRequests();
        asked.ShouldContain("/sip/p2b.ad_seimo_posedzio_eiga_full?posedzio_id=99001003", "the sittings after it are read");
        asked.ShouldContain("/sip/p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=99100005", "the votes after it are read");
        asked.ShouldContain("/sip/p2b.ad_seimo_kk_posedziai");
        asked.ShouldContain("/sip/p2b.tais_docs");
        (await database.ScalarAsync<bool>("SELECT has_result FROM parliament.vote WHERE id = 99100005")).ShouldBeTrue();
        (await database.ScalarAsync<bool>("SELECT has_result FROM parliament.vote WHERE id = 99100006")).ShouldBeFalse();
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_sitting")).ShouldBe(6);
        (await UnparsedAsync(proceedings)).ShouldBe(1);
        (await UnparsedAsync(result)).ShouldBe(1);

        // The public log shows the run failed, not cut off, with what it brought (it carries no error text at all).
        var run = (await import.ImportLogAsync(new DateOnly(2026, 11, 12))).Runs.Single();
        run.Status.ShouldBe("failed");
        run.Interrupted.ShouldBeFalse();
        run.Brought.ShouldContain(c => c.Kind == "vote-result");

        // Asked for again on the next run, and once readable, applied.
        responses.Replace(proceedings, goodProceedings);
        responses.Replace(result, goodResult);
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.SnapshotAsync()).ShouldBe(expected);
    }

    [Fact]
    public async Task An_mp_list_without_any_mp_membership_or_contact_changes_nothing_and_fails_the_run()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        var before = await database.SnapshotAsync();
        var members = responses.Text(Members);

        string[] broken =
        [
            members.Replace("<Pareigos ", "<Pareigybė ", StringComparison.Ordinal),
            members.Replace("<Kontaktai ", "<Kontaktas ", StringComparison.Ordinal),
            StandInResponses.EmptyDocument,
        ];
        foreach (var answer in broken)
        {
            answer.ShouldNotBe(members);
            responses.Replace(Members, answer);
            import.Clock.Advance(TimeSpan.FromHours(25));
            var outcome = await import.RunAsync();
            outcome.Status.ShouldBe("failed");
            outcome.Error.ShouldNotBeNull().ShouldContain("The MP list of term 10");
            (await database.SnapshotAsync()).ShouldBe(before);
        }

        responses.Replace(Members, members);
        import.Clock.Advance(TimeSpan.FromHours(25));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.SnapshotAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task A_committee_sittings_answer_of_another_shape_marks_no_sitting_gone_while_a_well_formed_empty_one_does()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        const string List = "p2b.ad_seimo_kk_posedziai";
        const string Gone = "SELECT count(*) FROM parliament.committee_sitting WHERE gone_at IS NOT NULL";

        responses.Replace(List, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Klaida pranešimas=\"Paslauga laikinai neveikia\"/>\n");
        import.Clock.Advance(TimeSpan.FromHours(1));
        var outcome = await import.RunAsync();
        outcome.Status.ShouldBe("failed");
        outcome.Error.ShouldNotBeNull().ShouldContain("SeimoInformacija");
        (await database.ScalarAsync<long>(Gone)).ShouldBe(0);

        // The list of the right kind, with no sitting.
        responses.Replace(List, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<SeimoInformacija pavadinimas=\"Seimo komitetų ir komisijų posėdžiai\"/>\n");
        import.Clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync()).Status.ShouldBe("succeeded");
        (await database.ScalarAsync<long>(Gone)).ShouldBe(6);
    }

    [Fact]
    public async Task A_committee_agenda_for_another_sitting_is_noted_and_passed_over_and_the_other_agendas_are_read()
    {
        var responses = StandInFixture.Responses();
        const string Agenda = "p2b.ad_seimo_kk_pos_darb?posedzio_id=99300001";
        responses.Replace(Agenda, responses.Text(Agenda).Replace("posėdžio_id=\"99300001\"", "posėdžio_id=\"99300009\"", StringComparison.Ordinal));
        await using var import = new ImportHarness(database, responses);

        var outcome = await import.RunAsync();

        outcome.Status.ShouldBe("failed");
        outcome.Error.ShouldNotBeNull().ShouldContain(Agenda);
        import.TakeRequests().ShouldContain("/sip/p2b.ad_seimo_kk_pos_darb?posedzio_id=99300004");
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.committee_item")).ShouldBe(0, "the day waits for its agenda");
    }
}
