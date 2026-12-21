using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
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
/// for <c>/seimo-duomenys</c> and changes nothing.
/// </summary>
internal sealed class ConclusionReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    ICommitteeWork committees,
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
        var pending = await db.ConclusionDocuments.Where(d => d.Status == ConclusionDocumentStatuses.Pending)
            .OrderBy(d => d.FoundAt).Take(ConclusionRules.PerRun).ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return [];
        }

        var current = await committees.CommitteesAsync(cancellationToken);
        var outcomes = new List<ConclusionOutcome>();
        var notes = new List<ReadingProblemNote>();
        foreach (var document in pending)
        {
            var outcome = await ReadAsync(baseAddress, document, current, cancellationToken);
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

    private async Task<ConclusionOutcome> ReadAsync(Uri baseAddress, ConclusionDocument document, IReadOnlyList<CommitteeRef> current, CancellationToken cancellationToken)
    {
        byte[] body;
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
        var parse = ConclusionParser.Parse(System.Text.Encoding.UTF8.GetString(body));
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
            document.Status = ConclusionDocumentStatuses.Skipped;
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
