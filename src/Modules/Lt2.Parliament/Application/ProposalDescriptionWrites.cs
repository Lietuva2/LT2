using System.Text.Json;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Infrastructure;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Parliament.Application;

/// <summary>
/// <see cref="IProposalDescriptions"/> (design 8.33.3): a moderator's description of a proposal, or its removal, under the
/// proposal's row lock, with the audit entry in the same transaction. Either way the AI does not write it again.
/// </summary>
internal sealed class ProposalDescriptionWrites(IDbContextFactory<ParliamentDb> contexts, IAuditLog audit, TimeProvider clock) : IProposalDescriptions
{
    public async Task<Result<Unit>> WriteAsync(Guid proposalId, string? title, string? text, StaffActor moderator, CancellationToken cancellationToken)
    {
        var newTitle = title?.Trim() ?? "";
        var newText = text?.Trim() ?? "";
        if (ProposalDescriptionRules.Check(newTitle, newText) is { } invalid)
        {
            return Error.Validation(invalid, invalid == "proposal-title.invalid" ? "title" : "text");
        }

        return await ChangeAsync(proposalId, moderator, "moderation.proposal.describe", (db, current) =>
        {
            var now = clock.GetUtcNow();
            if (current is null)
            {
                current = new ProposalDescription { ProposalId = proposalId, FirstWrittenAt = now };
                db.ProposalDescriptions.Add(current);
            }

            current.Title = newTitle;
            current.Text = newText;
            current.Source = DescriptionSources.Moderator;
            current.WrittenAt = now;
        }, cancellationToken);
    }

    public Task<Result<Unit>> RemoveAsync(Guid proposalId, StaffActor moderator, CancellationToken cancellationToken) =>
        ChangeAsync(proposalId, moderator, "moderation.proposal.undescribe", (db, current) =>
        {
            if (current is not null)
            {
                db.ProposalDescriptions.Remove(current);
            }
        }, cancellationToken);

    private async Task<Result<Unit>> ChangeAsync(
        Guid proposalId, StaffActor moderator, string action, Action<ParliamentDb, ProposalDescription?> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moderator);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM parliament.bill_proposal WHERE id = {proposalId} FOR UPDATE").ToListAsync(cancellationToken);
        var bill = await (from p in db.BillProposals
                          join b in db.Bills on p.BillId equals b.Id
                          where p.Id == proposalId && p.GoneAt == null
                          select b.Number).FirstOrDefaultAsync(cancellationToken);
        if (bill is null)
        {
            return Error.NotFound("proposal.not-found");
        }

        var current = await db.ProposalDescriptions.FirstOrDefaultAsync(d => d.ProposalId == proposalId, cancellationToken);
        var before = current?.Source;
        change(db, current);

        // The day's count of the provider's asks is kept (the reader adds its own when it was asking just now): only what is
        // tried again changes.
        var attempt = await db.ProposalAttempts.FirstOrDefaultAsync(a => a.ProposalId == proposalId, cancellationToken);
        if (attempt is null)
        {
            attempt = new ProposalAttempt { ProposalId = proposalId, TriedAt = clock.GetUtcNow() };
            db.ProposalAttempts.Add(attempt);
        }

        attempt.Outcome = ProposalAttemptOutcomes.Moderator;
        attempt.NextAt = null;
        attempt.ModeratorChanges++;
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            new AuditEntry(action, moderator.UserId, moderator.Role, "proposal:" + proposalId,
                JsonSerializer.SerializeToElement(new { bill, before }, JsonSerializerOptions.Web), moderator.IpHash),
            transaction.GetDbTransaction(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }
}
