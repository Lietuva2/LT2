using Lt2.Appeals.Domain;
using Lt2.SharedKernel;

namespace Lt2.Appeals.Application;

/// <summary>What the assistant answered on a bill, read, and the documents the answer numbers; an error when the provider gave none.</summary>
internal sealed record DescriptionAnswer(Result<AiAnswer> Raw, DraftAnswer Read, IReadOnlyList<BillDocument> Documents);

/// <summary>
/// Asking the assistant for a bill's description from the documents the server read (design 8.11.4, 8.13), the same for the
/// summary job and a moderator's draft: from the explanatory note and the bill's text; and once more with the comparison version
/// (lyginamasis variantas) of the same version of the bill, when it has one and the assistant answers that those are not enough,
/// or describes the bill but says that it lacked that version (owner, 2026-12-30 and 2026-12-31). A description already given
/// stands when the second answer is not one. The answer's public note never says that a document was missing
/// (<see cref="DraftStatements"/>).
/// </summary>
internal static class DescriptionDrafting
{
    /// <param name="reading">
    /// All that was read, also what does not fit into the first request (<see cref="AiDraftRules.Sendable"/>): the second may have
    /// room for it when the note is left out.
    /// </param>
    public static async Task<DescriptionAnswer> AskAsync(
        IAiAssistant assistant, IBillTextSource texts, BillFacts bill, BillReading reading, DraftPurpose purpose, CancellationToken cancellationToken)
    {
        var documents = AiDraftRules.Sendable(reading.Documents);
        var first = await OnceAsync(assistant, bill, documents, purpose, cancellationToken);
        if ((first.Read.Kind != DraftAnswerKind.NotEnough && !first.Read.WantsComparison)
            || documents.Any(d => d.Kind == BillDocumentKinds.Pasted) // a moderator who pastes a text chose what is read
            || AiDraftRules.WithComparison(reading.Documents, await texts.ReadComparisonAsync(bill.Number, reading.Address, cancellationToken)) is not { } more)
        {
            return first;
        }

        var second = await OnceAsync(assistant, bill, more, purpose, cancellationToken);
        return second.Read.Kind == DraftAnswerKind.Valid || first.Read.Kind == DraftAnswerKind.NotEnough ? second : first;
    }

    private static async Task<DescriptionAnswer> OnceAsync(
        IAiAssistant assistant, BillFacts bill, IReadOnlyList<BillDocument> documents, DraftPurpose purpose, CancellationToken cancellationToken)
    {
        var raw = await assistant.DraftDescriptionAsync(new DraftSource(bill.Number, bill.Title, documents, purpose), cancellationToken);
        var read = raw.IsSuccess ? DraftAnswers.Read(raw.Value.Text, documents.Count) : DraftAnswer.Invalid("no-answer");
        return new DescriptionAnswer(raw, read.Statement is { } statement ? read with { Statement = DraftStatements.Publishable(statement, documents) } : read, documents);
    }
}
