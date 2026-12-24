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

namespace Lt2.Parliament.Import.Conclusions;

/// <summary>Design 8.32.3, "Reading the conclusions": the limits of the conclusions reader. Pure.</summary>
internal static class ConclusionRules
{
    /// <summary>Fetches of one document that may fail before it fails for good.</summary>
    public const int MaxAttempts = 5;

    /// <summary>Documents read in one run, the oldest found first: a few requests an hour, as a person would.</summary>
    public const int PerRun = 30;

    /// <summary>Bills whose conclusions are looked up by number in one run, two requests each.</summary>
    public const int SoughtPerRun = 5;

    /// <summary>How long after a bill's conclusions were looked up they are again: the daily open data may have missed one.</summary>
    public static readonly TimeSpan SeekAgainAfter = TimeSpan.FromDays(14);

    /// <summary>
    /// How long after a look-up was tried, in vain too, it may be tried again, by the worker or a moderator who asks: pressed for one
    /// proposal after another, e-seimas is asked once.
    /// </summary>
    public static readonly TimeSpan AskAgainAfter = TimeSpan.FromHours(1);

    /// <summary>Whether the bill's conclusions may be looked up again already.</summary>
    public static bool MayAsk(Bill bill, DateTimeOffset now) =>
        !(bill.ConclusionsSoughtAt >= now - AskAgainAfter) && !(bill.ConclusionsTriedAt >= now - AskAgainAfter);

    /// <summary>Whether the last look-up tried gave an answer.</summary>
    public static bool Answered(Bill bill) => bill.ConclusionsSoughtAt is { } sought && !(bill.ConclusionsTriedAt > sought);

    /// <summary>What a current committee was called earlier in the term; its conclusions of that time have the old name.</summary>
    private static readonly Dictionary<string, string> FormerNames = new(StringComparer.Ordinal)
    {
        ["ekonomikos komitetas"] = "ekonomikos ir inovacijų komitetas", // both number their conclusions 108-P-…
    };

    /// <summary>
    /// The current committee whose name is <paramref name="written"/> (the conclusion's heading, any case and spacing), or was; or
    /// the only one whose name differs from it by a single letter, a slip of typing; or null.
    /// </summary>
    public static CommitteeRef? Committee(string written, IEnumerable<CommitteeRef> committees)
    {
        var name = Normal(written);
        name = FormerNames.GetValueOrDefault(name, name);
        var current = committees.Select(c => (Committee: c, Name: Normal(c.Name))).ToList();
        if (current.FirstOrDefault(c => c.Name == name).Committee is { } exact)
        {
            return exact;
        }

        var near = current.Where(c => DiffersByOneLetter(c.Name, name)).ToList();
        return near.Count == 1 ? near[0].Committee : null;
    }

    /// <summary>Whether one letter missing, added or another one makes <paramref name="a"/> into <paramref name="b"/>.</summary>
    private static bool DiffersByOneLetter(string a, string b)
    {
        var (longer, shorter) = a.Length >= b.Length ? (a, b) : (b, a);
        var at = 0;
        while (at < shorter.Length && longer[at] == shorter[at])
        {
            at++;
        }

        return longer.Length - shorter.Length <= 1
            && longer.AsSpan(Math.Min(at + 1, longer.Length)).SequenceEqual(shorter.AsSpan(longer.Length == shorter.Length ? Math.Min(at + 1, shorter.Length) : at));
    }

    private static string Normal(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}

/// <summary>What a look-up of one bill's conclusions gave: how many are known, how many of them are read, and why it could not be done in full.</summary>
internal sealed record ConclusionLookup(int Found, int Read, string? Refusal);

/// <summary>Why a bill's conclusions were not looked up, or not all of them (design 8.33.3).</summary>
internal static class ConclusionLookupRefusals
{
    public const string NoBill = "no-bill";

    /// <summary>Another run is reading this bill's conclusions.</summary>
    public const string Busy = "busy";

    /// <summary>e-seimas did not answer the search or did not give a conclusion.</summary>
    public const string NotFetched = "not-fetched";
}

/// <summary>
/// Design 8.32.3, "Reading the conclusions", run by the worker, and for one bill when a moderator asks (<see cref="LookUpAsync"/>): reads each main committee's conclusion the import found
/// linked to a bill (<see cref="ConclusionDocument"/>) from e-seimas once, keeps its text raw, and saves it as the bill's
/// conclusion by the system (<see cref="ICommitteeWork.SaveConclusionAsync"/> with no staff member) when it names the bill,
/// a current committee, its date, one of the three decisions and the vote. A conclusion it cannot read or match is noted
/// for <c>/seimo-duomenys</c> and changes nothing. Its lines on MPs' proposals are read with it (<see cref="ConclusionOpinionParser"/>,
/// design 8.33.2), whether or not the rest could be; and first the older conclusions of the bills with proposals are looked up.
/// One bill's conclusions are looked up and read by one run at a time (<see cref="BillLock"/>).
/// </summary>
internal sealed class ConclusionReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    ICommitteeWork committees,
    IPlannedAgenda agenda,
    TimeProvider clock,
    ILogger<ConclusionReader> logger) : ICommitteeConclusions
{
    public async Task<IReadOnlyList<ConclusionOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var notes = new List<ReadingProblemNote>();
        await SeekAsync(db, baseAddress, notes, cancellationToken);
        var pending = await db.ConclusionDocuments
            .Where(d => d.Status == ConclusionDocumentStatuses.Pending || (d.Body != null && d.OpinionsVersion < ConclusionOpinionParser.Version))
            .OrderBy(d => d.FoundAt).Take(ConclusionRules.PerRun).ToListAsync(cancellationToken);
        if (pending.Count == 0 && notes.Count == 0)
        {
            return [];
        }

        var current = await committees.CommitteesAsync(cancellationToken);
        var outcomes = new List<ConclusionOutcome>();
        foreach (var document in pending)
        {
            await using var held = await BillLock.TryTakeAsync(db, document.BillNumber, cancellationToken);
            if (held is null)
            {
                continue; // a moderator has it read right now
            }

            await db.Entry(document).ReloadAsync(cancellationToken);
            if ((document.Status == ConclusionDocumentStatuses.Pending || document.Body is not null && document.OpinionsVersion < ConclusionOpinionParser.Version)
                && await ReadAndNoteAsync(db, baseAddress, document, current, notes, cancellationToken) is { } outcome)
            {
                outcomes.Add(outcome);
            }
        }

        await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.CommitteeConclusion, notes, cancellationToken);
        logger.LogInformation(
            "Committee conclusions read: {Documents}, saved {Saved}", outcomes.Count, outcomes.Count(o => o.Status == ConclusionDocumentStatuses.Saved));
        return outcomes;
    }

    /// <summary>Whether there is an e-seimas to read.</summary>
    public bool CanRead => options.Value.BaseAddress is not null;

    /// <summary>
    /// Design 8.33.3: one bill's conclusions now, whatever became of the bill: looked up by its number, unless that was tried within the
    /// hour, and every one not read yet is read, also one whose fetches failed for good. <paramref name="accepted"/> runs before
    /// anything is asked or changed, and not at all when the look-up is refused.
    /// </summary>
    public async Task<ConclusionLookup> LookUpAsync(string billNumber, Func<CancellationToken, Task> accepted, CancellationToken cancellationToken)
    {
        var baseAddress = options.Value.BaseAddress ?? throw new InvalidOperationException("No e-seimas to read.");
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        if (await db.Bills.FirstOrDefaultAsync(b => b.Number == billNumber, cancellationToken) is not { } bill)
        {
            return new ConclusionLookup(0, 0, ConclusionLookupRefusals.NoBill);
        }

        await using var held = await BillLock.TryTakeAsync(db, bill.Number, cancellationToken);
        if (held is null)
        {
            return new ConclusionLookup(0, 0, ConclusionLookupRefusals.Busy);
        }

        await accepted(cancellationToken);
        await db.Entry(bill).ReloadAsync(cancellationToken);
        var notes = new List<ReadingProblemNote>();
        if (ConclusionRules.MayAsk(bill, clock.GetUtcNow()))
        {
            using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
            await SeekBillAsync(db, client, baseAddress, bill, notes, cancellationToken);
        }

        var due = await db.ConclusionDocuments
            .Where(d => d.BillNumber == bill.Number
                && (d.Status == ConclusionDocumentStatuses.Pending || (d.Body == null ? d.Status == ConclusionDocumentStatuses.Failed : d.OpinionsVersion < ConclusionOpinionParser.Version)))
            .OrderBy(d => d.FoundAt).Take(ConclusionRules.PerRun).ToListAsync(cancellationToken);
        var current = due.Count == 0 ? [] : await committees.CommitteesAsync(cancellationToken);
        foreach (var document in due)
        {
            await ReadAndNoteAsync(db, baseAddress, document, current, notes, cancellationToken);
        }

        await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.CommitteeConclusion, notes, cancellationToken);
        var read = await db.ConclusionDocuments.Where(d => d.BillNumber == bill.Number)
            .Select(d => d.Body != null || d.Status == ConclusionDocumentStatuses.Saved || d.Status == ConclusionDocumentStatuses.Skipped).ToListAsync(cancellationToken);
        return new ConclusionLookup(read.Count, read.Count(r => r), ConclusionRules.Answered(bill) && read.TrueForAll(r => r) ? null : ConclusionLookupRefusals.NotFetched);
    }

    /// <summary>Reads one conclusion and stores what became of it; a problem goes to <paramref name="notes"/>. Null as <see cref="ReadAsync"/>.</summary>
    private async Task<ConclusionOutcome?> ReadAndNoteAsync(
        ParliamentDb db, Uri baseAddress, ConclusionDocument document, IReadOnlyList<CommitteeRef> current, List<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        var outcome = await ReadAsync(db, baseAddress, document, current, cancellationToken);
        if (outcome?.Problem is { } problem)
        {
            notes.Add(new ReadingProblemNote(AgendaDocumentReader.PortalAddress(document.Id), outcome.Day, problem, outcome.Detail));
            logger.LogError("Committee conclusion {Document} for {Bill}: {Problem} {Detail}", document.Id, document.BillNumber, problem, outcome.Detail);
        }

        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// Design 8.33.2: looks up the conclusions of the bills with proposals of the MPs that the Seimas has not voted on finally, by
    /// their number in e-seimas's document search, and notes those not known yet as the import does. The open data names only a
    /// day's changed documents, so the older are found only so. The bills planned soonest go first, then those with the newest
    /// proposal, as the descriptions do (design 8.33.3); a failed search ends the round.
    /// </summary>
    private async Task SeekAsync(ParliamentDb db, Uri baseAddress, List<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        var (soughtBefore, triedBefore) = (clock.GetUtcNow() - ConclusionRules.SeekAgainAfter, clock.GetUtcNow() - ConclusionRules.AskAgainAfter);
        var due = await db.Bills
            .Where(b => (b.ConclusionsSoughtAt == null || b.ConclusionsSoughtAt < soughtBefore) && (b.ConclusionsTriedAt == null || b.ConclusionsTriedAt < triedBefore)
                && db.BillProposals.Any(p => p.BillId == b.Id && p.GoneAt == null && !p.Withdrawn && db.BillProposalAuthors.Any(a => a.ProposalId == p.Id))
                && !db.VoteBills.Any(vb => vb.BillId == b.Id && db.Votes.Any(v => v.Id == vb.VoteId && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption)))
            .Select(b => new { Bill = b, Newest = db.BillProposals.Where(p => p.BillId == b.Id && p.GoneAt == null && !p.Withdrawn).Max(p => p.RegisteredOn) })
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        var planned = await agenda.ForBillsAsync(due.Select(b => b.Bill.Number).ToList(), cancellationToken);
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        foreach (var bill in due.OrderBy(b => planned.TryGetValue(b.Bill.Number, out var date) ? date.Date : DateOnly.MaxValue)
                     .ThenBy(b => b.Bill.ConclusionsSoughtAt ?? DateTimeOffset.MinValue).ThenByDescending(b => b.Newest)
                     .ThenBy(b => b.Bill.Number, StringComparer.Ordinal).Select(b => b.Bill).Take(ConclusionRules.SoughtPerRun))
        {
            await using var held = await BillLock.TryTakeAsync(db, bill.Number, cancellationToken);
            if (held is null)
            {
                continue; // a moderator has them looked up right now
            }

            // A moderator may have had them looked up since the bills were chosen.
            await db.Entry(bill).ReloadAsync(cancellationToken);
            if (ConclusionRules.MayAsk(bill, clock.GetUtcNow()) && !await SeekBillAsync(db, client, baseAddress, bill, notes, cancellationToken))
            {
                break;
            }
        }
    }

    /// <summary>Looks up one bill's conclusions by its number and keeps those not known yet as pending; false, with a note, when the search failed.</summary>
    private async Task<bool> SeekBillAsync(
        ParliamentDb db, HttpClient client, Uri baseAddress, Bill bill, List<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        // Kept before e-seimas is asked: a search the caller leaves, or one cut short, counts too.
        bill.ConclusionsTriedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        var (answer, problem) = await DocumentSearch.RunAsync(client, baseAddress, form => BillSearch.Request(form, bill.Number), cancellationToken);
        if ((problem is null ? BillSearch.Conclusions(answer, bill.Number) : null) is not { } found)
        {
            problem ??= "no-results";
            logger.LogWarning("Conclusions on {Bill}: the search failed: {Problem}", bill.Number, problem);
            notes.Add(new ReadingProblemNote(new Uri(baseAddress, DocumentSearch.Path).ToString(), null, ReadingProblems.SearchFailed, problem));
            return false;
        }

        var now = clock.GetUtcNow();
        var known = await db.ConclusionDocuments.Where(d => found.Contains(d.Id)).Select(d => d.Id).ToListAsync(cancellationToken);
        db.ConclusionDocuments.AddRange(found.Except(known).Select(id => new ConclusionDocument { Id = id, BillNumber = bill.Number, FoundAt = now }));
        bill.ConclusionsSoughtAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Reads one conclusion, from e-seimas or, when its text is kept already, from that text; null when nothing but its lines on
    /// proposals had to be read again.
    /// </summary>
    private async Task<ConclusionOutcome?> ReadAsync(
        ParliamentDb db, Uri baseAddress, ConclusionDocument document, IReadOnlyList<CommitteeRef> current, CancellationToken cancellationToken)
    {
        var stored = document.Body is not null;
        byte[] body;
        if (stored)
        {
            body = ParliamentImporter.Decompress(document.Body!);
        }
        else
        {
            try
            {
                using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
                using var response = await client.GetAsync(new Uri(baseAddress, $"rs/legalact/TAK/{document.Id}/"), cancellationToken);
                response.EnsureSuccessStatusCode();
                body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            }
            catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
            {
                document.Attempts++;
                if (document.Attempts >= ConclusionRules.MaxAttempts)
                {
                    return Fail(document, null, ReadingProblems.FetchFailed, AgendaDocumentReader.Reason(ex));
                }

                return new ConclusionOutcome(document.Id, document.BillNumber, null, ConclusionDocumentStatuses.Pending, ReadingProblems.FetchFailed, AgendaDocumentReader.Reason(ex));
            }

            document.ReadAt = clock.GetUtcNow();
            document.Body = ParliamentImporter.Compress(body);
        }

        var html = System.Text.Encoding.UTF8.GetString(body);
        var parse = ConclusionParser.Parse(html);
        var otherBill = parse.BillNumber is not null && parse.BillNumber != document.BillNumber;
        // The lines of one that names another bill are on that bill's proposals.
        var opinions = otherBill ? [] : ConclusionOpinionParser.Read(document.Id, html);
        db.ConclusionOpinions.RemoveRange(await db.ConclusionOpinions.Where(o => o.DocumentId == document.Id).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        db.ConclusionOpinions.AddRange(opinions);
        (document.Day, document.OpinionsVersion) = (parse.Day, ConclusionOpinionParser.Version);
        if (otherBill)
        {
            return Fail(document, parse.Day, ReadingProblems.OtherBill, parse.BillNumber);
        }

        if (stored && document.Status is ConclusionDocumentStatuses.Saved or ConclusionDocumentStatuses.Skipped)
        {
            return null;
        }

        if (parse is { Additional: true, Failure: ReadingProblems.NoDecision or ReadingProblems.NoResult })
        {
            // Only on what came since the committee's conclusion: it decides on each proposal and on the bill nothing.
            (document.Status, document.Problem) = (ConclusionDocumentStatuses.Skipped, null);
            return new ConclusionOutcome(document.Id, document.BillNumber, parse.Day, ConclusionDocumentStatuses.Skipped, null, null);
        }

        if (!parse.Succeeded)
        {
            return Fail(document, parse.Day, parse.Failure!, parse.Detail);
        }

        if (parse.BillNumber is null)
        {
            return Fail(document, parse.Day, ReadingProblems.OtherBill, null);
        }

        if (ConclusionRules.Committee(parse.Committee!, current) is not { } committee)
        {
            return Fail(document, parse.Day, ReadingProblems.NoCommittee, parse.Committee);
        }

        var day = parse.Day!.Value;
        if (!CommitteeEntryRules.ConclusionDayAccepted(day, VilniusTime.Today(clock)))
        {
            (document.Status, document.Problem) = (ConclusionDocumentStatuses.Skipped, null);
            return new ConclusionOutcome(document.Id, document.BillNumber, day, ConclusionDocumentStatuses.Skipped, null, null);
        }

        var saved = await committees.SaveConclusionAsync(
            new CommitteeConclusionInput(document.BillNumber, committee.Slug, day, parse.Decision!, parse.Consensus, parse.For, parse.Against, parse.Abstain,
                AgendaDocumentReader.PortalAddress(document.Id)),
            null,
            cancellationToken);
        if (!saved.IsSuccess)
        {
            return Fail(document, day, ReadingProblems.Refused, saved.Error!.Code);
        }

        document.Status = ConclusionDocumentStatuses.Saved;
        document.Problem = null;
        return new ConclusionOutcome(document.Id, document.BillNumber, day, ConclusionDocumentStatuses.Saved, null, null);
    }

    private static ConclusionOutcome Fail(ConclusionDocument document, DateOnly? day, string problem, string? detail)
    {
        document.Status = ConclusionDocumentStatuses.Failed;
        document.Problem = problem;
        return new ConclusionOutcome(document.Id, document.BillNumber, day, ConclusionDocumentStatuses.Failed, problem, detail);
    }

    /// <summary>
    /// One bill's conclusions are looked up and read by one run at a time, the worker's or a moderator's: a PostgreSQL session
    /// advisory lock on the context's own connection, given back when disposed; null when another holds it.
    /// </summary>
    private sealed class BillLock(ParliamentDb db, string name) : IAsyncDisposable
    {
        public static async Task<BillLock?> TryTakeAsync(ParliamentDb db, string billNumber, CancellationToken cancellationToken)
        {
            var name = "parliament.conclusions:" + billNumber;
            await db.Database.OpenConnectionAsync(cancellationToken);
            var taken = false;
            try
            {
                taken = (await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended({name}, 0)) AS \"Value\"").ToListAsync(cancellationToken))[0];
                return taken ? new BillLock(db, name) : null;
            }
            finally
            {
                if (!taken)
                {
                    await db.Database.CloseConnectionAsync();
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({name}, 0))", CancellationToken.None);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}
