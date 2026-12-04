using FluentValidation;
using Microsoft.Extensions.Localization;

namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// Design 8.32.2: the bills a committee considers on a day as the main committee, one line each, <c>number | stage | title</c>
/// as the plenary agenda's (8.4). <c>SourceUrl</c> is the committee's agenda page (https, on <c>www.lrs.lt</c> or
/// <c>e-seimas.lrs.lt</c>). The committee and the day go in the address of <c>PUT /moderation/committees/{committee}/{day}</c>.
/// </summary>
public sealed record CommitteeEntryRequest
{
    public string SourceUrl { get; init; } = "";

    public string Lines { get; init; } = "";
}

/// <summary><c>POST /moderation/committees/preview</c>: the same, with the committee's address and the day (7 days back to 31 ahead).</summary>
public sealed record CommitteeEntryPreviewRequest
{
    public string Committee { get; init; } = "";

    public DateOnly Day { get; init; }

    public string SourceUrl { get; init; } = "";

    public string Lines { get; init; } = "";
}

/// <summary>A committee: its address (<c>/komitetai/{slug}</c>) and name.</summary>
public sealed record CommitteeRefResponse(string Slug, string Name);

/// <summary>
/// What saving the committee's day does (a preview, <c>Saved</c> false) or did; the bills and refusals as the plenary entry's
/// (<see cref="AgendaEntryBillResponse"/>, <see cref="AgendaEntryRefusalResponse"/>).
/// </summary>
public sealed record CommitteeEntryResponse(
    CommitteeRefResponse Committee,
    DateOnly Day,
    string SourceUrl,
    bool Saved,
    int Added,
    int StageChanged,
    int Unchanged,
    int Removed,
    int Created,
    IReadOnlyList<AgendaEntryBillResponse> Bills,
    IReadOnlyList<string> RemovedNumbers,
    IReadOnlyList<AgendaEntryRefusalResponse> Refused);

/// <summary>A committee day with entered bills: the committee, the day, the bills' numbers in order, when it was last saved and its page.</summary>
public sealed record CommitteeEntryDayResponse(CommitteeRefResponse Committee, DateOnly Day, IReadOnlyList<string> Bills, DateTimeOffset? LastSaved, string? SourceUrl);

/// <summary>
/// A main committee's conclusion (design 8.32.3): the bill, the committee, the day, the decision (<see cref="CommitteeDecisions"/>),
/// "bendru sutarimu" (<c>Consensus</c>) or the numbers, and the conclusion's address on e-seimas.
/// </summary>
public sealed record CommitteeConclusionResponse(
    string BillNumber, string BillTitle, CommitteeRefResponse Committee, DateOnly Day, string Decision, bool Consensus, int? For, int? Against, int? Abstain, string SourceUrl);

/// <summary><c>GET /moderation/committees</c>: the current term's committees, the entered days from 7 days back and the latest 20 conclusions.</summary>
public sealed record CommitteeWorkResponse(
    IReadOnlyList<CommitteeRefResponse> Committees, IReadOnlyList<CommitteeEntryDayResponse> Days, IReadOnlyList<CommitteeConclusionResponse> Conclusions);

/// <summary>
/// <c>PUT /moderation/committees/conclusion</c> (design 8.32.3): the bill's number, the committee's address, the conclusion's
/// day, the decision (<see cref="CommitteeDecisions"/>), <c>Consensus</c> true with no numbers or false with all three (0 to
/// 30), and the conclusion's address (https, on <c>e-seimas.lrs.lt</c>).
/// </summary>
public sealed record CommitteeConclusionRequest
{
    public string BillNumber { get; init; } = "";

    public string Committee { get; init; } = "";

    public DateOnly Day { get; init; }

    public string Decision { get; init; } = "";

    public bool Consensus { get; init; }

    public int? For { get; init; }

    public int? Against { get; init; }

    public int? Abstain { get; init; }

    public string SourceUrl { get; init; } = "";
}

public sealed class CommitteeEntryRequestValidator : AbstractValidator<CommitteeEntryRequest>
{
    public CommitteeEntryRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.SourceUrl).AgendaSource(l);
        RuleFor(x => x.Lines).AgendaLines(l);
    }
}

public sealed class CommitteeEntryPreviewRequestValidator : AbstractValidator<CommitteeEntryPreviewRequest>
{
    public CommitteeEntryPreviewRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.Committee).NotEmpty().WithMessage(l["CommitteeEntry.Committee"]).OverridePropertyName("committee");
        RuleFor(x => x.Day).NotEqual(default(DateOnly)).WithMessage(l["CommitteeEntry.Day"]).OverridePropertyName("day");
        RuleFor(x => x.SourceUrl).AgendaSource(l);
        RuleFor(x => x.Lines).AgendaLines(l);
    }
}

public sealed class CommitteeConclusionRequestValidator : AbstractValidator<CommitteeConclusionRequest>
{
    public CommitteeConclusionRequestValidator(IStringLocalizer<ValidationMessages> l)
    {
        RuleFor(x => x.BillNumber).NotEmpty().WithMessage(l["CommitteeConclusion.Bill"]).OverridePropertyName("billNumber");
        RuleFor(x => x.Committee).NotEmpty().WithMessage(l["CommitteeEntry.Committee"]).OverridePropertyName("committee");
        RuleFor(x => x.Day).NotEqual(default(DateOnly)).WithMessage(l["CommitteeConclusion.Day"]).OverridePropertyName("day");
        RuleFor(x => x.Decision).Must(d => CommitteeDecisions.All.Contains(d)).WithMessage(l["CommitteeConclusion.Decision"]).OverridePropertyName("decision");
        RuleFor(x => x).Must(x => x.Consensus
                ? x.For is null && x.Against is null && x.Abstain is null
                : InRange(x.For) && InRange(x.Against) && InRange(x.Abstain))
            .WithMessage(l["CommitteeConclusion.Result"]).OverridePropertyName("result");
        RuleFor(x => x.SourceUrl).AgendaSource(l);
    }

    private static bool InRange(int? votes) => votes is >= 0 and <= CommitteeConclusionLimits.VotesMax;
}

/// <summary>The limits the API states for a conclusion; the Parliament module checks the same.</summary>
public static class CommitteeConclusionLimits
{
    /// <summary>The most votes of one kind.</summary>
    public const int VotesMax = 30;
}
