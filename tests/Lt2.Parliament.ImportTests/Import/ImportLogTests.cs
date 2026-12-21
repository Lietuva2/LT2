using Lt2.Parliament.ImportTests.StandIn;

namespace Lt2.Parliament.ImportTests.Import;

/// <summary>
/// Design 7.2, "What each run brought": every run notes, with the changes it saves, what they mean to a reader (a sitting that
/// started, agenda items added or taken off, votes and their results, bills, speeches, the MP list), and the public log reads
/// a Vilnius day's runs with them, newest first.
/// </summary>
[Collection(ImportDatabaseGroup.Name)]
public sealed class ImportLogTests(ImportDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 11, 12); // the harness clock's day

    public async ValueTask InitializeAsync() => await database.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static ImportLogChange Kind(ImportLogRun run, string kind) => run.Brought.Single(c => c.Kind == kind);

    [Fact]
    public async Task The_first_run_notes_what_it_brought_and_a_second_run_over_the_same_answers_notes_nothing()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        await import.RunAsync();

        var log = await import.ImportLogAsync(Day);

        log.Day.ShouldBe(Day);
        log.Previous.ShouldBeNull();
        log.Next.ShouldBeNull();
        log.Runs.Count.ShouldBe(2);
        var (second, first) = (log.Runs[0], log.Runs[1]);
        second.StartedAt.ShouldBeGreaterThan(first.StartedAt, "newest first");

        first.Status.ShouldBe("succeeded");
        first.Requests.ShouldBe(26);
        first.ChangedAnswers.ShouldBe(26, "every answer is the first of its request");
        first.Brought.Select(c => c.Kind).ShouldBe(
            ["sitting-started", "sitting-ended", "sitting-listed", "agenda-added", "vote-added", "vote-result", "bill-added", "speeches", "members", "other"],
            "the sittings, their agendas, the votes, the bills, the rest");
        Kind(first, "sitting-listed").Count.ShouldBe(4);
        Kind(first, "bill-added").Items.Select(i => i.Bill!.Number).ShouldBe(["XVP-0412", "XVP-0533", "XVP-0618"]);
        Kind(first, "vote-added").Count.ShouldBe(8);
        Kind(first, "vote-added").Items.Count.ShouldBe(8);
        Kind(first, "vote-added").Items.ShouldAllBe(i => i.Vote != null);
        Kind(first, "vote-result").Count.ShouldBe(
            (int)await database.ScalarAsync<long>("SELECT count(*) FROM parliament.vote WHERE has_result"), "each result read once");
        Kind(first, "agenda-added").Items.Sum(i => i.Count).ShouldBe(
            (int)await database.ScalarAsync<long>("SELECT count(*) FROM parliament.agenda_item WHERE listed"));
        Kind(first, "agenda-added").Items.ShouldAllBe(i => i.Sitting != null && i.Sitting.Number != null);
        Kind(first, "members").Count.ShouldBeGreaterThan(0);
        Kind(first, "members").Items.ShouldBeEmpty("a count only");
        var speeches = Kind(first, "speeches");
        speeches.Items.ShouldNotBeEmpty();
        speeches.Items.ShouldAllBe(i => i.Topic != null && i.Topic.Title != "" && i.Vote == null && i.Bill == null, "the agenda items, without links");
        Kind(first, "other").Items.ShouldNotBeEmpty();
        Kind(first, "other").Items.Sum(i => i.Count).ShouldBe(Kind(first, "other").Count, "each counted by the kind of record it changed");
        Kind(first, "other").Items.ShouldAllBe(i => i.Record != null);

        second.ChangedAnswers.ShouldBe(0);
        second.Changes.ShouldBe(0);
        second.Brought.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_answer_made_at_another_second_with_the_same_data_is_not_stored_or_parsed_again()
    {
        var responses = StandInFixture.Responses();
        const string terms = "p2b.ad_seimo_kadencijos";
        var text = responses.Text(terms);
        string Stamped(string at) => text.Replace("<SeimoInformacija>", $"<SeimoInformacija suformavimo_laikas=\"{at}\">", StringComparison.Ordinal);
        responses.Replace(terms, Stamped("2026-11-12 09:00:01"));
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();
        var stored = await database.ScalarAsync<long>("SELECT count(*) FROM parliament.raw_document");

        responses.Replace(terms, Stamped("2026-11-13 10:00:02"));
        import.Clock.Advance(TimeSpan.FromHours(25)); // the terms are read again daily
        await import.RunAsync();

        var run = (await import.ImportLogAsync(Day.AddDays(1))).Runs.ShouldHaveSingleItem();
        run.Requests.ShouldBeGreaterThan(0);
        run.ChangedAnswers.ShouldBe(0);
        run.Changes.ShouldBe(0);
        (await database.ScalarAsync<long>("SELECT count(*) FROM parliament.raw_document")).ShouldBe(stored);
    }

    [Fact]
    public async Task A_changed_mp_list_is_noted_as_members_only_and_the_days_around_link_each_other()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        await import.RunAsync();

        const string members = "p2b.ad_seimo_nariai?kadencijos_id=10";
        responses.Replace(members, responses.Text(members).Replace(
            "reikšmė=\"pavyzdys.jonas.petraitis@lrs.lt\"", "reikšmė=\"pavyzdys.j.petraitis@lrs.lt\"", StringComparison.Ordinal));
        import.Clock.Advance(TimeSpan.FromHours(25));
        await import.RunAsync();

        var later = await import.ImportLogAsync(Day.AddDays(1));
        var run = later.Runs.ShouldHaveSingleItem();
        run.ChangedAnswers.ShouldBe(1);
        run.Brought.Select(c => c.Kind).ShouldBe(["members"]);
        later.Previous.ShouldBe(Day);
        later.Next.ShouldBeNull();
        (await import.ImportLogAsync(Day)).Next.ShouldBe(Day.AddDays(1));
        (await import.ImportLogAsync(Day.AddDays(5))).Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_from_before_runs_noted_what_they_brought_says_so_with_its_changed_rows()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        await database.RowsAsync("UPDATE parliament.import_run SET changed_answers = NULL; DELETE FROM parliament.import_change;");

        var run = (await import.ImportLogAsync(Day)).Runs.ShouldHaveSingleItem();

        run.ChangedAnswers.ShouldBeNull();
        run.Changes.ShouldBeGreaterThan(0);
        run.Brought.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_item_the_agenda_stops_listing_is_noted_as_taken_off_its_sitting()
    {
        var responses = StandInFixture.Responses();
        await using var import = new ImportHarness(database, responses);
        import.Clock.Now = new DateTimeOffset(2026, 9, 15, 9, 0, 0, TimeSpan.Zero); // the sitting's agenda is still read again
        await import.RunAsync();

        const string agenda = "p2b.ad_sp_darbotvarke?posedzio_id=99001101";
        var text = responses.Text(agenda);
        var open = text.IndexOf("<DarbotvarkėsKlausimas numeris=\"2\"", StringComparison.Ordinal);
        var close = text.IndexOf("</DarbotvarkėsKlausimas>", open, StringComparison.Ordinal) + "</DarbotvarkėsKlausimas>".Length;
        open.ShouldBeGreaterThan(0);
        responses.Replace(agenda, text.Remove(open, close - open));
        import.Clock.Advance(TimeSpan.FromMinutes(15));
        await import.RunAsync();

        var run = (await import.ImportLogAsync(new DateOnly(2026, 9, 15))).Runs[0];
        var removed = Kind(run, "agenda-removed").Items.ShouldHaveSingleItem();
        removed.Count.ShouldBe(1);
        removed.Sitting!.Id.ShouldBe(99001101);
    }

    [Fact]
    public async Task An_agenda_entered_and_a_debates_summaries_saved_that_day_are_the_days_entries_newest_first_and_never_say_who()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        // The committee day the import entered from the stand-in's agenda is not this test's.
        await database.RowsAsync("""
            DELETE FROM parliament.committee_entry;
            INSERT INTO parliament.agenda_entry (id, planned_date, source_url, body, entered_at, entered_by, rows, added, changed, removed, created_bills)
            VALUES (gen_random_uuid(), DATE '2026-11-13', 'https://e-seimas.lrs.lt/pavyzdys', 'XVP-0412 | svarstymas | Pataisa',
                    TIMESTAMPTZ '2026-11-12 05:10Z', gen_random_uuid(), 7, 2, 1, 0, 0);
            INSERT INTO parliament.debate (agenda_item_id, stenogram_url, source, written_at, written_by)
            SELECT i.id, NULL, 'ai', TIMESTAMPTZ '2026-11-12 13:20Z', gen_random_uuid()
            FROM parliament.agenda_item i JOIN parliament.vote v ON v.agenda_item_id = i.id WHERE v.id = 99100002;
            INSERT INTO parliament.agenda_entry (id, planned_date, source_url, body, entered_at, entered_by, rows, added, changed, removed, created_bills)
            VALUES (gen_random_uuid(), DATE '2026-11-14', 'https://e-seimas.lrs.lt/pavyzdys', 'x', TIMESTAMPTZ '2026-11-12 22:30Z', gen_random_uuid(), 1, 1, 0, 0, 0);
            """);

        var log = await import.ImportLogAsync(Day);

        log.Entries.Select(e => e.Kind).ShouldBe(["debate-summaries", "agenda-entered"], "newest first; 00:30 on the 13th Vilnius time is the next day");
        var debate = log.Entries[0];
        debate.Vote!.Id.ShouldBeOneOf(
            (await database.RowsAsync("SELECT v.id FROM parliament.vote v JOIN parliament.vote w ON w.agenda_item_id = v.agenda_item_id WHERE w.id = 99100002"))
                .Select(long.Parse).ToArray());
        debate.Source.ShouldBe("ai");
        var agenda = log.Entries[1];
        agenda.Day.ShouldBe(new DateOnly(2026, 11, 13));
        agenda.Agenda.ShouldBe(new ImportLogAgenda(7, 2, 1, 0, 0));
        (await import.ImportLogAsync(Day.AddDays(1))).Entries.ShouldHaveSingleItem().Day.ShouldBe(new DateOnly(2026, 11, 14));
    }

    [Fact]
    public async Task A_committees_day_entered_is_an_entry_with_the_committee_as_it_is_named_now()
    {
        await using var import = new ImportHarness(database);
        await import.RunAsync();
        var committee = (await database.RowsAsync("SELECT slug || '|' || name FROM parliament.body WHERE kind = 'Committee' ORDER BY slug LIMIT 1"))
            .ShouldHaveSingleItem().Split('|');
        // The committee day the import entered from the stand-in's agenda is not this test's.
        await database.RowsAsync($"""
            DELETE FROM parliament.committee_entry;
            INSERT INTO parliament.committee_entry (id, body_id, day, source_url, body, entered_at, entered_by, rows, added, changed, removed, created_bills)
            SELECT gen_random_uuid(), b.id, DATE '2026-11-18', 'https://www.lrs.lt/pavyzdys', 'XVP-0412 | svarstymas | Pataisa',
                   TIMESTAMPTZ '2026-11-12 06:00Z', gen_random_uuid(), 3, 3, 0, 0, 1
            FROM parliament.body b WHERE b.slug = '{committee[0]}';
            """);

        var entry = (await import.ImportLogAsync(Day)).Entries.ShouldHaveSingleItem();

        entry.Kind.ShouldBe("committee-agenda-entered");
        entry.Day.ShouldBe(new DateOnly(2026, 11, 18));
        entry.Committee.ShouldBe(new CommitteeRef(committee[0], committee[1]));
        entry.Agenda.ShouldBe(new ImportLogAgenda(3, 3, 0, 0, 1));
    }
}
