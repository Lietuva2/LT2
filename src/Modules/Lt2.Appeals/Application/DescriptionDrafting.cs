using Lt2.Appeals.Domain;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Application;

/// <summary>What the assistant answered on a bill, read, and the documents the answer numbers; an error when the provider gave none.</summary>
internal sealed record DescriptionAnswer(Result<string> Raw, DraftAnswer Read, IReadOnlyList<BillDocument> Documents);

/// <summary>
/// Asking the assistant for a bill's description from the documents the server read (design 8.11.4, 8.13), the same for the
/// summary job and a moderator's draft: from the explanatory note and the bill's text; and once more with the comparison version
/// (lyginamasis variantas) of the same version of the bill when the assistant answers that those are not enough and the bill has one (owner, 2026-12-30).
/// </summary>
internal static class DescriptionDrafting
{
    public static async Task<DescriptionAnswer> AskAsync(
        IAiAssistant assistant, IBillTextSource texts, BillFacts bill, BillReading reading, DraftPurpose purpose, CancellationToken cancellationToken)
    {
        var documents = reading.Documents;
        var first = await OnceAsync(assistant, bill, documents, purpose, cancellationToken);
        return first.Read.Kind == DraftAnswerKind.NotEnough
            && documents.All(d => d.Kind != BillDocumentKinds.Pasted) // a moderator who pastes a text chose what is read
            && AiDraftRules.WithComparison(documents, await texts.ReadComparisonAsync(bill.Number, reading.Address, cancellationToken)) is { } more
                ? await OnceAsync(assistant, bill, more, purpose, cancellationToken)
                : first;
    }

    private static async Task<DescriptionAnswer> OnceAsync(
        IAiAssistant assistant, BillFacts bill, IReadOnlyList<BillDocument> documents, DraftPurpose purpose, CancellationToken cancellationToken)
    {
        var raw = await assistant.DraftDescriptionAsync(new DraftSource(bill.Number, bill.Title, documents, purpose), cancellationToken);
        return new DescriptionAnswer(raw, raw.IsSuccess ? DraftAnswers.Read(raw.Value, documents.Count) : DraftAnswer.Invalid("no-answer"), documents);
    }
}
