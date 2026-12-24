using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IProposalSupports"/> (design 8.33.2): written as a side is, under the person's lock, with the same consent and refusals.</summary>
internal sealed class ProposalSupportService(
    IDbContextFactory<AppealsDb> contexts, BillRecords records, IParticipants participants, IBillProposals proposals, ISettings settings, TimeProvider clock) : IProposalSupports
{
    public async Task<Result<ProposalSupportCount>> SupportAsync(string billNumber, Guid proposalId, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Read after the lock: a consent withdrawn a moment ago is seen here (IPositionErasure takes the same lock).
        var participant = await participants.FindAsync(userId, cancellationToken);
        if (participant is null)
        {
            return Error.Forbidden("member.required");
        }

        if (MpAccounts.Refusal(participant) is { } mpAccount)
        {
            return mpAccount;
        }

        if (!participant.HasPositionConsent)
        {
            return Error.Conflict("consent.required");
        }

        if (await RefusalAsync(billNumber, proposalId, needsDescription: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        var record = await records.EnsureAsync(db, billNumber, cancellationToken);
        if (!record.IsSuccess)
        {
            return record.Error!;
        }

        if (await NotOpenAsync(record.Value, cancellationToken) is { } notOpen)
        {
            return notOpen;
        }

        if (!await db.ProposalSupports.AnyAsync(s => s.ProposalId == proposalId && s.UserId == userId, cancellationToken))
        {
            db.ProposalSupports.Add(new ProposalSupport { ProposalId = proposalId, UserId = userId, RecordId = record.Value.Id, CreatedAt = clock.GetUtcNow() });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await CountAsync(proposalId, cancellationToken);
    }

    public async Task<Result<ProposalSupportCount>> WithdrawAsync(string billNumber, Guid proposalId, Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdvisoryLocks.PersonAsync(db, userId, cancellationToken);

        // Taking back creates nothing: without a record there is no support to take back. Support of a proposal the source no
        // longer lists (design 7.2) is still the person's to take back.
        var record = await AppealReads.FindRecordAsync(db, billNumber, tracking: false, cancellationToken);
        if (await RefusalAsync(billNumber, proposalId, needsDescription: false, cancellationToken) is { } refused
            && !(refused.Code == NotFound && record is not null && await db.ProposalSupports.AnyAsync(
                s => s.ProposalId == proposalId && s.UserId == userId && s.RecordId == record.Id, cancellationToken)))
        {
            return refused;
        }

        if (record is not null)
        {
            if (await NotOpenAsync(record, cancellationToken) is { } notOpen)
            {
                return notOpen;
            }

            await db.ProposalSupports.Where(s => s.ProposalId == proposalId && s.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await CountAsync(proposalId, cancellationToken);
    }

    public async Task<MyProposalSupports> MineAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var supported = await db.ProposalSupports.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.ProposalId).ToListAsync(cancellationToken);
        return new MyProposalSupports(supported, (await participants.FindAsync(userId, cancellationToken))?.HasPositionConsent == true);
    }

    public async Task<IReadOnlyDictionary<Guid, ProposalSupportCount>> CountsAsync(IReadOnlyCollection<Guid> proposalIds, CancellationToken cancellationToken) =>
        await CountsAsync(proposalIds, await settings.GetAsync(SettingKeys.ProposalsSideMinimum, cancellationToken), cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ProposalSupportCount>> CountsAsync(IReadOnlyCollection<Guid> proposalIds, int sideMinimum, CancellationToken cancellationToken)
    {
        if (proposalIds.Count == 0)
        {
            return new Dictionary<Guid, ProposalSupportCount>();
        }

        var ids = proposalIds.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await (from s in db.ProposalSupports.AsNoTracking()
                          join r in db.BillRecords.AsNoTracking().Shown() on s.RecordId equals r.Id
                          join p in db.Positions.AsNoTracking() on new { s.RecordId, s.UserId } equals new { p.RecordId, p.UserId } into sides
                          from p in sides.DefaultIfEmpty()
                          where ids.Contains(s.ProposalId)
                          group p by s.ProposalId into g
                          select new { g.Key, Supporters = g.Count(), For = g.Count(p => p != null && p.Side == Sides.For), Against = g.Count(p => p != null && p.Side == Sides.Against) })
            .ToListAsync(cancellationToken);
        // Design 6.6: none while confirming is switched off.
        var confirmed = await settings.GetAsync(SettingKeys.IdentityEnabled, cancellationToken)
            ? await db.ConfirmedSupports.AsNoTracking().Where(c => ids.Contains(c.ProposalId)).ToDictionaryAsync(c => c.ProposalId, c => c.Supporters, cancellationToken)
            : [];
        var confirmedMinimum = confirmed.Count == 0 ? 0 : await settings.GetAsync(SettingKeys.IdentityGroupMinimum, cancellationToken);
        return rows.ToDictionary(r => r.Key, r => new ProposalSupportCount(r.Supporters, GroupRules.Publishable(r.For, sideMinimum), GroupRules.Publishable(r.Against, sideMinimum))
        {
            Confirmed = confirmed.TryGetValue(r.Key, out var number) ? ConfirmedRules.Shown(number, r.Supporters, confirmedMinimum) : null,
        });
    }

    private const string NotFound = "proposal.not-found";

    private async Task<ProposalSupportCount> CountAsync(Guid proposalId, CancellationToken ct) =>
        (await CountsAsync([proposalId], ct)).GetValueOrDefault(proposalId) ?? ProposalSupportCount.None;

    private async Task<Error?> RefusalAsync(string billNumber, Guid proposalId, bool needsDescription, CancellationToken ct) =>
        await proposals.FindAsync(proposalId, ct) is not { } proposal || proposal.BillNumber != AppealReads.NormaliseBillNumber(billNumber) ? Error.NotFound(NotFound)
        : !proposal.Open ? Error.Conflict("proposal.closed")
        : needsDescription && !proposal.Described ? Error.Conflict("proposal.not-described")
        : null;

    /// <summary>Taking part on a closed or hidden record, or a finished bill, is refused as a side is.</summary>
    private async Task<Error?> NotOpenAsync(BillRecord record, CancellationToken ct) =>
        RecordRules.CheckParticipation(record.Status, await records.IsFinishedAsync(record, record.BillNumber, ct)) is { } refused ? RuleErrors.Of(refused) : null;
}
