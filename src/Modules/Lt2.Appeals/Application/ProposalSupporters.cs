using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary><see cref="IProposalSupporters"/> (design 8.33.8), for the follow job and a member's own news (design 8.35.1).</summary>
internal sealed class ProposalSupporters(IDbContextFactory<AppealsDb> contexts) : IProposalSupporters
{
    public async Task<IReadOnlyList<SupportedProposal>> SupportedAsync(DateTimeOffset closedSince, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from r in db.BillRecords.AsNoTracking().Shown()
                      where r.ClosedAt == null || r.ClosedAt >= closedSince
                      join s in db.ProposalSupports.AsNoTracking() on r.Id equals s.RecordId
                      select new { s.ProposalId, r.BillNumber }).Distinct()
            .Select(s => new SupportedProposal(s.ProposalId, s.BillNumber)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProposalSupporter>> SupportersAsync(IReadOnlyCollection<Guid> proposalIds, CancellationToken cancellationToken)
    {
        if (proposalIds.Count == 0)
        {
            return [];
        }

        var ids = proposalIds.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from s in db.ProposalSupports.AsNoTracking()
                      join r in db.BillRecords.AsNoTracking().Shown() on s.RecordId equals r.Id
                      where ids.Contains(s.ProposalId)
                      select new ProposalSupporter(s.ProposalId, s.UserId, s.CreatedAt)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SupportedProposal>> OfMemberAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (from s in db.ProposalSupports.AsNoTracking()
                      join r in db.BillRecords.AsNoTracking().Shown() on s.RecordId equals r.Id
                      where s.UserId == userId
                      select new SupportedProposal(s.ProposalId, r.BillNumber)).ToListAsync(cancellationToken);
    }
}
