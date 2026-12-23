using System.Linq.Expressions;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Parliament.Infrastructure;

/// <summary><see cref="IBillProposals"/> (design 8.33): proposals with their descriptions, each open or decided by <see cref="ProposalRules.IsOpen"/>.</summary>
internal sealed class BillProposalReads(IDbContextFactory<ParliamentDb> contexts) : IBillProposals
{
    public async Task<ProposalFacts?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => p.Id == id, cancellationToken)).SingleOrDefault().Facts;
    }

    public async Task<IReadOnlyList<ProposalFacts>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        if (billNumbers.Count == 0)
        {
            return [];
        }

        var list = billNumbers.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => db.Bills.Any(b => b.Id == p.BillId && list.Contains(b.Number)), cancellationToken)).Select(f => f.Facts).ToList();
    }

    public async Task<IReadOnlyList<ProposalFacts>> OpenDescribedAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await FactsAsync(db, p => !p.Withdrawn && db.ProposalDescriptions.Any(d => d.ProposalId == p.Id), cancellationToken))
            .Select(f => f.Facts).Where(f => f.Open).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, ProposalMakers>> MakersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProposalMakers>();
        }

        var list = ids.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.BillProposals.AsNoTracking().Where(p => list.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Institution,
                Names = db.BillProposalAuthors.Where(a => a.ProposalId == p.Id).OrderBy(a => a.Position).Select(a => a.Name).ToList(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => new ProposalMakers(r.Names, r.Institution));
    }

    /// <summary>
    /// The proposals <paramref name="which"/> finds, the newest first, each with its bill's id: one command for them, one for when
    /// the Seimas last decided on their bills.
    /// </summary>
    internal static async Task<IReadOnlyList<(ProposalFacts Facts, Guid BillId)>> FactsAsync(
        ParliamentDb db, Expression<Func<BillProposal, bool>> which, CancellationToken cancellationToken)
    {
        var rows = await (from p in db.BillProposals.AsNoTracking().Where(which)
                          join b in db.Bills.AsNoTracking() on p.BillId equals b.Id
                          join d in db.ProposalDescriptions.AsNoTracking() on p.Id equals d.ProposalId into described
                          from d in described.DefaultIfEmpty()
                          orderby p.RegisteredOn descending, p.Revision descending, p.Url
                          select new
                          {
                              p.Id,
                              p.BillId,
                              b.Number,
                              p.RegisteredOn,
                              p.Withdrawn,
                              Title = d == null ? null : d.Title,
                              Text = d == null ? null : d.Text,
                              Source = d == null ? null : d.Source,
                              FirstWrittenAt = d == null ? (DateTimeOffset?)null : d.FirstWrittenAt,
                          }).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var billIds = rows.Select(r => r.BillId).Distinct().ToList();
        var decisions = await (from vb in db.VoteBills.AsNoTracking()
                               join v in db.Votes.AsNoTracking() on vb.VoteId equals v.Id
                               where billIds.Contains(vb.BillId) && v.Kind == VoteKind.StageResult
                                     && (v.Stage == BillStage.Consideration || v.Stage == BillStage.Adoption)
                               group v by vb.BillId into g
                               select new { BillId = g.Key, Last = g.Max(v => v.HeldAt), Adopted = g.Any(v => v.Stage == BillStage.Adoption) })
            .ToDictionaryAsync(g => g.BillId, cancellationToken);
        var ended = (await db.BillOutcomes.AsNoTracking().Where(o => billIds.Contains(o.BillId) && o.Outcome != null).Select(o => o.BillId).ToListAsync(cancellationToken))
            .ToHashSet();
        return rows.Select(r =>
        {
            var decision = decisions.GetValueOrDefault(r.BillId);
            var open = ProposalRules.IsOpen(
                r.Withdrawn, r.RegisteredOn, decision is { Adopted: true } || ended.Contains(r.BillId), decision is null ? null : VilniusTime.DateOf(decision.Last));
            return (new ProposalFacts(r.Id, r.Number, r.RegisteredOn, r.Withdrawn, open, r.Title, r.Text, r.Source, r.FirstWrittenAt), r.BillId);
        }).ToList();
    }
}
