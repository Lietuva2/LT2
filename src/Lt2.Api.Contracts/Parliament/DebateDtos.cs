using FluentValidation;
using Lt2.Api.Contracts.Appeals;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// Design 8.29.3: a vote's debate on its page: the first speech's start and the last one's end, the stenogram's address, the
/// summaries' source (<c>DescriptionSources</c>) and when they were written (null while there are none), and the speakers in
/// the order of their first speech.
/// </summary>
public sealed record DebateResponse(
    DateTimeOffset? From, DateTimeOffset? To, string? StenogramUrl, string? Source, DateTimeOffset? WrittenAt, IReadOnlyList<DebateSpeakerResponse> Speakers);

/// <summary>
/// One speaker's card (design 8.29.3): the MP (null for anyone else), the name, a presenter's post, the faction of their
/// ballot at this vote; the column (<c>DebateColumns</c>), what the line above the name says (<c>DebatePlaceBases</c>, with
/// the ballot (<c>BallotChoices</c>) for <c>ballot</c>); the motive (<c>DebateMotives</c>) and the summary when written; how
/// many speeches the person made; and what they were answered, when they were (design 8.29.2, "The answer").
/// </summary>
public sealed record DebateSpeakerResponse(
    string Key, MpLink? Mp, string Name, string? Role, string? FactionLabel, string Column, string Basis, string? Choice, string? Motive, string? Text,
    int Speeches, DebateReplyResponse? Reply = null);

/// <summary>
/// The answer under a speaker's summary: who gave it (another speaker's key, or "name:" and the name of someone the open data
/// does not list), the MP when it is one, the name, a presenter's post, the faction of an MP's ballot at this vote, and what they said.
/// </summary>
public sealed record DebateReplyResponse(string Key, MpLink? Mp, string Name, string? Role, string? FactionLabel, string Text);

/// <summary>
/// The debates on a bill that have summaries (design 8.29.5), as its page's closed section says them: how many, how many
/// speakers' summaries they hold, and the stage (<c>BillStages</c>, null for none) and time of the vote the latest one stands on.
/// </summary>
public sealed record BillDebatesSummaryResponse(int Debates, int Summaries, string? LatestStage, DateTimeOffset LatestAt);

/// <summary>
/// One debate on a bill (design 8.29.5): the vote it stands on, the vote's name as the bill's list of votes has it, its numbers,
/// and the debate.
/// </summary>
public sealed record BillDebateResponse(VoteLink Vote, string Name, VoteTotalsResponse Totals, DebateResponse Debate);

/// <summary>A bill's debates with summaries, the latest first.</summary>
public sealed record BillDebatesResponse(IReadOnlyList<BillDebateResponse> Items);

/// <summary>The moderators' part "Kalbų santraukos" (design 8.29.4): the sitting's page on lrs.lt and the debate.</summary>
public sealed record DebateModerationResponse(long VoteId, string SittingPageUrl, DebateResponse Debate);

/// <summary>
/// Design 8.29.4: "Išsaugoti" in "Kalbų santraukos": every speaker's summary at once, the stenogram's address and, for an AI
/// agent saving in a moderator's session, <c>WrittenByAi</c> (the hidden "Tik DI agentams" box, as in 8.13).
/// </summary>
public sealed record DebateSaveRequest
{
    public string? StenogramUrl { get; init; }

    public bool WrittenByAi { get; init; }

    public IReadOnlyList<DebateSpeakerSave> Speakers { get; init; } = [];
}

/// <summary>
/// One speaker's summary: the speaker's key from the debate, the motive (<c>DebateMotives</c>, or none), the text and, when
/// someone answered them, the answer with who gave it: another speaker's key, or "name:" and the name of someone not listed.
/// </summary>
public sealed record DebateSpeakerSave
{
    public string Key { get; init; } = "";

    public string? Motive { get; init; }

    public string? Text { get; init; }

    public string? Reply { get; init; }

    public string? RepliedBy { get; init; }
}

/// <summary>A row of "Kalbos be santraukų" (design 8.29.4): the vote leading to the debate, its day, item, stage and how many spoke.</summary>
public sealed record DebateQueueItemResponse(long VoteId, DateTimeOffset HeldAt, string AgendaItemTitle, string? BillNumber, string? Stage, int Speakers);

public sealed record DebateQueueResponse(IReadOnlyList<DebateQueueItemResponse> Items);

/// <summary>The length of a summary, and of an answer (design 8.29.2).</summary>
public static class DebateLimits
{
    public const int TextMaxLength = 600;
}

public sealed class DebateSaveRequestValidator : AbstractValidator<DebateSaveRequest>
{
    public DebateSaveRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.StenogramUrl).Must(OfficialTextAddress.IsAcceptable).WithMessage(l["Debate.StenogramUrl"]).OverridePropertyName("stenogramUrl");
        RuleFor(x => x.Speakers).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(l["Debate.Empty"])
            .Must(s => s.Any(x => !string.IsNullOrWhiteSpace(x.Text))).WithMessage(l["Debate.Empty"])
            .Must(s => s.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() == s.Count && s.All(x => !string.IsNullOrWhiteSpace(x.Key)))
            .WithMessage(l["Debate.Speakers"])
            .Must(s => s.All(x => x.Motive is null || DebateMotives.All.Contains(x.Motive))).WithMessage(l["Debate.Motive"])
            .Must(s => s.All(x => (x.Text?.Trim().Length ?? 0) <= DebateLimits.TextMaxLength && (x.Reply?.Trim().Length ?? 0) <= DebateLimits.TextMaxLength))
            .WithMessage(l["Debate.TextTooLong"])
            .Must(s => s.All(x => string.IsNullOrWhiteSpace(x.Reply) == string.IsNullOrWhiteSpace(x.RepliedBy)
                && (string.IsNullOrWhiteSpace(x.Reply) || !string.IsNullOrWhiteSpace(x.Text)))).WithMessage(l["Debate.Reply"])
            .OverridePropertyName("speakers");
    }
}
