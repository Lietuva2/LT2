namespace Lt2.SharedKernel;

/// <summary>
/// Which public prompt a request is sent with (design 8.13, decided by the owner on 2026-11-14): the moderator's draft,
/// which a person edits before saving (<c>description-draft.prompt.md</c>), or the summary job's text, shown at once
/// without a person reading it (<c>description-summary.prompt.md</c>).
/// </summary>
public enum DraftPurpose
{
    ModeratorDraft,
    Summary,
}

/// <summary>
/// What a description draft is made from (design 8.11.4, 8.13): the bill's number and title and the official documents,
/// numbered from 1 in this order: the text a moderator pasted, or the bill's explanatory note and its text as the reader
/// gives them. The answer names the one the description rests on by that number. No personal data.
/// </summary>
public sealed record DraftSource(string BillNumber, string BillTitle, IReadOnlyList<BillDocument> Documents, DraftPurpose Purpose = DraftPurpose.ModeratorDraft)
{
    /// <summary>One pasted official text, as the moderator's form sends it.</summary>
    public static DraftSource Pasted(string billNumber, string billTitle, string text) =>
        new(billNumber, billTitle, [new BillDocument(BillDocumentKinds.Pasted, text, null)]);
}

/// <summary>A provider's answer: its text, and the model that was asked, for the audit log (<c>Ai:DraftModel</c> can change before the answer is stored).</summary>
public sealed record AiAnswer(string Text, string Model);

/// <summary>
/// The one interface to an AI provider (design 3, 8.11.4): the Claude API (decided by the owner on 2026-11-13), on only with
/// <c>Ai:Provider</c> = <c>claude</c> and a key; otherwise the "not configured" implementation answers, and nothing in the
/// product offers a draft.
/// </summary>
public interface IAiAssistant
{
    /// <summary>Whether a provider is configured; false means the draft button is not shown.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// The provider's answer in the public prompt's fixed form (a title, two to four plain Lithuanian sentences on what the
    /// source says the bill changes, the document they rest on and a public statement), read by the module;
    /// <c>draft.not-configured</c> without a provider.
    /// </summary>
    Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken);

    /// <summary>
    /// The provider's answer in the check prompt's fixed form (design 8.13.3): whether a description is accurate against the
    /// Seimas's newer text, or the exact places to change, read by the module; <c>draft.not-configured</c> without a provider.
    /// </summary>
    Task<Result<AiAnswer>> CheckDescriptionAsync(DescriptionCheckSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));

    /// <summary>
    /// The provider's answer in the interest prompt's fixed form (design 8.13.4): for each bill by number, whether many people
    /// are likely to care about it, with a short reason when so, read by the module; <c>draft.not-configured</c> without a
    /// provider.
    /// </summary>
    Task<Result<AiAnswer>> JudgeBroadInterestAsync(BroadInterestSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));

    /// <summary>
    /// The provider's answer in the tags prompt's fixed form (design 8.13.5): for each bill by number, two to five tags on what it
    /// is about, read by the module; <c>draft.not-configured</c> without a provider.
    /// </summary>
    Task<Result<AiAnswer>> TagBillsAsync(BillTagsSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));

    /// <summary>
    /// The provider's answer in the debate prompt's fixed form (design 8.29.4): for each speaker by number, the motive and a
    /// summary of what they said in the stenogram's part, read by the Parliament module; <c>draft.not-configured</c> without
    /// a provider.
    /// </summary>
    Task<Result<AiAnswer>> SummariseDebateAsync(DebateSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));

    /// <summary>
    /// The provider's answer in the proposal prompt's fixed form (design 8.33.3): a short title and what the proposal would change
    /// in the bill, read by the Parliament module; <c>draft.not-configured</c> without a provider.
    /// </summary>
    Task<Result<AiAnswer>> DescribeProposalAsync(ProposalSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));
}

/// <summary>What a proposal's description is made from (design 8.33.3): the bill's number and official title, and the proposal's public document. No personal data beyond it.</summary>
public sealed record ProposalSource(string BillNumber, string BillTitle, string Text);

/// <summary>
/// What a description's check is made from (design 8.13.3): the bill's number and official title, the readable title and the
/// description as the site shows them, whether a person wrote or read them, and the one official text they are compared with
/// (its number, and whether it is the published act or the bill's text after Svarstymas). No personal data.
/// </summary>
public sealed record DescriptionCheckSource(
    string BillNumber, string BillTitle, string? PlainTitle, string Description, bool ByPerson, bool IsAct, string DocumentNumber, string Text);

/// <summary>A bill whose likely broad interest is judged (design 8.13.4): its number, official title, readable title and description as the site shows them.</summary>
public sealed record BroadInterestBill(string BillNumber, string BillTitle, string? PlainTitle, string Description);

/// <summary>The bills one request judges, numbered from 1 in this order. Nothing about what members did on them, and no personal data.</summary>
public sealed record BroadInterestSource(IReadOnlyList<BroadInterestBill> Bills);

/// <summary>A bill to be tagged (design 8.13.5): as <see cref="BroadInterestBill"/>, with the keywords its authors gave in the explanatory note, when it could be read and has them.</summary>
public sealed record BillToTag(string BillNumber, string BillTitle, string? PlainTitle, string Description, string? Keywords);

/// <summary>The bills one request tags, numbered from 1 in this order, and the tags in use, the most used first. Nothing about what members did on them, and no personal data.</summary>
public sealed record BillTagsSource(IReadOnlyList<string> InUse, IReadOnlyList<BillToTag> Bills);

/// <summary>One speaker of a debate as the provider is told: the name and post as the open data gives them.</summary>
public sealed record DebateSourceSpeaker(string Name, string? Role);

/// <summary>
/// What a debate's summaries are made from (design 8.29.4): the agenda item's title, its stage in Lithuanian as the
/// stenogram writes it, the speakers numbered from 1 in this order, and the stenogram's part of the item. Public record
/// only: the Seimas's own stenogram and the speakers' public names and posts.
/// </summary>
public sealed record DebateSource(string ItemTitle, string? Stage, IReadOnlyList<DebateSourceSpeaker> Speakers, string Stenogram);
