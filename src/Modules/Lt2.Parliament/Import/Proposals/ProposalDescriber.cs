using System.Text.Json;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Import.Debates;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Proposals;

/// <summary>A proposal whose document is read, with what the provider is told of its bill.</summary>
internal sealed record ProposalToRead(Guid Id, string BillNumber, string BillTitle, string Url);

/// <summary>Why a proposal's description was not asked for (design 8.33.3).</summary>
internal static class ProposalAskRefusals
{
    /// <summary>The day's number (<c>Ai:ProposalsPerDay</c>) is used up.</summary>
    public const string Limit = "limit";

    /// <summary>The provider was asked about this proposal today.</summary>
    public const string AskedToday = "asked-today";

    /// <summary>It has a description.</summary>
    public const string Described = "described";

    /// <summary>A moderator wrote or removed its description, so the server does not write it by itself; or it is gone.</summary>
    public const string Moderated = "moderated";
}

/// <summary>What became of one try: how it ended (<see cref="ProposalAttemptOutcomes"/>) and why, or why nothing was asked.</summary>
internal sealed record ProposalTry(string? Outcome, string? Detail, string? Refusal);

/// <summary>
/// One proposal's description from its e-seimas document (design 8.33.3), for the worker's run and for a moderator who asks for it:
/// takes a place in the day's number, reads the document, asks the AI provider for a short title and what would change with the
/// public prompt <c>proposal-description.prompt.md</c>, and stores the two when they are in its fixed form, never over a
/// description that is there. The worker does not touch one a moderator wrote or removed; a moderator may ask for that one too.
/// </summary>
internal sealed class ProposalDescriber(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    IAiAssistant assistant,
    IAuditLog audit,
    TimeProvider clock,
    ILogger<ProposalDescriber> logger)
{
    /// <summary>
    /// A place taken in the day's number: when (which also tells this try from a later one of the same proposal), how many changes
    /// moderators had made by then, and how the try before it ended.
    /// </summary>
    private sealed record Place(DateTimeOffset TakenAt, int ModeratorChanges, string? Previous);

    /// <summary>Whether there is an e-seimas to read and a provider to ask.</summary>
    public bool CanDescribe => options.Value.BaseAddress is not null && assistant.IsConfigured;

    /// <summary>The provider's asks of the Vilnius day of <paramref name="now"/>, moderators' included: a proposal is asked about once a day at most.</summary>
    public static Task<int> AskedTodayAsync(ParliamentDb db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        return db.ProposalAttempts.CountAsync(a => a.AskedProvider && a.TriedAt >= dayStart, cancellationToken);
    }

    /// <summary>Describes one proposal; <paramref name="moderator"/> is who asked for it, null for the worker's own run.</summary>
    public async Task<ProposalTry> RunAsync(ProposalToRead item, int perDay, StaffActor? moderator, CancellationToken cancellationToken)
    {
        var (refusal, place) = await ReserveAsync(item, perDay, moderator, cancellationToken);
        if (place is null)
        {
            return new ProposalTry(null, null, refusal);
        }

        var (outcome, detail, document) = await DocumentAsync(item, cancellationToken);
        string? title = null, text = null;
        if (document is not null)
        {
            (refusal, place) = await KeepAsync(item.Id, place, perDay, cancellationToken);
            if (place is null)
            {
                return new ProposalTry(null, null, refusal);
            }

            (outcome, detail, title, text) = await AskAsync(item, document, cancellationToken);
        }

        return await StoreAsync(item.Id, outcome, title, text, document is not null, place, cancellationToken) is { } taken
            ? new ProposalTry(null, null, taken)
            : new ProposalTry(outcome, detail, null);
    }

    /// <summary>
    /// Takes the proposal's place in the day's number before anything is read, under the number's advisory lock, so that the
    /// worker and moderators together never ask more than it; given back when the provider was not asked after all. A moderator's
    /// ask is audited here. Returns the place, or why there is none.
    /// </summary>
    private async Task<(string? Refusal, Place? Place)> ReserveAsync(ProposalToRead item, int perDay, StaffActor? moderator, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsksAsync(db, cancellationToken);
        var now = Now();
        if (!await LockAsync(db, item.Id, cancellationToken))
        {
            return (ProposalAskRefusals.Moderated, null);
        }

        if (await db.ProposalDescriptions.AnyAsync(d => d.ProposalId == item.Id, cancellationToken))
        {
            return (ProposalAskRefusals.Described, null);
        }

        var attempt = await db.ProposalAttempts.FirstOrDefaultAsync(a => a.ProposalId == item.Id, cancellationToken);
        var moderated = attempt?.Outcome == ProposalAttemptOutcomes.Moderator;
        if (moderated && moderator is null)
        {
            return (ProposalAskRefusals.Moderated, null);
        }

        if (attempt is { AskedProvider: true } && attempt.TriedAt >= VilniusTime.StartOf(VilniusTime.DateOf(now)))
        {
            return (ProposalAskRefusals.AskedToday, null);
        }

        if (await AskedTodayAsync(db, now, cancellationToken) >= perDay)
        {
            return (ProposalAskRefusals.Limit, null);
        }

        var previous = attempt?.Outcome;
        if (attempt is null)
        {
            attempt = new ProposalAttempt { ProposalId = item.Id, Outcome = ProposalAttemptOutcomes.Failed };
            db.ProposalAttempts.Add(attempt);
        }

        (attempt.AskedProvider, attempt.TriedAt) = (true, now);
        if (!moderated)
        {
            // Another run leaves it alone while this one reads it, and a run that dies here counts as a failed one.
            attempt.NextAt = ProposalDescriptionRules.NextAt(ProposalAttemptOutcomes.Failed, previous, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (moderator is not null)
        {
            await audit.WriteAsync(
                new AuditEntry("moderation.proposal.ai", moderator.UserId, moderator.Role, "proposal:" + item.Id,
                    JsonSerializer.SerializeToElement(new { bill = item.BillNumber }, JsonSerializerOptions.Web), moderator.IpHash),
                transaction.GetDbTransaction(),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (null, new Place(now, attempt.ModeratorChanges, previous));
    }

    /// <summary>
    /// Just before the provider is asked: whether the place still holds, since the document may have taken long to come. It is given
    /// back when the proposal was described, or a moderator changed its description, meanwhile. Taken before midnight, it moves to
    /// the new Vilnius day, when that has one left: the ask counts towards the day it is made on.
    /// </summary>
    private async Task<(string? Refusal, Place? Place)> KeepAsync(Guid id, Place place, int perDay, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsksAsync(db, cancellationToken);
        var now = Now();
        if (!await LockAsync(db, id, cancellationToken) || await db.ProposalAttempts.FirstOrDefaultAsync(a => a.ProposalId == id, cancellationToken) is not { } attempt)
        {
            return (ProposalAskRefusals.Moderated, null);
        }

        if (attempt.TriedAt != place.TakenAt)
        {
            return (ProposalAskRefusals.AskedToday, null); // another try took it on the new day
        }

        var otherDay = VilniusTime.DateOf(place.TakenAt) != VilniusTime.DateOf(now);
        var refusal = await db.ProposalDescriptions.AnyAsync(d => d.ProposalId == id, cancellationToken) ? ProposalAskRefusals.Described
            : attempt.ModeratorChanges != place.ModeratorChanges ? ProposalAskRefusals.Moderated
            : otherDay && await AskedTodayAsync(db, now, cancellationToken) >= perDay ? ProposalAskRefusals.Limit
            : null;
        if (refusal is not null)
        {
            attempt.AskedProvider = false;
            if (refusal == ProposalAskRefusals.Limit && attempt.NextAt is not null)
            {
                attempt.NextAt = now; // nothing was tried: due as before
            }
        }
        else if (otherDay)
        {
            attempt.TriedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return refusal is not null ? (refusal, null) : (null, place with { TakenAt = attempt.TriedAt });
    }

    /// <summary>Now, as the database keeps it (whole microseconds), so that a stored time equals the one held.</summary>
    private DateTimeOffset Now()
    {
        var now = clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    /// <summary>The day's number is counted by one at a time.</summary>
    private static Task<int> LockAsksAsync(ParliamentDb db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('parliament.proposal-asks', 0))", cancellationToken);

    private static async Task<bool> LockAsync(ParliamentDb db, Guid id, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM parliament.bill_proposal WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken)).Count > 0;

    /// <summary>The document's text to ask the provider about, or how the try ends without one; a document e-seimas did not give is noted for <c>/seimo-duomenys</c>.</summary>
    private async Task<(string Outcome, string? Detail, string? Document)> DocumentAsync(ProposalToRead item, CancellationToken cancellationToken)
    {
        // Proposals and stenograms are both e-seimas TAK documents.
        if (options.Value.BaseAddress is not { } baseAddress || StenogramParts.DocumentId(item.Url) is not { } document)
        {
            return (ProposalAttemptOutcomes.NoText, "address", null);
        }

        string text;
        try
        {
            using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
            using var response = await client.GetAsync(new Uri(baseAddress, $"rs/legalact/TAK/{document}/"), cancellationToken);
            response.EnsureSuccessStatusCode();
            text = MarkedText.Of(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            var note = new ReadingProblemNote(AgendaDocumentReader.PortalAddress(document), null, ReadingProblems.FetchFailed, AgendaDocumentReader.Reason(ex));
            logger.LogWarning("Proposal {Address}: {Problem} {Detail}", note.Address, note.Code, note.Detail);
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.ProposalText, [note], cancellationToken);
            return (ProposalAttemptOutcomes.NotFetched, note.Detail, null);
        }

        return text.Length == 0 ? (ProposalAttemptOutcomes.NotEnough, "empty", null)
            : text.Length > ProposalDescriptionRules.DocumentMaxLength ? (ProposalAttemptOutcomes.TooLong, null, null)
            : ("", null, text);
    }

    /// <summary>The provider's answer to the document.</summary>
    private async Task<(string Outcome, string? Detail, string? Title, string? Text)> AskAsync(ProposalToRead item, string document, CancellationToken cancellationToken)
    {
        var answer = await assistant.DescribeProposalAsync(new ProposalSource(item.BillNumber, item.BillTitle, document), cancellationToken);
        if (!answer.IsSuccess)
        {
            logger.LogWarning("Proposal {Proposal} of {Bill} not described: {Error}", item.Id, item.BillNumber, answer.Error!.Code);
            return (ProposalAttemptOutcomes.Failed, answer.Error.Code, null, null);
        }

        var (title, description, notEnough) = ProposalDescriptionRules.Read(answer.Value.Text);
        return notEnough ? (ProposalAttemptOutcomes.NotEnough, null, null, null)
            : title is null ? (ProposalAttemptOutcomes.Failed, "form", null, null)
            : (ProposalAttemptOutcomes.Saved, null, title, description);
    }

    /// <summary>
    /// The try and, when it succeeded, the description, in one transaction under the proposal's row lock; a refusal when a
    /// moderator wrote or removed its description meanwhile, or another try took its place on a new day: theirs stays. An ask counts
    /// towards the day it was made on, whenever the answer came.
    /// </summary>
    private async Task<string?> StoreAsync(Guid id, string outcome, string? title, string? text, bool asked, Place place, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAsync(db, id, cancellationToken) || await db.ProposalAttempts.FirstOrDefaultAsync(a => a.ProposalId == id, cancellationToken) is not { } attempt)
        {
            return ProposalAskRefusals.Moderated;
        }

        if (attempt.TriedAt != place.TakenAt)
        {
            return ProposalAskRefusals.AskedToday;
        }

        attempt.AskedProvider = asked;
        var described = await db.ProposalDescriptions.AnyAsync(d => d.ProposalId == id, cancellationToken);
        var moderated = attempt.Outcome == ProposalAttemptOutcomes.Moderator;
        string? taken = described ? ProposalAskRefusals.Described
            : attempt.ModeratorChanges != place.ModeratorChanges ? ProposalAskRefusals.Moderated
            : null;

        // One a moderator removed stays theirs when the try they asked for gave nothing: the worker leaves it alone.
        if (taken is null && (!moderated || outcome == ProposalAttemptOutcomes.Saved))
        {
            attempt.Outcome = outcome;
            attempt.NextAt = ProposalDescriptionRules.NextAt(outcome, place.Previous, now);
        }

        if (taken is null && outcome == ProposalAttemptOutcomes.Saved)
        {
            db.ProposalDescriptions.Add(new ProposalDescription
            {
                ProposalId = id, Title = title!, Text = text!, Source = DescriptionSources.Ai, WrittenAt = now, FirstWrittenAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return taken;
    }
}
