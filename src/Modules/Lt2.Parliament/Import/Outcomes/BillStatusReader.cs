using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Import.Parsing;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Outcomes;

/// <summary>
/// Design 7.2, "How a bill ended", run by the worker: reads the e-seimas page of each bill whose last voting day may have ended
/// it (<see cref="BillOutcomeRules.IsDue"/>), the newest votes first, then in what is left of the run those of the other bills that
/// have not ended (<see cref="BillOutcomeRules.IsOpenDue"/>), and stores the outcome its status names. The hourly open
/// data tells of adoptions; the page is where a rejection, a withdrawal and the end by a secret ballot show. A page it cannot read is noted for
/// <c>/seimo-duomenys</c> and changes nothing. The same page names the day the bill was registered, which
/// <see cref="RegistrationsAsync"/> reads for the bills it is not known for; that of a bill's first text names its initiators
/// (<see cref="InitiatorsAsync"/>).
/// </summary>
internal sealed class BillStatusReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    TimeProvider clock,
    ILogger<BillStatusReader> logger) : IBillStatuses
{
    /// <summary>Failed fetches in a row that end a run: e-seimas is down, not the page.</summary>
    private const int FailuresToStop = 3;

    private sealed record Candidate(Guid BillId, string Number, string DocumentId, DateTimeOffset? LastVoteAt);

    public async Task<IReadOnlyList<BillStatusOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var results = new List<BillStatusOutcome>();
        var notes = new List<ReadingProblemNote>();
        var failures = 0;
        var due = await DueAsync(db, cancellationToken);
        foreach (var candidate in due.Concat(await OpenAsync(db, due, cancellationToken)))
        {
            var result = await ReadAsync(db, baseAddress, candidate, cancellationToken);
            results.Add(result);
            if (result.Problem is { } problem)
            {
                notes.Add(new ReadingProblemNote(BillTextReader.PortalAddress(candidate.DocumentId), null, problem, result.Detail));
                logger.LogError("Status of bill {Bill}: {Problem} {Detail}", candidate.Number, problem, result.Detail);
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
            failures = result.Problem == ReadingProblems.FetchFailed ? failures + 1 : 0;
            if (failures >= FailuresToStop)
            {
                break;
            }
        }

        if (results.Count > 0)
        {
            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.BillStatus, notes, cancellationToken);
            logger.LogInformation("Bill statuses read: {Pages}, outcomes found {Outcomes}", results.Count, results.Count(r => r.Outcome is not null));
        }

        return results;
    }

    public async Task<int> RegistrationsAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var again = clock.GetUtcNow() - BillOutcomeRules.RegistrationAgain;
        var wanted = await db.Bills
            .Where(b => b.RegisteredOn == null && b.ESeimasUrl != null && (b.RegistrationSoughtAt == null || b.RegistrationSoughtAt < again))
            .OrderByDescending(b => (from l in db.VoteBills join v in db.Votes on l.VoteId equals v.Id where l.BillId == b.Id select (DateTimeOffset?)v.HeldAt).Max() ?? DateTimeOffset.MinValue)
            .ThenByDescending(b => b.Number)
            .Take(BillOutcomeRules.RegistrationsPerRun)
            .ToListAsync(cancellationToken);
        var (found, failures) = (0, 0);
        foreach (var bill in wanted)
        {
            // Stamped whatever comes of it, so a page that cannot be read does not stand before the others in every run.
            bill.RegistrationSoughtAt = clock.GetUtcNow();
            if (BillTextPages.BillDocumentId(bill.ESeimasUrl) is { } document)
            {
                var (html, failure) = await PageAsync(baseAddress, document, cancellationToken);
                bill.RegisteredOn = html is null ? null : BillStatusPage.Parse(html).RegisteredOn;
                found += bill.RegisteredOn is null ? 0 : 1;
                failures = failure is null ? 0 : failures + 1;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (failures >= FailuresToStop)
            {
                break;
            }
        }

        if (wanted.Count > 0)
        {
            logger.LogInformation("Days of registration found: {Found} of {Bills} bills", found, wanted.Count);
        }

        return found;
    }

    public async Task<int> InitiatorsAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return 0;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var again = clock.GetUtcNow() - BillInitiatorRules.Again;
        var wanted = await db.Bills
            .Where(b => b.InitiatorsReadAt == null && b.ESeimasUrl != null && (b.InitiatorsSoughtAt == null || b.InitiatorsSoughtAt < again))
            .OrderByDescending(b => b.RegisteredOn ?? DateOnly.MinValue)
            .ThenByDescending(b => b.Number)
            .Take(BillInitiatorRules.PerRun)
            .ToListAsync(cancellationToken);
        if (wanted.Count == 0)
        {
            return 0;
        }

        var (settled, failures) = (0, 0);
        var mps = await BillInitiatorRules.MpsAsync(db, cancellationToken);
        var first = await FirstDocumentsAsync(db, wanted, cancellationToken);
        foreach (var bill in wanted)
        {
            // Stamped whatever comes of it, so a page that cannot be read does not stand before the others in every run.
            bill.InitiatorsSoughtAt = clock.GetUtcNow();
            if ((first.GetValueOrDefault(bill.Number) ?? BillTextPages.BillDocumentId(bill.ESeimasUrl)) is { } document)
            {
                var (html, failure) = await PageAsync(baseAddress, document, cancellationToken);
                failures = failure is null ? 0 : failures + 1;
                if (html is not null && BillStatusPage.PreparedBy(html) is { } prepared)
                {
                    BillInitiatorRules.Note(db, bill, BillInitiatorRules.Of(prepared, mps, BillStatusPage.IsFirstText(html)), clock.GetUtcNow());
                    settled++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            if (failures >= FailuresToStop)
            {
                break;
            }
        }

        logger.LogInformation("Initiators read: {Settled} of {Bills} bills", settled, wanted.Count);
        return settled;
    }

    /// <summary>
    /// The e-seimas document each bill was first on a sitting's agenda with, from the agendas as received: a later revision's page names
    /// the committee that prepared it. A bill no agenda listed with a document is missing; its own address is its first text then.
    /// </summary>
    private static async Task<Dictionary<string, string>> FirstDocumentsAsync(ParliamentDb db, List<Bill> bills, CancellationToken cancellationToken)
    {
        var ids = bills.Select(b => b.Id).ToList();
        var listed = await (from i in db.AgendaItems.AsNoTracking()
                            join s in db.Sittings.AsNoTracking() on i.SittingId equals s.Id
                            where i.Listed && i.BillId != null && ids.Contains(i.BillId.Value)
                            select new { BillId = i.BillId!.Value, SittingId = s.Id, At = s.StartsAt ?? s.PlannedStartsAt })
            .ToListAsync(cancellationToken);
        var sittings = listed.GroupBy(l => l.BillId).ToDictionary(g => g.Key, g => g.OrderBy(l => l.At ?? DateTimeOffset.MaxValue).ThenBy(l => l.SittingId).First().SittingId);
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sitting in sittings.GroupBy(s => s.Value, s => s.Key))
        {
            var request = SeimasRequest.Agenda(sitting.Key).RelativeUri;
            var body = await (from f in db.FetchStates.AsNoTracking()
                              join r in db.RawDocuments.AsNoTracking() on f.RawDocumentId equals r.Id
                              where f.Request == request && f.ParsedAt != null
                              select r.Body).FirstOrDefaultAsync(cancellationToken);
            if (body is null)
            {
                continue;
            }

            var wanted = bills.Where(b => sitting.Contains(b.Id)).Select(b => b.Number).ToHashSet(StringComparer.Ordinal);
            foreach (var item in SeimasParsers.Agenda(ParliamentImporter.Decompress(body)))
            {
                if (item.BillNumber is { } number && wanted.Contains(number) && BillTextPages.BillDocumentId(item.BillUrl) is { } document)
                {
                    found.TryAdd(number, document);
                }
            }
        }

        return found;
    }

    /// <summary>The bill's page on e-seimas, or why it was not answered.</summary>
    private async Task<(string? Html, string? Failure)> PageAsync(Uri baseAddress, string documentId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
            using var response = await client.GetAsync(new Uri(baseAddress, $"portal/legalAct/lt/TAP/{documentId}"), cancellationToken);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadAsStringAsync(cancellationToken), null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return (null, AgendaDocumentReader.Reason(ex));
        }
    }

    /// <summary>The bills to ask for now, by <see cref="BillOutcomeRules.IsDue"/> over the votes of each one's last voting day.</summary>
    private async Task<IReadOnlyList<Candidate>> DueAsync(ParliamentDb db, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var since = now - BillOutcomeRules.Window;

        // Narrowed here to the bills with a vote that could be telling; the rule itself decides below.
        var bills = await (from b in db.Bills.AsNoTracking()
                           join o in db.BillOutcomes.AsNoTracking() on b.Id equals o.BillId into read
                           from o in read.DefaultIfEmpty()
                           where b.ESeimasUrl != null && (o == null || (o.Outcome == null && o.Attempts < BillOutcomeRules.MaxAttempts))
                               && (from l in db.VoteBills
                                   join v in db.Votes on l.VoteId equals v.Id
                                   where l.BillId == b.Id && (v.HeldAt >= since || o == null || o.CheckedAt == null)
                                       && ((v.HeldAt >= since && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption)
                                           || EF.Functions.ILike(v.Wording, "%atmesti%") || EF.Functions.ILike(v.Wording, "sprendimas nepriimtas%"))
                                   select v).Any()
                           select new { b.Id, b.Number, b.ESeimasUrl, CheckedAt = o == null ? null : o.CheckedAt, Attempts = o == null ? 0 : o.Attempts })
            .ToListAsync(cancellationToken);
        var ids = bills.Select(b => b.Id).ToList();
        var votes = (await (from l in db.VoteBills.AsNoTracking()
                            join v in db.Votes.AsNoTracking() on l.VoteId equals v.Id
                            where ids.Contains(l.BillId)
                            select new { l.BillId, Vote = v }).ToListAsync(cancellationToken))
            .ToLookup(r => r.BillId, r => BillOutcomeWrites.Facts(r.Vote));
        var due = new List<Candidate>();
        foreach (var bill in bills)
        {
            var last = votes[bill.Id].Max(v => v.HeldAt);
            var lastDay = votes[bill.Id].Where(v => VilniusTime.DateOf(v.HeldAt) == VilniusTime.DateOf(last)).ToList();
            if (BillTextPages.BillDocumentId(bill.ESeimasUrl) is { } id && BillOutcomeRules.IsDue(lastDay, bill.CheckedAt, bill.Attempts, now))
            {
                due.Add(new Candidate(bill.Id, bill.Number, id, last));
            }
        }

        return due.OrderByDescending(c => c.LastVoteAt).ThenBy(c => c.Number, StringComparer.Ordinal).Take(BillOutcomeRules.PerRun).ToList();
    }

    /// <summary>
    /// The other bills that have not ended, as many as the run has left (<see cref="BillOutcomeRules.IsOpenDue"/>): those whose
    /// page could be read first, then the longest unread, then the latest voted on.
    /// </summary>
    private async Task<IReadOnlyList<Candidate>> OpenAsync(ParliamentDb db, IReadOnlyList<Candidate> due, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var taken = due.Select(c => c.BillId).ToHashSet();
        var bills = await (from b in db.Bills.AsNoTracking()
                           join o in db.BillOutcomes.AsNoTracking() on b.Id equals o.BillId into read
                           from o in read.DefaultIfEmpty()
                           where b.ESeimasUrl != null && (o == null || o.Outcome == null)
                               && !(from l in db.VoteBills
                                    join v in db.Votes on l.VoteId equals v.Id
                                    where l.BillId == b.Id && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption
                                    select v).Any()
                           select new
                           {
                               b.Id,
                               b.Number,
                               b.ESeimasUrl,
                               CheckedAt = o == null ? null : o.CheckedAt,
                               Attempts = o == null ? 0 : o.Attempts,
                               LastVoteAt = (from l in db.VoteBills join v in db.Votes on l.VoteId equals v.Id where l.BillId == b.Id select (DateTimeOffset?)v.HeldAt).Max(),
                           })
            .ToListAsync(cancellationToken);
        return bills
            .Where(b => !taken.Contains(b.Id) && BillOutcomeRules.IsOpenDue(b.CheckedAt, b.Attempts, now))
            .OrderBy(b => b.Attempts).ThenBy(b => b.CheckedAt ?? DateTimeOffset.MinValue).ThenByDescending(b => b.LastVoteAt ?? DateTimeOffset.MinValue).ThenBy(b => b.Number, StringComparer.Ordinal)
            .Select(b => BillTextPages.BillDocumentId(b.ESeimasUrl) is { } id ? new Candidate(b.Id, b.Number, id, b.LastVoteAt) : null)
            .OfType<Candidate>()
            .Take(BillOutcomeRules.PerRun - due.Count)
            .ToList();
    }

    /// <summary>
    /// The page of the bill's newest text, found by its number: an older text's page neither says how the bill ended nor links to
    /// the newer one. Null when the search finds no other text or the page is not answered; the next read asks again.
    /// </summary>
    private async Task<(BillStatusRead Read, string DocumentId)?> NewestAsync(Uri baseAddress, Candidate candidate, CancellationToken cancellationToken)
    {
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        var (answer, problem) = await DocumentSearch.RunAsync(client, baseAddress, form => BillSearch.Request(form, candidate.Number), cancellationToken);
        if (problem is not null || BillSearch.Document(answer, candidate.Number).Id is not { } newest || newest == candidate.DocumentId)
        {
            logger.LogInformation("Status of bill {Bill}: its address is of an older text, and no newer one was found: {Problem}", candidate.Number, problem);
            return null;
        }

        return (await PageAsync(baseAddress, newest, cancellationToken)).Html is { } html ? (BillStatusPage.Parse(html), newest) : null;
    }

    private async Task<BillStatusOutcome> ReadAsync(ParliamentDb db, Uri baseAddress, Candidate candidate, CancellationToken cancellationToken)
    {
        var row = await db.BillOutcomes.FirstOrDefaultAsync(o => o.BillId == candidate.BillId, cancellationToken);
        if (row is null)
        {
            row = new BillOutcome { BillId = candidate.BillId };
            db.BillOutcomes.Add(row);
            await db.SaveChangesAsync(cancellationToken); // ApplyAsync finds it
        }

        var (html, failure) = await PageAsync(baseAddress, candidate.DocumentId, cancellationToken);
        if (html is null)
        {
            row.Attempts++;
            return new BillStatusOutcome(candidate.Number, null, null, ReadingProblems.FetchFailed, failure);
        }

        row.Attempts = 0;
        row.CheckedAt = clock.GetUtcNow();
        var read = BillStatusPage.Parse(html);
        if (read.IsOlderText && await NewestAsync(baseAddress, candidate, cancellationToken) is { } newest)
        {
            read = newest.Read;
            if (read.Outcome is not null)
            {
                // The address is the source a record closed on the status names: it must be the page that says so.
                var address = BillTextReader.PortalAddress(newest.DocumentId);
                await db.Bills.Where(b => b.Id == candidate.BillId).ExecuteUpdateAsync(s => s.SetProperty(b => b.ESeimasUrl, address), cancellationToken);
            }
        }

        if (read.Outcome is { } outcome)
        {
            await BillOutcomeWrites.ApplyAsync(db, new Dictionary<Guid, StatedOutcome> { [candidate.BillId] = outcome }, clock.GetUtcNow(), logger, cancellationToken);
        }

        if (read.RegisteredOn is { } registered)
        {
            await db.Bills.Where(b => b.Id == candidate.BillId && b.RegisteredOn == null).ExecuteUpdateAsync(s => s.SetProperty(b => b.RegisteredOn, registered), cancellationToken);
        }

        return new BillStatusOutcome(candidate.Number, read.Status, read.Outcome?.Outcome, read.Problem, read.Problem is null ? null : read.Status);
    }
}
