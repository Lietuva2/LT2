using Lt2.Parliament.Application;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.Client;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.SharedKernel.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lt2.Parliament.Import.Debates;

/// <summary>Design 8.29.4, "Summaries from the stenogram": the limits of the server's debate summaries. Pure.</summary>
internal static class DebateSummaryRules
{
    /// <summary>Items the provider is asked about in one run, as the moderators' scheduled task did.</summary>
    public const int PerRun = 15;

    /// <summary>
    /// Stenograms that may fail in one run before it leaves the older debates for the next: while e-seimas does not answer, each
    /// would use up one of a debate's two tries.
    /// </summary>
    public const int FailuresPerRun = 2;

    /// <summary>When an item may be tried again after a try that ended so (null: not again).</summary>
    public static DateTimeOffset? NextAt(string outcome, DateTimeOffset now) => outcome switch
    {
        DebateAttemptOutcomes.Saved or DebateAttemptOutcomes.NobodySpoke => null,
        DebateAttemptOutcomes.NotFound => now.AddDays(7),
        _ => now.AddDays(1),
    };

    /// <summary>
    /// Whether summaries that hold questions without answers may be written again now: at most two tries, the second when
    /// <see cref="NextAt"/> says, so a debate whose answers cannot be read keeps the summaries it has.
    /// </summary>
    public static bool MayRewrite(DateTimeOffset? lastTriedAt, DateTimeOffset? nextAt, DateTimeOffset now) =>
        !WasRewriteTried(lastTriedAt) || nextAt <= now;

    /// <summary>The last try was already a rewrite: every try before the answers came was for the first summaries.</summary>
    public static bool WasRewriteTried(DateTimeOffset? lastTriedAt) => lastTriedAt >= DebateRules.AnswersSince;

    /// <summary>A stage as the stenogram writes it, for the prompt.</summary>
    public static string? StageWord(string? stage) => stage switch
    {
        BillStages.Presentation => "pateikimas",
        BillStages.Consideration => "svarstymas",
        BillStages.Adoption => "priėmimas",
        _ => null,
    };
}

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram", run by the worker: for the debates "Kalbos be santraukų" lists, reads each
/// sitting's stenogram from e-seimas once a run (its address from the open data, <c>sitting.stenogram_url</c>), finds the
/// item's part by its bill's number and stage, there or in another stenogram of that day (an item moved to another sitting
/// stays listed under its own), or, for an item without a bill number, by the time its first speech began, asks the AI
/// provider for each speaker's summary, motive and answer with the public prompt
/// <c>debate-summary.prompt.md</c>, and saves them through <see cref="IDebateSummaries"/> by the system ("Sukurta DI
/// · žmonių neperžiūrėta"), never over summaries someone saved. After them, with what is left of the run, it writes again the
/// AI summaries from before answers stood under their questions (<see cref="DebateRules.IsRewritten"/>), and then the debates from
/// before that list's days on bills still in the Seimas that have no summaries, each tried twice at most. Off while <c>ESeimas:BaseAddress</c> is empty, no provider is
/// configured or <c>Ai:SummariesPerDay</c> is 0; at most that many asks a Vilnius day, counted with nothing else.
/// </summary>
internal sealed class DebateSummaryReader(
    IHttpClientFactory http,
    IOptions<ESeimasOptions> options,
    IDbContextFactory<ParliamentDb> contexts,
    IDebateSummaries debates,
    IAiAssistant assistant,
    ISettings settings,
    TimeProvider clock,
    ILogger<DebateSummaryReader> logger) : IDebateSummaryRun
{
    public async Task<IReadOnlyList<DebateSummaryOutcome>> RunAsync(CancellationToken cancellationToken)
    {
        if (options.Value.BaseAddress is not { } baseAddress || !assistant.IsConfigured)
        {
            return [];
        }

        var perDay = await settings.GetAsync(SettingKeys.AiSummariesPerDay, cancellationToken);
        if (perDay == 0)
        {
            return [];
        }

        // New debates first, then the older summaries to write again, then the older debates without summaries.
        var queue = (await debates.QueueAsync(cancellationToken)).Select(q => (Item: q, Rewrite: (DebateRewriteItem?)null, IsNew: true))
            .Concat((await debates.RewritesAsync(cancellationToken)).Select(r => (Item: r.Debate, Rewrite: (DebateRewriteItem?)r, IsNew: false)))
            .Concat((await debates.OlderAsync(cancellationToken)).Select(q => (Item: q, Rewrite: (DebateRewriteItem?)null, IsNew: false)))
            .ToList();
        if (queue.Count == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var dayStart = VilniusTime.StartOf(VilniusTime.DateOf(now));
        var askedToday = await db.DebateAttempts.CountAsync(a => a.AskedProvider && a.TriedAt >= dayStart, cancellationToken);
        var left = Math.Min(DebateSummaryRules.PerRun, perDay - askedToday);
        if (left <= 0)
        {
            return [];
        }

        var voteIds = queue.Select(q => q.Item.VoteId).ToList();
        var rows = (await (from v in db.Votes.AsNoTracking()
                           join i in db.AgendaItems on v.AgendaItemId equals i.Id
                           join s in db.Sittings on i.SittingId equals s.Id
                           where voteIds.Contains(v.Id)
                           select new { VoteId = v.Id, ItemId = i.Id, s.StenogramUrl, s.StartsAt }).ToListAsync(cancellationToken))
            .ToDictionary(r => r.VoteId);
        var itemIds = rows.Values.Select(r => r.ItemId).ToList();
        var attempts = await db.DebateAttempts.AsNoTracking().Where(a => itemIds.Contains(a.AgendaItemId)).ToDictionaryAsync(a => a.AgendaItemId, cancellationToken);

        // The day's stenograms, for an item its own sitting's stenogram does not hold.
        var days = rows.Values.Where(r => r.StartsAt is not null).Select(r => VilniusTime.DateOf(r.StartsAt!.Value)).Distinct().ToList();
        var byDay = new Dictionary<DateOnly, IReadOnlyList<string>>();
        foreach (var d in days)
        {
            var (from, to) = (VilniusTime.StartOf(d), VilniusTime.StartOf(d.AddDays(1)));
            byDay[d] = (await db.Sittings.AsNoTracking()
                    .Where(s => s.StartsAt >= from && s.StartsAt < to && s.StenogramUrl != null)
                    .OrderBy(s => s.StartsAt).Select(s => s.StenogramUrl).ToListAsync(cancellationToken))
                .Select(StenogramParts.DocumentId).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        }

        var stenograms = new Dictionary<string, (IReadOnlyList<StenogramPart>? Parts, string? Problem)>(StringComparer.Ordinal);
        var outcomes = new List<DebateSummaryOutcome>();
        var notes = new List<ReadingProblemNote>();
        var asked = 0;
        foreach (var (item, rewrite, isNew) in queue)
        {
            var isOlder = rewrite is null && !isNew;
            if (asked >= left || (isOlder && stenograms.Values.Count(s => s.Problem is not null) >= DebateSummaryRules.FailuresPerRun))
            {
                break;
            }

            if (!rows.TryGetValue(item.VoteId, out var row))
            {
                continue;
            }

            var last = attempts.GetValueOrDefault(row.ItemId);
            if (rewrite is null ? last is not null && (last.NextAt is null || last.NextAt > now) : !DebateSummaryRules.MayRewrite(last?.TriedAt, last?.NextAt, now))
            {
                continue;
            }

            var again = isNew || (isOlder ? last is null : !DebateSummaryRules.WasRewriteTried(last?.TriedAt));

            // The stenogram is published the next working day or so; until the open data links it, the item waits.
            if (StenogramParts.DocumentId(row.StenogramUrl ?? rewrite?.StenogramUrl) is not { } stenogramId)
            {
                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Waiting, null, null));
                continue;
            }

            DateOnly? day = row.StartsAt is { } startsAt ? VilniusTime.DateOf(startsAt) : null;
            var others = day is { } sittingDay ? byDay[sittingDay].Where(id => id != stenogramId) : [];
            string? part = null;
            string? problem = null;
            var portal = AgendaDocumentReader.PortalAddress(stenogramId);
            var ofTheDay = new List<(string Id, StenogramPart Part)>();
            foreach (var id in others.Prepend(stenogramId))
            {
                if (!stenograms.TryGetValue(id, out var stenogram))
                {
                    stenogram = await StenogramAsync(baseAddress, id, cancellationToken);
                    stenograms[id] = stenogram;
                    // New debates come first, so a stenogram one of them needs is noted; one only older ones need is not.
                    if (isNew && stenogram.Problem is { } failure)
                    {
                        notes.Add(new ReadingProblemNote(AgendaDocumentReader.PortalAddress(id), day, ReadingProblems.FetchFailed, failure));
                    }
                }

                problem ??= stenogram.Problem;
                if (stenogram.Parts is not { } parts)
                {
                    // The others are looked through only when its own was read.
                    if (id == stenogramId)
                    {
                        break;
                    }
                }
                else if (item.BillNumber is not { } number)
                {
                    ofTheDay.AddRange(parts.Select(p => (id, p)));
                }
                else if (StenogramParts.Find(parts, number, item.Stage) is { } found)
                {
                    (part, portal) = (found, AgendaDocumentReader.PortalAddress(id));
                    break;
                }
            }

            // A stenogram that could not be read may be the one that holds the item.
            if (part is null && problem is not null)
            {
                if (!isNew)
                {
                    await AttemptAsync(db, row.ItemId, DebateAttemptOutcomes.Failed, askedProvider: false, again, now, cancellationToken);
                }

                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Waiting, ReadingProblems.FetchFailed, problem));
                continue;
            }

            var state = await debates.StateAsync(item.VoteId, cancellationToken);
            if (!state.IsSuccess || state.Value.Debate.Speakers.Count == 0)
            {
                continue;
            }

            var speakers = state.Value.Debate.Speakers;
            if (item.BillNumber is null && state.Value.Debate.From is { } from
                && StenogramParts.RunningAt(ofTheDay.Select(p => p.Part), VilniusTime.TimeOf(from), speakers.Select(s => s.Name).ToList()) is { } running)
            {
                (part, portal) = (running.Text, AgendaDocumentReader.PortalAddress(ofTheDay.First(p => ReferenceEquals(p.Part, running)).Id));
            }

            if (part is null || part.Length > StenogramParts.MaxLength)
            {
                if (isNew)
                {
                    notes.Add(new ReadingProblemNote(portal, day, ReadingProblems.NoPart, item.BillNumber));
                }

                await AttemptAsync(db, row.ItemId, DebateAttemptOutcomes.NoPart, askedProvider: false, again, now, cancellationToken);
                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Failed, ReadingProblems.NoPart, item.BillNumber));
                continue;
            }

            // The open data lists who put their name down, also when they were absent or gave up the floor (design 8.29.1).
            if (rewrite is null && !StenogramParts.AnyoneSpoke(part, speakers.Select(s => s.Name)))
            {
                await AttemptAsync(db, row.ItemId, DebateAttemptOutcomes.NobodySpoke, askedProvider: false, again, now, cancellationToken);
                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.NobodySpoke, null, null));
                continue;
            }

            asked++;
            var answer = await assistant.SummariseDebateAsync(
                new DebateSource(item.AgendaItemTitle, DebateSummaryRules.StageWord(item.Stage), speakers.Select(s => new DebateSourceSpeaker(s.Name, s.Role)).ToList(), part),
                cancellationToken);
            var read = answer.IsSuccess ? DebateAnswers.Read(answer.Value.Text, speakers.Count) : DebateAnswer.Invalid;
            // Summaries written again for their answers are kept as they are when no answer is found.
            if (read.Kind != DebateAnswerKind.Valid || (rewrite is not null && read.Lines.All(l => l.Reply is null)))
            {
                var outcome = read.Kind == DebateAnswerKind.NotFound ? DebateAttemptOutcomes.NotFound : DebateAttemptOutcomes.Failed;
                logger.LogWarning("Debate summaries for vote {Vote} not made: {Outcome}", item.VoteId, outcome);
                await AttemptAsync(db, row.ItemId, outcome, askedProvider: true, again, now, cancellationToken);
                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Failed, outcome, null));
                continue;
            }

            var keys = speakers.Select(s => s.Key).ToList();
            var summaries = keys
                .Select((key, i) => new DebateSpeakerSummary(key, read.Lines[i].Motive, read.Lines[i].Text, read.Lines[i].Reply?.Text, read.Lines[i].Reply?.KeyIn(keys)))
                .ToList();
            var saved = rewrite is null
                ? await debates.SaveAsync(item.VoteId, portal, summaries, writtenByAi: true, moderator: null, cancellationToken)
                : await debates.RewriteAsync(item.VoteId, rewrite.WrittenAt, portal, summaries, cancellationToken);
            if (!saved.IsSuccess)
            {
                logger.LogWarning("Debate summaries for vote {Vote} not saved: {Error}", item.VoteId, saved.Error!.Code);
                await AttemptAsync(db, row.ItemId, DebateAttemptOutcomes.Failed, askedProvider: true, again, now, cancellationToken);
                outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Failed, DebateAttemptOutcomes.Failed, saved.Error.Code));
                continue;
            }

            await AttemptAsync(db, row.ItemId, DebateAttemptOutcomes.Saved, askedProvider: true, again, now, cancellationToken);
            outcomes.Add(new DebateSummaryOutcome(item.VoteId, DebateSummaryStatuses.Saved, null, null));
        }

        if (notes.Count > 0)
        {
            foreach (var note in notes)
            {
                logger.LogWarning("Stenogram {Address}: {Problem} {Detail}", note.Address, note.Code, note.Detail);
            }

            await ReadingProblemNotes.NoteAsync(db, clock, ReadingSources.Stenogram, notes, cancellationToken);
        }

        logger.LogInformation(
            "Debate summaries: {Asked} asked of the provider, {Saved} saved", asked, outcomes.Count(o => o.Status == DebateSummaryStatuses.Saved));
        return outcomes;
    }

    /// <summary>The stenogram's parts, or how its fetch failed ("incomplete": e-seimas answered, but not with a whole stenogram).</summary>
    private async Task<(IReadOnlyList<StenogramPart>? Parts, string? Problem)> StenogramAsync(Uri baseAddress, string id, CancellationToken cancellationToken)
    {
        try
        {
            using var client = http.CreateClient(AgendaDocumentReader.HttpClientName);
            using var response = await client.GetAsync(new Uri(baseAddress, $"rs/legalact/TAK/{id}/"), cancellationToken);
            response.EnsureSuccessStatusCode();
            var parts = StenogramParts.Read(await response.Content.ReadAsStringAsync(cancellationToken));
            return (parts, parts is null ? "incomplete" : null);
        }
        catch (Exception ex) when (HttpOutage.Is(ex, cancellationToken) || ex is OutboundHostNotAllowedException)
        {
            return (null, AgendaDocumentReader.Reason(ex));
        }
    }

    /// <summary>
    /// Keeps how a try ended, under the lock a moderator's removal takes: after one the item stays closed, and the try only counts
    /// towards the day's asks.
    /// </summary>
    /// <param name="again">Whether a try that failed may be followed by another.</param>
    private static async Task AttemptAsync(ParliamentDb db, long itemId, string outcome, bool askedProvider, bool again, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await DebateWrites.LockAsync(db, itemId, cancellationToken);
        var attempt = await db.DebateAttempts.FirstOrDefaultAsync(a => a.AgendaItemId == itemId, cancellationToken);
        if (attempt is null)
        {
            attempt = new DebateAttempt { AgendaItemId = itemId };
            db.DebateAttempts.Add(attempt);
        }

        attempt.TriedAt = now;
        attempt.AskedProvider = askedProvider;
        if (attempt.Outcome != DebateAttemptOutcomes.Removed)
        {
            attempt.Outcome = outcome;
            attempt.NextAt = again ? DebateSummaryRules.NextAt(outcome, now) : null;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
