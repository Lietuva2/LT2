using Lt2.SharedKernel;

namespace Lt2.Parliament;

/// <summary>
/// A vote's debate as the moderators' part "Kalbų santraukos" needs it (design 8.29.4): the vote and its agenda item, the
/// sitting's page on lrs.lt (where "Stenograma" is), and the debate with its speakers and summaries.
/// </summary>
public sealed record DebateModerationState(long VoteId, long AgendaItemId, string SittingPageUrl, DebateInfo Debate);

/// <summary>
/// One speaker's summary as saved: the speaker's key, the motive (<c>DebateMotives</c>, or none), the text (may be empty) and,
/// when someone answered them, the answer with who gave it: another speaker's key, or "name:" and the name of someone the open
/// data does not list (design 8.29.2, "The answer").
/// </summary>
public sealed record DebateSpeakerSummary(string Key, string? Motive, string? Text, string? Reply = null, string? RepliedBy = null);

/// <summary>A debate without summaries for "Kalbos be santraukų" (design 8.29.4), with the vote that leads to it.</summary>
/// <param name="Stage">The vote's stage (<c>BillStages</c>), when it has one.</param>
public sealed record DebateQueueItem(long VoteId, DateTimeOffset HeldAt, string AgendaItemTitle, string? BillNumber, string? Stage, int Speakers);

/// <summary>
/// A debate whose AI summaries the server writes again (design 8.29.4, "Rewriting the older summaries"): when they were
/// written, and the stenogram's address saved with them.
/// </summary>
public sealed record DebateRewriteItem(DebateQueueItem Debate, DateTimeOffset WrittenAt, string? StenogramUrl);

/// <summary>
/// Design 8.29.2 and 8.29.4: the summaries of a debate, saved and removed by a moderator (or an AI agent in a moderator's
/// session) from a vote's page; and the debates still without them. Each write is audited (<c>debate.summary.written</c>,
/// <c>debate.summary.removed</c>) with the vote and the source, never the text.
/// </summary>
public interface IDebateSummaries
{
    /// <summary>The debate of the vote's agenda item; <c>vote.not-found</c>, or <c>debate.none</c> when nobody spoke on it.</summary>
    Task<Result<DebateModerationState>> StateAsync(long voteId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves every speaker's summary at once: the speakers are the debate's own (<c>debate.speaker-unknown</c>), each text at
    /// most 600 characters, at least one written (<c>debate.empty</c>), an answer only with who gave it and under a written
    /// summary (<c>debate.reply-invalid</c>, <see cref="Domain.DebateRules.IsReply"/>), the stenogram's address by the rule of 8.13
    /// (<c>stenogram-url.invalid</c>). The source follows <see cref="Domain.DebateRules.SourceAfterSave"/>. With no
    /// <paramref name="moderator"/> the server's reader saves (design 8.29.4, "Summaries from the stenogram"): only a debate
    /// with no summaries yet (<c>debate.exists</c>), written by nobody, audited with the system as the actor.
    /// </summary>
    Task<Result<Unit>> SaveAsync(
        long voteId, string? stenogramUrl, IReadOnlyList<DebateSpeakerSummary> speakers, bool writtenByAi, StaffActor? moderator, CancellationToken cancellationToken);

    /// <summary>
    /// The server's reader writes a debate's summaries again, by the rules of <see cref="SaveAsync"/> without a moderator, over
    /// the ones <see cref="RewritesAsync"/> gave as written at <paramref name="writtenAt"/>; <c>debate.exists</c> when someone
    /// has saved others since, <c>debate.no-summaries</c> when they were removed.
    /// </summary>
    Task<Result<Unit>> RewriteAsync(
        long voteId, DateTimeOffset writtenAt, string? stenogramUrl, IReadOnlyList<DebateSpeakerSummary> speakers, CancellationToken cancellationToken);

    /// <summary>Removes the debate's summaries; <c>debate.no-summaries</c> when it has none.</summary>
    Task<Result<Unit>> RemoveAsync(long voteId, StaffActor moderator, CancellationToken cancellationToken);

    /// <summary>
    /// The debates of the last <see cref="Domain.DebateRules.QueueDays"/> days with speeches and no summaries, newest first,
    /// without those where nobody listed spoke (<c>DebateAttemptOutcomes.NobodySpoke</c>),
    /// each with its stage-result vote if there is one, otherwise its latest vote.
    /// </summary>
    Task<IReadOnlyList<DebateQueueItem>> QueueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The debates without summaries from before those of <see cref="QueueAsync"/>, by the same rules, newest first, only on bills
    /// the Seimas has not finished: the server's reader's only.
    /// </summary>
    Task<IReadOnlyList<DebateQueueItem>> OlderAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The debates whose AI summaries hold questions without answers and are to be written again
    /// (<see cref="Domain.DebateRules.IsRewritten"/>), however old, newest first.
    /// </summary>
    Task<IReadOnlyList<DebateRewriteItem>> RewritesAsync(CancellationToken cancellationToken);
}
