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
    /// The current committee whose name is <paramref name="written"/> (the conclusion's heading, any case and spacing), or
    /// null.
    /// </summary>
    public static CommitteeRef? Committee(string written, IEnumerable<CommitteeRef> committees) =>
        committees.FirstOrDefault(c => string.Equals(Normal(c.Name), Normal(written), StringComparison.Ordinal));

    private static string Normal(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}

/// <summary>
/// Design 8.32.3, "Reading the conclusions", run by the worker: reads each main committee's conclusion the import found
/// linked to a bill (<see cref="ConclusionDocument"/>) from e-seimas once, keeps its text raw, and saves it as the bill's
/// conclusion by the system (<see cref="ICommitteeWork.SaveConclusionAsync"/> with no staff member) when it names the bill,
/// a current committee, its date, one of the three decisions and the vote. A conclusion it cannot read or match is noted
/// for <c>/seimo-duomenys</c> and changes nothing. Its lines on MPs' proposals are read with it (<see cref="ConclusionOpinionParser"/>,
/// design 8.33.2), whether or not the rest could be; and first the older conclusions of the bills with proposals are looked up.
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
            if (await ReadAsync(db, baseAddress, document, current, cancellationToken) is not { } outcome)
            {
                await db.SaveChangesAsync(cancellationToken); // only its lines on proposals were read again
                continue;
            }

            outcomes.Add(outcome);
            if (outcome.Problem is { } problem)
            {
                notes.Add(new ReadingProblemNote(AgendaDocumentReader.PortalAddress(document.Id), outcome.Day, problem, outcome.Detail));
                logger.LogError("Committee conclusion {Document} for {Bill}: {Problem} {Detail}", document.Id, document.BillNumber, problem, outcome.Detail);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.CommitteeConclusion, notes, cancellationToken);
        logger.LogInformation(
            "Committee conclusions read: {Documents}, saved {Saved}", outcomes.Count, outcomes.Count(o => o.Status == ConclusionDocumentStatuses.Saved));
        return outcomes;
    }

    /// <summary>
    /// Design 8.33.2: looks up the conclusions of the bills with proposals of the MPs that the Seimas has not voted on finally, by
    /// their number in e-seimas's document search, and notes those not known yet as the import does. The open data names only a
    /// day's changed documents, so the older are found only so. The bills planned soonest go first; a failed search ends the round.
    /// </summary>
    private async Task SeekAsync(ParliamentDb db, Uri baseAddress, List<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = await db.Bills
            .Where(b => (b.ConclusionsSoughtAt == null || b.ConclusionsSoughtAt < now - ConclusionRules.SeekAgainAfter)
                && db.BillProposals.Any(p => p.BillId == b.Id && p.GoneAt == null && !p.Withdrawn && db.BillProposalAuthors.Any(a => a.ProposalId == p.Id))
                && !db.VoteBills.Any(vb => vb.BillId == b.Id && db.Votes.Any(v => v.Id == vb.VoteId && v.Kind == VoteKind.StageResult && v.Stage == BillStage.Adoption)))
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        var planned = await agenda.ForBillsAsync(due.Select(b => b.Number).ToList(), cancellationToken);
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        foreach (var bill in due.OrderBy(b => planned.TryGetValue(b.Number, out var date) ? date.Date : DateOnly.MaxValue)
                     .ThenBy(b => b.ConclusionsSoughtAt ?? DateTimeOffset.MinValue).ThenBy(b => b.Number, StringComparer.Ordinal).Take(ConclusionRules.SoughtPerRun))
        {
            var (answer, problem) = await DocumentSearch.RunAsync(client, baseAddress, form => BillSearch.Request(form, bill.Number), cancellationToken);
            if ((problem is null ? BillSearch.Conclusions(answer, bill.Number) : null) is not { } found)
            {
                problem ??= "no-results";
                logger.LogWarning("Conclusions on {Bill}: the search failed: {Problem}", bill.Number, problem);
                notes.Add(new ReadingProblemNote(new Uri(baseAddress, DocumentSearch.Path).ToString(), null, ReadingProblems.SearchFailed, problem));
                break;
            }

            var known = await db.ConclusionDocuments.Where(d => found.Contains(d.Id)).Select(d => d.Id).ToListAsync(cancellationToken);
            db.ConclusionDocuments.AddRange(found.Except(known).Select(id => new ConclusionDocument { Id = id, BillNumber = bill.Number, FoundAt = now }));
            bill.ConclusionsSoughtAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }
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
        var opinions = ConclusionOpinionParser.Read(document.Id, html);
        db.ConclusionOpinions.RemoveRange(await db.ConclusionOpinions.Where(o => o.DocumentId == document.Id).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        db.ConclusionOpinions.AddRange(opinions);
        (document.Day, document.OpinionsVersion) = (parse.Day, ConclusionOpinionParser.Version);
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

        if (parse.BillNumber != document.BillNumber)
        {
            return Fail(document, parse.Day, ReadingProblems.OtherBill, parse.BillNumber);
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
}
