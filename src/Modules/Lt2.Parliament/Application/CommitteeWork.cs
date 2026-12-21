using System.Globalization;
using System.Text.Json;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Lt2.Parliament.Application;

/// <summary>
/// <see cref="ICommitteeWork"/> and <see cref="ICommitteeReads"/> (design 8.32.2 to 8.32.4). The committee, the day, the
/// addresses and the lines are checked here for every caller (<see cref="CommitteeEntryRules"/>, <see cref="AgendaEntryRules"/>).
/// A committee day's save takes that day's advisory lock, applies the list to that committee's day only, creates the bills the
/// site does not know, makes the committee each listed bill's main committee, keeps the text in <c>committee_entry</c> and
/// writes the audit entry in the same transaction.
/// </summary>
internal sealed class CommitteeWork(IDbContextFactory<ParliamentDb> contexts, IAuditLog audit, TimeProvider clock) : ICommitteeWork, ICommitteeReads
{
    public async Task<IReadOnlyList<CommitteeRef>> CommitteesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await BodiesAsync(db, cancellationToken)).Values.OrderBy(c => c.Name, StringComparer.CurrentCulture).Select(Ref).ToList();
    }

    public async Task<IReadOnlyList<EnteredCommitteeDay>> EnteredDaysAsync(CancellationToken cancellationToken)
    {
        var since = VilniusTime.Today(clock).AddDays(-CommitteeEntryRules.DaysBack);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var committees = await BodiesAsync(db, cancellationToken);
        var rows = await (from i in db.CommitteeItems.AsNoTracking()
                          join b in db.Bills on i.BillId equals b.Id
                          where i.GoneAt == null && i.Day >= since
                          select new { i.BodyId, i.Day, i.Position, b.Number }).ToListAsync(cancellationToken);
        var saves = await db.CommitteeEntries.AsNoTracking()
            .Where(e => e.Day >= since)
            .Select(e => new { e.BodyId, e.Day, e.EnteredAt, e.SourceUrl })
            .ToListAsync(cancellationToken);
        var last = saves.GroupBy(s => (s.BodyId, s.Day)).ToDictionary(g => g.Key, g => g.MaxBy(s => s.EnteredAt)!);
        return rows
            .Where(r => committees.ContainsKey(r.BodyId))
            .GroupBy(r => (r.BodyId, r.Day))
            .OrderBy(g => g.Key.Day).ThenBy(g => committees[g.Key.BodyId].Name, StringComparer.CurrentCulture)
            .Select(g =>
            {
                var save = last.GetValueOrDefault(g.Key);
                return new EnteredCommitteeDay(
                    Ref(committees[g.Key.BodyId]), g.Key.Day, g.OrderBy(r => r.Position).Select(r => r.Number).ToList(), save?.EnteredAt, save?.SourceUrl);
            })
            .ToList();
    }

    public async Task<Result<CommitteeEntryOutcome>> PreviewAsync(string committee, DateOnly day, string sourceUrl, string lines, CancellationToken cancellationToken)
    {
        if (Check(day, sourceUrl, lines) is { } refused)
        {
            return refused;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await CommitteeAsync(db, committee, cancellationToken) is not { } body)
        {
            return Error.Validation(CommitteeWorkProblems.Committee, "committee");
        }

        var source = AgendaEntryRules.Source(sourceUrl)!;
        var parse = AgendaEntryRules.Parse(lines);
        var current = await EnteredAsync(db, body.Id, day, tracked: false, cancellationToken);
        var diff = AgendaEntryRules.Diff(current.Select(r => new EnteredRow(r.Number, r.Item.Stage)).ToList(), parse.Lines);
        var known = await KnownAsync(db, parse.Lines, cancellationToken);
        return Outcome(body, day, source, saved: false, diff, known, [], parse.Refused);
    }

    public async Task<Result<CommitteeEntryOutcome>> SaveAsync(
        string committee, DateOnly day, string sourceUrl, string lines, StaffActor staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staff);
        if (Check(day, sourceUrl, lines) is { } refused)
        {
            return refused;
        }

        var parse = AgendaEntryRules.Parse(lines);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await CommitteeAsync(db, committee, cancellationToken) is not { } body)
        {
            return Error.Validation(CommitteeWorkProblems.Committee, "committee");
        }

        if (parse.Refused.Count > 0)
        {
            return Error.Validation(CommitteeWorkProblems.Lines, "lines");
        }

        var source = AgendaEntryRules.Source(sourceUrl)!;
        return (await SaveDayAsync(db, body, day, source, lines, parse, staff, onlyWhenChanged: false, cancellationToken))!;
    }

    /// <summary>
    /// Design 8.32.2, "Read by the server": a committee's day as the committee sittings' agendas give it, saved as staff save
    /// one (the lines, the bills the site does not know, the main committee, <c>committee_entry</c>, the audit entry) with no
    /// staff member; nothing is saved when the day already holds those bills with those stages. Returns how many bills it
    /// added, changed or took off. Lines the rules refuse are left out.
    /// </summary>
    internal async Task<int> SaveReadAsync(Guid bodyId, DateOnly day, string sourceUrl, string lines, CancellationToken cancellationToken)
    {
        if (!CommitteeEntryRules.DayAccepted(day, VilniusTime.Today(clock)) || AgendaEntryRules.Source(sourceUrl) is not { } source)
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await db.Bodies.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bodyId && b.Kind == BodyKind.Committee, cancellationToken) is not { } body)
        {
            return 0;
        }

        var parse = AgendaEntryRules.Parse(lines);
        var outcome = await SaveDayAsync(db, body, day, source, lines, parse, staff: null, onlyWhenChanged: true, cancellationToken);
        return outcome is null ? 0 : outcome.Bills.Count(b => b.Change != AgendaEntryChanges.Unchanged) + outcome.Removed.Count;
    }

    /// <summary>
    /// Applies a committee day's checked lines under the day's advisory lock (design 8.32.2), staff's or the server's; returns
    /// null without saving when <paramref name="onlyWhenChanged"/> and the day already holds the list.
    /// </summary>
    private async Task<CommitteeEntryOutcome?> SaveDayAsync(
        ParliamentDb db, Body body, DateOnly day, string source, string lines, EntryParse parse, StaffActor? staff, bool onlyWhenChanged,
        CancellationToken cancellationToken)
    {
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Saves of one committee day take turns: each reads the day's rows only after the one before it has committed.
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))",
            [new NpgsqlParameter("key", "lt2.committee-entry:" + body.Id.ToString("N") + ":" + dayText)],
            cancellationToken);
        var current = await EnteredAsync(db, body.Id, day, tracked: true, cancellationToken);
        var diff = AgendaEntryRules.Diff(current.Select(r => new EnteredRow(r.Number, r.Item.Stage)).ToList(), parse.Lines);
        if (onlyWhenChanged && diff.Removed.Count == 0 && diff.Bills.All(b => b.Change == AgendaEntryChanges.Unchanged))
        {
            return null;
        }

        var known = await KnownAsync(db, parse.Lines, cancellationToken);
        var now = clock.GetUtcNow();

        // A bill the site does not know is created from its line, as in 8.4; a bill the import made meanwhile stands.
        var created = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in parse.Lines.Where(l => !known.Contains(l.Number)))
        {
            var id = Ids.New(clock);
            var inserted = await db.Database.ExecuteSqlAsync(
                $"INSERT INTO parliament.bill (id, number, title, e_seimas_url) VALUES ({id}, {line.Number}, {line.Title}, NULL) ON CONFLICT (number) DO NOTHING",
                cancellationToken);
            if (inserted == 1)
            {
                created.Add(line.Number);
            }
        }

        var numbers = parse.Lines.Select(l => l.Number).ToList();
        var billIds = await db.Bills.AsNoTracking().Where(b => numbers.Contains(b.Number)).ToDictionaryAsync(b => b.Number, b => b.Id, cancellationToken);
        var entry = new CommitteeEntry
        {
            Id = Ids.New(clock),
            BodyId = body.Id,
            Day = day,
            SourceUrl = source,
            Body = lines,
            EnteredAt = now,
            EnteredBy = staff?.UserId,
            Rows = parse.Lines.Count,
            Added = diff.Count(AgendaEntryChanges.Added),
            Changed = diff.Count(AgendaEntryChanges.StageChanged),
            Removed = diff.Removed.Count,
            CreatedBills = created.Count,
        };
        db.CommitteeEntries.Add(entry);

        var rowOf = current.GroupBy(r => r.Number, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Item, StringComparer.Ordinal);
        foreach (var change in diff.Bills)
        {
            var line = change.Line;
            if (change.Change == AgendaEntryChanges.Unchanged)
            {
                var row = rowOf[line.Number];
                row.SourceUrl = source;
                row.Position = line.Line;
                continue;
            }

            if (change.Change == AgendaEntryChanges.StageChanged)
            {
                rowOf[line.Number].GoneAt = now;
            }

            db.CommitteeItems.Add(new CommitteeItem
            {
                Id = Ids.New(clock),
                BodyId = body.Id,
                Day = day,
                BillId = billIds[line.Number],
                Stage = line.Stage,
                Position = line.Line,
                SourceUrl = source,
                EntryId = entry.Id,
                FirstSeen = now,
            });
        }

        foreach (var number in diff.Removed)
        {
            foreach (var row in current.Where(r => r.Number == number))
            {
                row.Item.GoneAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // The latest entry decides each listed bill's main committee (design 8.32.2).
        var ids = billIds.Values.ToList();
        await db.Bills.Where(b => ids.Contains(b.Id)).ExecuteUpdateAsync(s => s.SetProperty(b => b.LeadCommitteeId, body.Id), cancellationToken);

        var outcome = Outcome(body, day, source, saved: true, diff, known, created, []);

        // The committee, the day, the page and the counts; nothing about any person.
        await audit.WriteAsync(
            new AuditEntry("committee-agenda.entered", staff?.UserId, staff?.Role, "committee:" + body.Slug + ":" + dayText,
                JsonSerializer.SerializeToElement(
                    new
                    {
                        committee = body.Slug,
                        day,
                        sourceUrl = source,
                        rows = parse.Lines.Count,
                        added = outcome.Count(AgendaEntryChanges.Added),
                        stageChanged = outcome.Count(AgendaEntryChanges.StageChanged),
                        unchanged = outcome.Count(AgendaEntryChanges.Unchanged),
                        removed = diff.Removed.Count,
                        createdBills = created.Count,
                    },
                    JsonSerializerOptions.Web),
                staff?.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return outcome;
    }

    public async Task<Result<CommitteeConclusionInfo>> SaveConclusionAsync(CommitteeConclusionInput input, StaffActor? staff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await CommitteeAsync(db, input.Committee, cancellationToken) is not { } body)
        {
            return Error.Validation(CommitteeWorkProblems.Committee, "committee");
        }

        var number = BillNumbers.First((input.BillNumber ?? "").Trim());
        var bill = number is null ? null : await db.Bills.FirstOrDefaultAsync(b => b.Number == number, cancellationToken);
        if (bill is null)
        {
            return Error.Validation(CommitteeWorkProblems.Bill, "billNumber");
        }

        if (!CommitteeEntryRules.ConclusionDayAccepted(input.Day, VilniusTime.Today(clock)))
        {
            return Error.Validation(CommitteeWorkProblems.ConclusionDay, "day");
        }

        if (!CommitteeDecisions.All.Contains(input.Decision))
        {
            return Error.Validation(CommitteeWorkProblems.Decision, "decision");
        }

        if (!CommitteeEntryRules.ResultAccepted(input.Consensus, input.For, input.Against, input.Abstain))
        {
            return Error.Validation(CommitteeWorkProblems.Result, "result");
        }

        if (CommitteeEntryRules.ConclusionSource(input.SourceUrl) is not { } source)
        {
            return Error.Validation(CommitteeWorkProblems.ConclusionSource, "sourceUrl");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();

        // One conclusion per bill, committee and day: sending it again replaces it, so a wrong one is corrected by entering it again.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO parliament.committee_conclusion
                (id, bill_id, body_id, day, decision, consensus, votes_for, votes_against, votes_abstain, source_url, entered_at, entered_by)
            VALUES ({Ids.New(clock)}, {bill.Id}, {body.Id}, {input.Day}, {input.Decision}, {input.Consensus}, {input.For}, {input.Against},
                {input.Abstain}, {source}, {now}, {staff?.UserId})
            ON CONFLICT (bill_id, body_id, day) DO UPDATE SET decision = excluded.decision, consensus = excluded.consensus,
                votes_for = excluded.votes_for, votes_against = excluded.votes_against, votes_abstain = excluded.votes_abstain,
                source_url = excluded.source_url, entered_at = excluded.entered_at, entered_by = excluded.entered_by
            """,
            cancellationToken);
        bill.LeadCommitteeId = body.Id;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry("committee-conclusion.entered", staff?.UserId, staff?.Role, "bill:" + bill.Number,
                JsonSerializer.SerializeToElement(
                    new
                    {
                        committee = body.Slug,
                        day = input.Day,
                        decision = input.Decision,
                        consensus = input.Consensus,
                        votesFor = input.For,
                        votesAgainst = input.Against,
                        votesAbstain = input.Abstain,
                        sourceUrl = source,
                    },
                    JsonSerializerOptions.Web),
                staff?.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CommitteeConclusionInfo(
            bill.Number, bill.Title, Ref(body), input.Day, input.Decision, input.Consensus, input.For, input.Against, input.Abstain, source);
    }

    public async Task<IReadOnlyList<CommitteeConclusionInfo>> LatestConclusionsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await ConclusionsAsync(db, null, limit, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, CommitteePlan>> NextDaysAsync(IReadOnlyCollection<string> numbers, DateOnly from, CancellationToken cancellationToken)
    {
        var first = from; // "from" is a query keyword inside the queries below
        ArgumentNullException.ThrowIfNull(numbers);
        if (numbers.Count == 0)
        {
            return new Dictionary<string, CommitteePlan>();
        }

        var list = numbers.Distinct(StringComparer.Ordinal).ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from i in db.CommitteeItems.AsNoTracking()
                          join b in db.Bills on i.BillId equals b.Id
                          where i.GoneAt == null && i.Day >= first && list.Contains(b.Number)
                          select new { b.Number, i.BodyId, i.Day, i.SourceUrl }).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new Dictionary<string, CommitteePlan>();
        }

        var committees = await BodiesAsync(db, cancellationToken);
        var earliest = rows
            .Where(r => committees.ContainsKey(r.BodyId))
            .GroupBy(r => r.Number, StringComparer.Ordinal)
            .Select(g => g.OrderBy(r => r.Day).ThenBy(r => committees[r.BodyId].Name, StringComparer.Ordinal).First())
            .ToList();
        var sittings = await SittingsAsync(db, earliest.Select(r => r.BodyId).Distinct().ToList(), earliest.Min(r => r.Day), earliest.Max(r => r.Day), cancellationToken);
        return earliest.ToDictionary(
            r => r.Number,
            r => new CommitteePlan(Ref(committees[r.BodyId]), r.Day, sittings.GetValueOrDefault((r.BodyId, r.Day))?.StartsAt, r.SourceUrl),
            StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<CommitteeDay>> DaysAsync(DateOnly from, DateOnly to, string? committee, CancellationToken cancellationToken)
    {
        var first = from; // "from" is a query keyword inside the queries below
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // All committees' days (the agenda's sheet): the entered rows first, so a fortnight with none costs one read.
        if (committee is null)
        {
            var all = await RowsAsync(null);
            if (all.Count == 0)
            {
                return [];
            }

            var committees = await BodiesAsync(db, cancellationToken);
            var inTerm = all.Where(r => committees.ContainsKey(r.BodyId)).ToList();
            var bodyIds = inTerm.Select(r => r.BodyId).Distinct().ToList();
            return Days(committees, inTerm, await SittingsAsync(db, bodyIds, from, to, cancellationToken), withSittings: false);
        }

        // One committee's page: its sittings from the open data too, with or without entered bills.
        if (await CommitteeAsync(db, committee, cancellationToken) is not { } only)
        {
            return [];
        }

        var rows = await RowsAsync(only.Id);
        var own = new Dictionary<Guid, Body> { [only.Id] = only };
        return Days(own, rows, await SittingsAsync(db, [only.Id], from, to, cancellationToken), withSittings: true);

        Task<List<DayRow>> RowsAsync(Guid? bodyId) =>
            (from i in db.CommitteeItems.AsNoTracking()
             join b in db.Bills on i.BillId equals b.Id
             where i.GoneAt == null && i.Day >= first && i.Day <= to && (bodyId == null || i.BodyId == bodyId)
             select new DayRow(i.BodyId, i.Day, i.Position, i.Stage, i.SourceUrl, b.Number, b.Title)).ToListAsync(cancellationToken);
    }

    /// <summary>An entered bill of a committee day, as the days read it.</summary>
    private sealed record DayRow(Guid BodyId, DateOnly Day, int Position, string? Stage, string SourceUrl, string Number, string Title);

    /// <summary>The committee days of the entered rows (and, with <paramref name="withSittings"/>, of the sittings), by day, start and name.</summary>
    private static List<CommitteeDay> Days(
        Dictionary<Guid, Body> committees, List<DayRow> rows, Dictionary<(Guid BodyId, DateOnly Day), CommitteeSittingInfo> sittings, bool withSittings)
    {
        var keys = rows.Select(r => (r.BodyId, r.Day)).ToHashSet();
        if (withSittings)
        {
            keys.UnionWith(sittings.Keys);
        }

        var byDay = rows.ToLookup(r => (r.BodyId, r.Day));
        return keys
            .Select(k =>
            {
                var bills = byDay[k].OrderBy(r => r.Position).ToList();
                return new CommitteeDay(
                    Ref(committees[k.BodyId]),
                    k.Day,
                    sittings.GetValueOrDefault(k),
                    bills.Count == 0 ? null : bills[0].SourceUrl,
                    bills.Select(r => new CommitteeDayBill(r.Number, r.Title, r.Stage)).ToList());
            })
            .OrderBy(d => d.Day)
            .ThenBy(d => d.Sitting?.StartsAt ?? DateTimeOffset.MaxValue)
            .ThenBy(d => d.Committee.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    public async Task<BillCommitteeInfo?> BillAsync(string number, DateOnly today, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // One command for a bill no committee has: both entries make their committee the bill's main one, so a bill without
        // one has no committee day and no conclusion (the bill page's command budget, BillPageReadTests).
        var found = await (from b in db.Bills.AsNoTracking()
                           where b.Number == number
                           join o in db.Bodies on b.LeadCommitteeId equals o.Id into leads
                           from o in leads.DefaultIfEmpty()
                           select new { Bill = b, Lead = o }).FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var (bill, lead) = (found.Bill, found.Lead);
        if (lead is null)
        {
            return new BillCommitteeInfo(null, null, null);
        }

        var next = await NextDaysAsync([bill.Number], today, cancellationToken);
        var conclusion = await (from c in db.CommitteeConclusions.AsNoTracking()
                                join b in db.Bodies on c.BodyId equals b.Id
                                where c.BillId == bill.Id
                                orderby c.Day descending, c.EnteredAt descending
                                select new { c, b }).FirstOrDefaultAsync(cancellationToken);
        return new BillCommitteeInfo(
            lead is null ? null : Ref(lead),
            next.GetValueOrDefault(bill.Number),
            conclusion is null ? null : Info(conclusion.c, bill, conclusion.b));
    }

    public async Task<IReadOnlyList<CommitteeConclusionInfo>> ConclusionsAsync(string committee, int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await CommitteeAsync(db, committee, cancellationToken) is { } body ? await ConclusionsAsync(db, body.Id, limit, cancellationToken) : [];
    }

    public async Task<IReadOnlySet<string>> LedByAsync(string committee, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await CommitteeAsync(db, committee, cancellationToken) is not { } body)
        {
            return new HashSet<string>();
        }

        var numbers = await db.Bills.AsNoTracking().Where(b => b.LeadCommitteeId == body.Id).Select(b => b.Number).ToListAsync(cancellationToken);
        return numbers.ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlySet<string>> InCommitteeAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var first = from; // "from" is a query keyword inside the queries below
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var numbers = await (from i in db.CommitteeItems.AsNoTracking()
                             join b in db.Bills on i.BillId equals b.Id
                             where i.GoneAt == null && i.Day >= first && i.Day <= to
                             select b.Number).Distinct().ToListAsync(cancellationToken);
        return numbers.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The checks of the day, the address and the text's length, before anything is read.</summary>
    private Error? Check(DateOnly day, string? sourceUrl, string? lines)
    {
        if (!CommitteeEntryRules.DayAccepted(day, VilniusTime.Today(clock)))
        {
            return Error.Validation(CommitteeWorkProblems.Day, "day");
        }

        if (AgendaEntryRules.Source(sourceUrl) is null)
        {
            return Error.Validation(CommitteeWorkProblems.Source, "sourceUrl");
        }

        return (lines ?? "").Length > AgendaEntryRules.TextMaxLength ? Error.Validation(CommitteeWorkProblems.TooLong, "lines") : null;
    }

    /// <summary>The current term's committees by id.</summary>
    private static async Task<Dictionary<Guid, Body>> BodiesAsync(ParliamentDb db, CancellationToken cancellationToken)
    {
        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        if (term is null)
        {
            return [];
        }

        return await db.Bodies.AsNoTracking().Where(b => b.TermId == term.Id && b.Kind == BodyKind.Committee).ToDictionaryAsync(b => b.Id, cancellationToken);
    }

    /// <summary>The current term's committee with that address, or null.</summary>
    private static async Task<Body?> CommitteeAsync(ParliamentDb db, string? slug, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        var term = await CurrentTerm.FindAsync(db, cancellationToken);
        return term is null
            ? null
            : await db.Bodies.AsNoTracking().FirstOrDefaultAsync(b => b.TermId == term.Id && b.Kind == BodyKind.Committee && b.Slug == slug, cancellationToken);
    }

    /// <summary>The committee day's entered rows in force, with their bills' numbers.</summary>
    private static async Task<List<(CommitteeItem Item, string Number)>> EnteredAsync(
        ParliamentDb db, Guid bodyId, DateOnly day, bool tracked, CancellationToken cancellationToken)
    {
        var items = tracked ? db.CommitteeItems : db.CommitteeItems.AsNoTracking();
        var rows = await (from i in items
                          join b in db.Bills on i.BillId equals b.Id
                          where i.BodyId == bodyId && i.Day == day && i.GoneAt == null
                          select new { i, b.Number }).ToListAsync(cancellationToken);
        return rows.Select(r => (r.i, r.Number)).ToList();
    }

    /// <summary>The listed numbers the site knows.</summary>
    private static async Task<HashSet<string>> KnownAsync(ParliamentDb db, IReadOnlyList<EntryLine> lines, CancellationToken cancellationToken)
    {
        var numbers = lines.Select(l => l.Number).ToList();
        var known = await db.Bills.AsNoTracking().Where(b => numbers.Contains(b.Number)).Select(b => b.Number).ToListAsync(cancellationToken);
        return known.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each committee's first sitting in force on each day (Vilnius) from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static async Task<Dictionary<(Guid BodyId, DateOnly Day), CommitteeSittingInfo>> SittingsAsync(
        ParliamentDb db, IReadOnlyCollection<Guid> bodyIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var start = VilniusTime.StartOf(from);
        var end = VilniusTime.StartOf(to.AddDays(1));
        var ids = bodyIds.ToList();
        var sittings = await db.CommitteeSittings.AsNoTracking()
            .Where(s => s.GoneAt == null && !s.Cancelled && s.StartsAt >= start && s.StartsAt < end && ids.Contains(s.BodyId))
            .ToListAsync(cancellationToken);
        return sittings
            .GroupBy(s => (s.BodyId, VilniusTime.DateOf(s.StartsAt)))
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(s => s.StartsAt).Select(s => new CommitteeSittingInfo(s.StartsAt, s.EndsAt, s.Room, s.Closed, s.Remote, s.Extraordinary)).First());
    }

    private static async Task<IReadOnlyList<CommitteeConclusionInfo>> ConclusionsAsync(ParliamentDb db, Guid? bodyId, int limit, CancellationToken cancellationToken)
    {
        var rows = await (from c in db.CommitteeConclusions.AsNoTracking()
                          join b in db.Bodies on c.BodyId equals b.Id
                          join bill in db.Bills on c.BillId equals bill.Id
                          where bodyId == null || c.BodyId == bodyId
                          orderby c.Day descending, c.EnteredAt descending
                          select new { c, b, bill }).Take(Math.Clamp(limit, 1, 200)).ToListAsync(cancellationToken);
        return rows.Select(r => Info(r.c, r.bill, r.b)).ToList();
    }

    private static CommitteeRef Ref(Body body) => new(body.Slug, body.Name);

    private static CommitteeConclusionInfo Info(CommitteeConclusion c, Bill bill, Body body) =>
        new(bill.Number, bill.Title, Ref(body), c.Day, c.Decision, c.Consensus, c.VotesFor, c.VotesAgainst, c.VotesAbstain, c.SourceUrl);

    private static CommitteeEntryOutcome Outcome(
        Body body, DateOnly day, string source, bool saved, EntryDiff diff, HashSet<string> known, HashSet<string> created, IReadOnlyList<EntryRefusal> refused) =>
        new(
            Ref(body),
            day,
            source,
            saved,
            diff.Bills
                .Select(b => new EnteredBill(
                    b.Line.Line, b.Line.Number, b.Line.Stage, b.Line.Title, saved ? created.Contains(b.Line.Number) : !known.Contains(b.Line.Number), b.Change))
                .ToList(),
            diff.Removed,
            refused.Select(r => new EnteredLineRefusal(r.Line, r.Reason)).ToList());
}
