using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Import.Debates;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Proposals;

/// <summary>
/// Design 8.33.3, run by the worker: for open proposals without a description (<see cref="ProposalDescriptionRules.Order"/>),
/// reads the proposal's document from e-seimas, asks the AI provider for a short title and what would change with the public
/// prompt <c>proposal-description.prompt.md</c>, and stores the two when they are in its fixed form, never over one that is
/// there or that a moderator removed. Off while <c>ESeimas:BaseAddress</c> is empty, no provider is configured or
/// <c>Ai:ProposalsPerDay</c> is 0; at most that many asks a Vilnius day, counted with nothing else.
/// </summary>
internal sealed class ProposalDescriptionReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    IPlannedAgenda agenda,
    BillProposalReads proposals,
    IAiAssistant assistant,
    ISettings settings,
    TimeProvider clock,
    ILogger<ProposalDescriptionReader> logger) : IProposalDescriptionRun
{
    public async Task<IReadOnlyList<ProposalDescriptionOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress || !assistant.IsConfigured)
        {
            return [];
        }

        var perDay = await settings.GetAsync(SettingKeys.AiProposalsPerDay, cancellationToken);
        if (perDay == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        var askedToday = await db.ProposalAttempts.CountAsync(a => a.AskedProvider && a.TriedAt >= dayStart, cancellationToken);
        var left = Math.Min(ProposalDescriptionRules.PerRun, perDay - askedToday);
        if (left <= 0)
        {
            return [];
        }

        var queue = await QueueAsync(db, now, cancellationToken);
        var outcomes = new List<ProposalDescriptionOutcome>();
        var notes = new List<ReadingProblemNote>();
        using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
        foreach (var item in queue.Take(left))
        {
            var (outcome, detail, title, text) = await DescribeAsync(client, baseAddress, item, notes, cancellationToken);
            var saved = await StoreAsync(item.Id, outcome, title, text, asked: outcome is not (ProposalAttemptOutcomes.NoText or ProposalAttemptOutcomes.NotFetched or ProposalAttemptOutcomes.TooLong) && detail != Empty, cancellationToken);
            if (saved)
            {
                outcomes.Add(new ProposalDescriptionOutcome(item.Id, item.BillNumber, outcome, detail));
            }
        }

        if (notes.Count > 0)
        {
            foreach (var note in notes)
            {
                logger.LogWarning("Proposal {Address}: {Problem} {Detail}", note.Address, note.Code, note.Detail);
            }

            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.ProposalText, notes, cancellationToken);
        }

        logger.LogInformation(
            "Proposal descriptions: {Tried} tried, {Saved} saved, {Waiting} waiting",
            outcomes.Count, outcomes.Count(o => o.Outcome == ProposalAttemptOutcomes.Saved), queue.Count - Math.Min(left, queue.Count));
        return outcomes;
    }

    /// <summary>The detail of a document without text: the provider was not asked.</summary>
    private const string Empty = "empty";

    private sealed record QueueItem(Guid Id, string BillNumber, string BillTitle, string Url);

    /// <summary>The open proposals without a description that may be tried now, in the order they are.</summary>
    private async Task<IReadOnlyList<QueueItem>> QueueAsync(ParliamentDb db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The newest fifty of a bill are chosen among all its open ones, described or not, so that the older are never reached.
        var facts = (await proposals.FactsAsync(db, p => !p.Withdrawn, cancellationToken)).Where(f => f.Facts.Open).ToList();
        var planned = await agenda.ForBillsAsync(facts.Select(f => f.Facts.BillNumber).Distinct().ToList(), cancellationToken);
        var waiting = (await db.ProposalAttempts.AsNoTracking().Where(a => a.NextAt == null || a.NextAt > now).Select(a => a.ProposalId).ToListAsync(cancellationToken))
            .ToHashSet();
        var described = facts.Where(f => f.Facts.Described).Select(f => f.Facts.Id).ToHashSet();
        var ids = ProposalDescriptionRules.Order(facts.Select(f => new ProposalToDescribe(
                f.Facts.Id, f.BillId, f.Facts.RegisteredOn, planned.TryGetValue(f.Facts.BillNumber, out var date) ? date.Date : null)))
            .Select(p => p.Id)
            .Where(id => !described.Contains(id) && !waiting.Contains(id))
            .Take(ProposalDescriptionRules.PerRun)
            .ToList();
        var rows = await (from p in db.BillProposals.AsNoTracking()
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          where ids.Contains(p.Id)
                          select new QueueItem(p.Id, b.Number, b.Title, p.Url)).ToDictionaryAsync(p => p.Id, cancellationToken);
        return ids.Where(rows.ContainsKey).Select(id => rows[id]).ToList();
    }

    private async Task<(string Outcome, string? Detail, string? Title, string? Text)> DescribeAsync(
        HttpClient client, Uri baseAddress, QueueItem item, List<ReadingProblemNote> notes, CancellationToken cancellationToken)
    {
        // Proposals and stenograms are both e-seimas TAK documents.
        if (StenogramParts.DocumentId(item.Url) is not { } document)
        {
            return (ProposalAttemptOutcomes.NoText, "address", null, null);
        }

        string text;
        try
        {
            using var response = await client.GetAsync(new Uri(baseAddress, $"rs/legalact/TAK/{document}/"), cancellationToken);
            response.EnsureSuccessStatusCode();
            text = ProposalPages.MarkedText(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            var reason = AgendaDocumentReader.Reason(ex);
            notes.Add(new ReadingProblemNote(AgendaDocumentReader.PortalAddress(document), null, ReadingProblems.FetchFailed, reason));
            return (ProposalAttemptOutcomes.NotFetched, reason, null, null);
        }

        if (text.Length == 0)
        {
            return (ProposalAttemptOutcomes.NotEnough, Empty, null, null);
        }

        if (text.Length > ProposalDescriptionRules.DocumentMaxLength)
        {
            return (ProposalAttemptOutcomes.TooLong, null, null, null);
        }

        var answer = await assistant.DescribeProposalAsync(new ProposalSource(item.BillNumber, item.BillTitle, text), cancellationToken);
        if (!answer.IsSuccess)
        {
            logger.LogWarning("Proposal {Proposal} of {Bill} not described: {Error}", item.Id, item.BillNumber, answer.Error!.Code);
            return (ProposalAttemptOutcomes.Failed, answer.Error.Code, null, null);
        }

        var (title, description, notEnough) = ProposalDescriptionRules.Read(answer.Value);
        return notEnough ? (ProposalAttemptOutcomes.NotEnough, null, null, null)
            : title is null ? (ProposalAttemptOutcomes.Failed, "form", null, null)
            : (ProposalAttemptOutcomes.Saved, null, title, description);
    }

    /// <summary>
    /// The try and, when it succeeded, the description, in one transaction under the proposal's row lock; false when a moderator
    /// wrote or removed its description meanwhile: theirs stays, and only the provider's ask is counted for the day.
    /// </summary>
    private async Task<bool> StoreAsync(Guid id, string outcome, string? title, string? text, bool asked, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM parliament.bill_proposal WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        var attempt = await db.ProposalAttempts.FirstOrDefaultAsync(a => a.ProposalId == id, cancellationToken);
        if (locked.Count == 0)
        {
            return false;
        }

        if (attempt?.Outcome == ProposalAttemptOutcomes.Moderator)
        {
            if (asked)
            {
                (attempt.AskedProvider, attempt.TriedAt) = (true, now);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return false;
        }

        if (attempt is null)
        {
            attempt = new ProposalAttempt { ProposalId = id };
            db.ProposalAttempts.Add(attempt);
        }

        attempt.NextAt = ProposalDescriptionRules.NextAt(outcome, attempt.Outcome, now);
        attempt.TriedAt = now;
        attempt.Outcome = outcome;
        attempt.AskedProvider = asked;
        if (outcome == ProposalAttemptOutcomes.Saved && !await db.ProposalDescriptions.AnyAsync(d => d.ProposalId == id, cancellationToken))
        {
            db.ProposalDescriptions.Add(new ProposalDescription
            {
                ProposalId = id, Title = title!, Text = text!, Source = DescriptionSources.Ai, WrittenAt = now, FirstWrittenAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
