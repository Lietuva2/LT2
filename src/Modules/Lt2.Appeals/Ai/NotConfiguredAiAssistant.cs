using System.Reflection;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Ai;

/// <summary>
/// The <see cref="IAiAssistant"/> while no provider is configured (design 8.11.4): no <c>Ai:Provider</c> or no key. The
/// draft button is not shown and every request is refused.
/// </summary>
internal sealed class NotConfiguredAiAssistant : IAiAssistant
{
    public bool IsConfigured => false;

    public Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AiAnswer>>(Error.Conflict("draft.not-configured"));
}

/// <summary>
/// The prompts sent to an AI provider, kept as files in the repository so they can be published (design 3, 8.11.4, 8.13):
/// <c>src/Modules/Lt2.Appeals/Ai/description-draft.prompt.md</c> for the moderator's draft and
/// <c>src/Modules/Lt2.Appeals/Ai/description-summary.prompt.md</c> for the summary job,
/// <c>src/Modules/Lt2.Appeals/Ai/description-check.prompt.md</c> for the check of a description (8.13.3),
/// <c>src/Modules/Lt2.Appeals/Ai/broad-interest.prompt.md</c> for whether many are likely to care about a bill (8.13.4),
/// <c>src/Modules/Lt2.Appeals/Ai/bill-tags.prompt.md</c> for a bill's tags (8.13.5), and
/// <c>src/Modules/Lt2.Appeals/Ai/debate-summary.prompt.md</c> for a debate's summaries (8.29.4). The Claude adapter sends
/// exactly one of them as its system prompt.
/// </summary>
internal static class AiPrompts
{
    /// <summary>The prompt for the moderator's draft of a bill's neutral description (8.11.4).</summary>
    public static string DescriptionDraft { get; } = Read("description-draft.prompt.md");

    /// <summary>The prompt for the summary job's description, shown without a person reading it first (8.13).</summary>
    public static string DescriptionSummary { get; } = Read("description-summary.prompt.md");

    /// <summary>The prompt for checking a description against the Seimas's newer text (8.13.3).</summary>
    public static string DescriptionCheck { get; } = Read("description-check.prompt.md");

    /// <summary>The prompt for judging which described bills many people are likely to care about (8.13.4).</summary>
    public static string BroadInterest { get; } = Read("broad-interest.prompt.md");

    /// <summary>The prompt for a bill's tags (8.13.5).</summary>
    public static string BillTags { get; } = Read("bill-tags.prompt.md");

    /// <summary>The prompt for the summaries of a debate made from the sitting's stenogram (8.29.4).</summary>
    public static string DebateSummary { get; } = Read("debate-summary.prompt.md");

    /// <summary>The prompt for a proposal's short description from its e-seimas document (8.33.3).</summary>
    public static string ProposalDescription { get; } = Read("proposal-description.prompt.md");

    /// <summary>The prompt a request with this purpose is sent with.</summary>
    public static string For(DraftPurpose purpose) => purpose == DraftPurpose.Summary ? DescriptionSummary : DescriptionDraft;

    private static string Read(string name)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(name, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
