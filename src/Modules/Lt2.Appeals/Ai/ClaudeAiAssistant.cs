using System.Globalization;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Lt2.SharedKernel;
using Microsoft.Extensions.Logging;

namespace Lt2.Appeals.Ai;

/// <summary>
/// Configuration section <c>Ai</c> (design 8.11.4, decided by the owner on 2026-11-13): <c>Ai:Provider</c> = <c>claude</c>
/// and <c>Ai:ApiKey</c>, the latter only ever from a secret file (<c>deploy/secrets/ai_api_key</c>), never from the repository
/// or an image, never logged. Without both the assistant is "not configured".
/// </summary>
internal static class AiConfiguration
{
    public const string Provider = "Ai:Provider";
    public const string ApiKey = "Ai:ApiKey";
    public const string Claude = "claude";

    /// <summary>The one host the provider is reached at; added to the outbound allowlist only when configured.</summary>
    public const string ClaudeHost = "api.anthropic.com";

    public const string HttpClientName = "anthropic";

    public static bool IsClaude(string? provider, string? apiKey) =>
        string.Equals(provider?.Trim(), Claude, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(apiKey);
}

/// <summary>
/// The request and the reading of the answer for the description draft, as pure functions (unit-tested without the
/// network). The system prompt is the public prompt file of the request's purpose (the moderator's draft or the summary
/// job's, design 8.13) with the bill's number and title filled in; the pasted source
/// goes in the user message, whole: an over-long source is refused before it gets here, never cut.
/// </summary>
internal static class ClaudeDraftMapping
{
    /// <summary>A short summary: low effort, room for thinking and the answer, no streaming needed.</summary>
    public const int MaxTokens = 16000;

    /// <summary>Server-side refusal fallback, on by default for this model family (the default fallback chain).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    public static string SystemPrompt(DraftSource source) =>
        WithoutComment(AiPrompts.For(source.Purpose))
            .Replace("{{number}}", source.BillNumber, StringComparison.Ordinal)
            .Replace("{{title}}", source.BillTitle, StringComparison.Ordinal)
            .Trim();

    /// <summary>The prompt file without its leading comment, which is for readers of the repository, not for the model.</summary>
    public static string WithoutComment(string prompt)
    {
        var end = prompt.IndexOf("-->", StringComparison.Ordinal);
        return prompt.StartsWith("<!--", StringComparison.Ordinal) && end >= 0 ? prompt[(end + 3)..] : prompt;
    }

    /// <summary>
    /// The request for Claude Sonnet 5.6 and its family: no <c>thinking</c> setting (thinking cannot be turned off), no sampling
    /// parameters, no forced tool choice, no assistant prefill; effort set explicitly; the server-side fallback on.
    /// </summary>
    public static MessageCreateParams Request(DraftSource source, string model) => Request(SystemPrompt(source), UserMessage(source), model);

    /// <summary>A request with this system prompt and user message, as <see cref="Request(DraftSource, string)"/> describes.</summary>
    public static MessageCreateParams Request(string system, string user, string model) => new()
    {
        Model = model,
        MaxTokens = MaxTokens,
        Betas = [FallbackBeta],
        Fallbacks = new Default(),
        OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
        System = system,
        Messages = [new BetaUserMessageParam { Content = user }],
    };

    /// <summary>
    /// The documents, each whole in its own numbered element with its kind, in the source's order (design 8.13): the answer
    /// names the one the description rests on by its number. A closing tag inside a text is broken so a text cannot end its
    /// element; nothing else is changed.
    /// </summary>
    public static string UserMessage(DraftSource source) => string.Join(
        "\n\n",
        source.Documents.Select((d, i) =>
            $"<document index=\"{(i + 1).ToString(CultureInfo.InvariantCulture)}\" kind=\"{KindName(d.Kind)}\">\n"
            + d.Text.Replace("</document", "< /document", StringComparison.OrdinalIgnoreCase)
            + "\n</document>"));

    /// <summary>The kind as the prompts name it.</summary>
    public static string KindName(string kind) => kind switch
    {
        BillDocumentKinds.ExplanatoryNote => "explanatory note (aiškinamasis raštas)",
        BillDocumentKinds.EarlierExplanatoryNote => "explanatory note of an earlier version of the bill (ankstesnės projekto redakcijos aiškinamasis raštas)",
        BillDocumentKinds.BillText => "bill text (projekto tekstas)",
        BillDocumentKinds.Comparison => "comparison version (lyginamasis variantas)",
        _ => "official text pasted by the moderator",
    };

    /// <summary>
    /// The draft, or a failure the moderator is told about ("juodraščio parengti nepavyko"): a refusal or a cut-off answer
    /// is never shown as a half text.
    /// </summary>
    public static Result<string> Read(string? stopReason, IEnumerable<string> texts)
    {
        if (stopReason is "refusal" or "max_tokens" or "pause_turn")
        {
            return Error.Conflict("draft.failed");
        }

        var draft = string.Join("\n", texts.Select(t => t.Trim()).Where(t => t.Length > 0)).Trim();
        return draft.Length == 0 ? Error.Conflict("draft.failed") : draft;
    }
}

/// <summary>
/// The request for a description's check (design 8.13.3), as pure functions: the system prompt is
/// <c>description-check.prompt.md</c> with the bill, the official text and who wrote the description filled in; the user
/// message holds the title, the description and the official text whole. A closing tag inside one is broken so it cannot end
/// its element.
/// </summary>
internal static class ClaudeCheckMapping
{
    public static string SystemPrompt(DescriptionCheckSource source) =>
        ClaudeDraftMapping.WithoutComment(AiPrompts.DescriptionCheck)
            .Replace("{{number}}", source.BillNumber, StringComparison.Ordinal)
            .Replace("{{document}}", source.IsAct
                ? $"the adopted act Nr. {source.DocumentNumber}, as published in the Register of Legal Acts"
                : $"the bill's newest text {source.DocumentNumber}, as registered at the Seimas", StringComparison.Ordinal)
            .Replace("{{tense}}", Tense(source), StringComparison.Ordinal)
            .Replace("{{title}}", source.BillTitle, StringComparison.Ordinal)
            .Trim();

    public static string UserMessage(DescriptionCheckSource source) =>
        "<title>" + Safe(source.PlainTitle ?? "") + "</title>\n\n<description>\n" + Safe(source.Description)
        + "\n</description>\n\n<official_text>\n" + Safe(source.Text) + "\n</official_text>";

    /// <summary>The published act is described in the present tense (design 8.13.3), but a person's text is not reported for its tense alone.</summary>
    private static string Tense(DescriptionCheckSource source) => (source.IsAct, source.ByPerson) switch
    {
        (true, false) => "The act is adopted, so the description says what it does in the present or future tense: change each „būtų“, „įsigaliotų“, „galėtų“ and similar form, „projektas“ where it means this act, and „dabar“ or „šiuo metu“ where it means the rules before this act („iki tol“), even where the facts are right.",
        (true, true) => "The act is adopted, but do not report the tense („būtų“, „įsigaliotų“) or the word „projektas“: only facts.",
        _ => "The bill is not adopted yet, so forms such as „būtų“ and „įsigaliotų“ are right.",
    };

    private static string Safe(string text) =>
        text.Replace("</title", "< /title", StringComparison.OrdinalIgnoreCase)
            .Replace("</description", "< /description", StringComparison.OrdinalIgnoreCase)
            .Replace("</official_text", "< /official_text", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The request for judging which bills many people are likely to care about (design 8.13.4), as pure functions: the system
/// prompt is <c>broad-interest.prompt.md</c>, the user message the bills, each in a numbered element. A closing tag inside a
/// text is broken so it cannot end its element.
/// </summary>
internal static class ClaudeInterestMapping
{
    public static string SystemPrompt() => ClaudeDraftMapping.WithoutComment(AiPrompts.BroadInterest).Trim();

    public static string UserMessage(BroadInterestSource source) => string.Join(
        "\n\n",
        source.Bills.Select((b, i) =>
            $"<bill index=\"{(i + 1).ToString(CultureInfo.InvariantCulture)}\">\nOfficial title: {Safe(b.BillTitle)}\n"
            + (b.PlainTitle is { } plain ? $"Short title: {Safe(plain)}\n" : "")
            + $"Description:\n{Safe(b.Description)}\n</bill>"));

    private static string Safe(string text) => text.Replace("</bill", "< /bill", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The request for the tags of bills (design 8.13.5), as pure functions: the system prompt is <c>bill-tags.prompt.md</c>, the
/// user message the tags in use and the bills, each in a numbered element. A closing tag inside a text is broken so it cannot
/// end its element.
/// </summary>
internal static class ClaudeTagsMapping
{
    public static string SystemPrompt() => ClaudeDraftMapping.WithoutComment(AiPrompts.BillTags).Trim();

    public static string UserMessage(BillTagsSource source) =>
        "<tags_in_use>" + (source.InUse.Count == 0 ? "none yet" : string.Join(", ", source.InUse)) + "</tags_in_use>\n\n" + string.Join(
            "\n\n",
            source.Bills.Select((b, i) =>
                $"<bill index=\"{(i + 1).ToString(CultureInfo.InvariantCulture)}\">\nOfficial title: {Safe(b.BillTitle)}\n"
                + (b.PlainTitle is { } plain ? $"Short title: {Safe(plain)}\n" : "")
                + (b.Keywords is { } words ? $"Authors' keywords: {Safe(words)}\n" : "")
                + $"Description:\n{Safe(b.Description)}\n</bill>"));

    private static string Safe(string text) => text.Replace("</bill", "< /bill", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The request for a debate's summaries (design 8.29.4), as pure functions: the system prompt is
/// <c>debate-summary.prompt.md</c> with the item's title and stage filled in; the user message lists the speakers by number
/// and holds the stenogram's part whole. A closing tag inside the text is broken so it cannot end its element.
/// </summary>
internal static class ClaudeDebateMapping
{
    public static string SystemPrompt(DebateSource source) =>
        ClaudeDraftMapping.WithoutComment(AiPrompts.DebateSummary)
            .Replace("{{title}}", source.ItemTitle, StringComparison.Ordinal)
            .Replace("{{stage}}", source.Stage ?? "nenurodyta", StringComparison.Ordinal)
            .Trim();

    public static string UserMessage(DebateSource source) =>
        "<speakers>\n"
        + string.Join("\n", source.Speakers.Select((s, i) =>
            $"{(i + 1).ToString(CultureInfo.InvariantCulture)}. {Safe(s.Name)}{(string.IsNullOrWhiteSpace(s.Role) ? "" : " – " + Safe(s.Role))}"))
        + "\n</speakers>\n\n<stenogram>\n" + Safe(source.Stenogram) + "\n</stenogram>";

    private static string Safe(string text) =>
        text.Replace("</stenogram", "< /stenogram", StringComparison.OrdinalIgnoreCase).Replace("</speakers", "< /speakers", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The request for a proposal's description (design 8.33.3), as pure functions: the system prompt is
/// <c>proposal-description.prompt.md</c> with the bill filled in, the user message the proposal's document whole. A closing tag
/// inside the text is broken so it cannot end its element.
/// </summary>
internal static class ClaudeProposalMapping
{
    public static string SystemPrompt(ProposalSource source) =>
        ClaudeDraftMapping.WithoutComment(AiPrompts.ProposalDescription)
            .Replace("{{number}}", source.BillNumber, StringComparison.Ordinal)
            .Replace("{{title}}", source.BillTitle, StringComparison.Ordinal)
            .Trim();

    public static string UserMessage(ProposalSource source) =>
        "<proposal>\n" + source.Text.Replace("</proposal", "< /proposal", StringComparison.OrdinalIgnoreCase) + "\n</proposal>";
}

/// <summary>
/// <see cref="IAiAssistant"/> through the Claude API (design 8.11.4; provider decided by the owner on 2026-11-13, for the
/// description draft only). Sends only the bill's number, its title and the pasted official text. The model is the runtime
/// setting <c>Ai:DraftModel</c>. Failures become a plain refusal for the moderator and a log line without the text or the key.
/// </summary>
internal sealed class ClaudeAiAssistant(
    IHttpClientFactory http, string apiKey, ISettings settings, ILogger<ClaudeAiAssistant> logger) : IAiAssistant
{
    public bool IsConfigured => true;

    public Task<Result<AiAnswer>> DraftDescriptionAsync(DraftSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(model => ClaudeDraftMapping.Request(request, model), "AI draft for bill " + request.BillNumber, cancellationToken);
    }

    public Task<Result<AiAnswer>> CheckDescriptionAsync(DescriptionCheckSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(
            model => ClaudeDraftMapping.Request(ClaudeCheckMapping.SystemPrompt(request), ClaudeCheckMapping.UserMessage(request), model),
            "AI check of the description of bill " + request.BillNumber,
            cancellationToken);
    }

    public Task<Result<AiAnswer>> JudgeBroadInterestAsync(BroadInterestSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(
            model => ClaudeDraftMapping.Request(ClaudeInterestMapping.SystemPrompt(), ClaudeInterestMapping.UserMessage(request), model),
            "AI judgement of bills' broad interest",
            cancellationToken);
    }

    public Task<Result<AiAnswer>> TagBillsAsync(BillTagsSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(
            model => ClaudeDraftMapping.Request(ClaudeTagsMapping.SystemPrompt(), ClaudeTagsMapping.UserMessage(request), model),
            "AI tags of bills",
            cancellationToken);
    }

    public Task<Result<AiAnswer>> SummariseDebateAsync(DebateSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(
            model => ClaudeDraftMapping.Request(ClaudeDebateMapping.SystemPrompt(request), ClaudeDebateMapping.UserMessage(request), model),
            "AI debate summaries",
            cancellationToken);
    }

    public Task<Result<AiAnswer>> DescribeProposalAsync(ProposalSource request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AskAsync(
            model => ClaudeDraftMapping.Request(ClaudeProposalMapping.SystemPrompt(request), ClaudeProposalMapping.UserMessage(request), model),
            "AI description of a proposal to bill " + request.BillNumber,
            cancellationToken);
    }

    /// <summary>One request with the model of <c>Ai:DraftModel</c>; the answer's text with that model, or a plain failure logged under <paramref name="what"/>.</summary>
    private async Task<Result<AiAnswer>> AskAsync(Func<string, MessageCreateParams> request, string what, CancellationToken cancellationToken)
    {
        var model = await settings.GetAsync(SettingKeys.AiDraftModel, cancellationToken);
        var client = new AnthropicClient { ApiKey = apiKey, HttpClient = http.CreateClient(AiConfiguration.HttpClientName) };
        try
        {
            var message = await client.Beta.Messages.Create(request(model), cancellationToken);
            var texts = message.Content.Select(b => b.TryPickText(out var text) ? text.Text : null).OfType<string>();
            var result = ClaudeDraftMapping.Read(message.StopReason?.Raw(), texts);
            if (!result.IsSuccess)
            {
                logger.LogWarning("{What} not usable: stop reason {StopReason}", what, message.StopReason?.Raw());
            }

            return result.IsSuccess ? new AiAnswer(result.Value, model) : result.Error!;
        }
        catch (AnthropicRateLimitException)
        {
            logger.LogWarning("{What} refused by the provider: rate limited", what);
        }
        catch (AnthropicUnauthorizedException)
        {
            logger.LogError("{What} refused by the provider: the API key was not accepted", what);
        }
        catch (AnthropicBadRequestException ex)
        {
            logger.LogError("{What} refused by the provider as a bad request (model {Model}): {Status}", what, model, ex.GetType().Name);
        }
        catch (AnthropicIOException)
        {
            logger.LogWarning("{What} failed: the provider could not be reached", what);
        }
        catch (AnthropicApiException ex)
        {
            logger.LogWarning("{What} failed at the provider: {Kind}", what, ex.GetType().Name);
        }
        catch (Lt2.SharedKernel.Http.OutboundHostNotAllowedException)
        {
            logger.LogError("{What} failed: the provider's host is not on the outbound allowlist", what);
        }

        return Error.Conflict("draft.failed");
    }
}
