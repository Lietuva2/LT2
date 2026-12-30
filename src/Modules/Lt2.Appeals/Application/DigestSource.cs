using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Appeals.Application;

/// <summary>
/// <see cref="IDigestSource"/>: every open bill record with the numbers a summary would carry, and the published arguments a
/// summary chooses from (design 8.4, 8.19.2); no author, no person.
/// </summary>
internal sealed class DigestSource(
    IDbContextFactory<AppealsDb> contexts, AppealReads reads, BillRecords records, IBillCatalogue bills, IPlannedAgenda agenda, IPartySupporters supporters, ISettings settings,
    IBillProposals proposals, IProposalSupports supports, IReadableTitles readable) : IDigestSource
{
    public async Task<IReadOnlyList<MpStance>> PublishedResponsesAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumbers);
        if (billNumbers.Count == 0)
        {
            return [];
        }

        var numbers = billNumbers.ToList();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await db.MpResponses.AsNoTracking()
                .Where(r => numbers.Contains(r.BillNumber) && r.Status == ResponseStatuses.Published)
                .Select(r => new { r.SeimasPersonId, r.BillNumber, r.Stance, r.PublishedAt, r.EditedAt })
                .ToListAsync(cancellationToken))
            .Select(r => new MpStance(r.SeimasPersonId, r.BillNumber, r.Stance, r.EditedAt ?? r.PublishedAt))
            .ToList();
    }

    /// <summary>Sets <c>first_summarised_at</c> once on each record, in the sender's transaction (design 8.12.2, 8.19.1).</summary>
    public async Task MarkSummarisedAsync(IReadOnlyCollection<Guid> recordIds, DateTimeOffset at, System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        if (recordIds.Count == 0)
        {
            return;
        }

        if (transaction is not Npgsql.NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("Marking records summarised needs a PostgreSQL transaction.", nameof(transaction));
        }

        await using var command = new Npgsql.NpgsqlCommand(
            "UPDATE appeals.bill_record SET first_summarised_at = @at WHERE id = ANY(@ids) AND first_summarised_at IS NULL", connection, npgsql);
        command.Parameters.AddWithValue("at", at.ToUniversalTime());
        command.Parameters.AddWithValue("ids", recordIds.ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DigestCandidate>> CandidatesAsync(CancellationToken cancellationToken) =>
        await CandidatesOfAsync(null, await settings.CommittedConfirmedMinimumAsync(cancellationToken), cancellationToken);

    public async Task<DigestCandidate?> CandidateAsync(Guid recordId, CancellationToken cancellationToken) =>
        (await CandidatesOfAsync([recordId], await settings.CommittedConfirmedMinimumAsync(cancellationToken), cancellationToken)).SingleOrDefault();

    public async Task<IReadOnlyList<DigestCandidate>> CandidatesAsync(IReadOnlyCollection<Guid> recordIds, int? confirmedMinimum, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        return recordIds.Count == 0 ? [] : await CandidatesOfAsync(recordIds.Distinct().ToList(), confirmedMinimum, cancellationToken);
    }

    /// <summary>Every open record, or only those of <paramref name="recordIds"/> that are open.</summary>
    private async Task<IReadOnlyList<DigestCandidate>> CandidatesOfAsync(List<Guid>? recordIds, int? confirmedMinimum, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var open = db.BillRecords.AsNoTracking().Where(a => a.Status == BillRecordStatuses.Open);
        var candidates = await (recordIds is null ? open : open.Where(a => recordIds.Contains(a.Id))).ToListAsync(cancellationToken);
        var appeals = await records.WithoutPendingRejectionsAsync(candidates, cancellationToken);
        if (appeals.Count == 0)
        {
            return [];
        }

        var ids = appeals.Select(a => a.Id).ToList();
        var counts = AppealReads.WithConfirmed(appeals, await reads.CountsAsync(db, ids, cancellationToken), confirmedMinimum);
        var thresholdSettings = await reads.ThresholdSettingsAsync(cancellationToken);
        var titles = await bills.FindManyAsync(appeals.Select(a => a.BillNumber).ToList(), cancellationToken);
        var plain = await readable.ShareableAsync(appeals.Select(a => a.BillNumber).ToList(), cancellationToken);
        var planned = await agenda.DaysForBillsAsync(appeals.Select(a => a.BillNumber).ToList(), cancellationToken);
        var surges = await reads.SurgesAsync(db, ids, cancellationToken);

        var result = new List<DigestCandidate>();
        foreach (var record in appeals)
        {
            var c = counts[record.Id];
            var threshold = AppealReads.Threshold(record, c, thresholdSettings);
            var surge = surges.GetValueOrDefault(record.Id);
            var days = planned.GetValueOrDefault(record.BillNumber) ?? [];
            result.Add(new DigestCandidate(
                record.Id,
                record.BillNumber,
                titles.GetValueOrDefault(record.BillNumber)?.Title ?? record.BillNumber,
                c.For,
                c.ForOlderThan30Days,
                c.Against,
                c.AgainstOlderThan30Days,
                threshold.Value,
                threshold.Reached,
                record.Sending == "held",
                surge?.SharePercent,
                surge?.WindowHours,
                days.Count > 0 ? days[0] : null)
            {
                PlannedDays = days,
                PlainTitle = plain.GetValueOrDefault(record.BillNumber),
                ForConfirmed = c.ForConfirmed,
                AgainstConfirmed = c.AgainstConfirmed,
            });
        }

        return result;
    }

    public async Task<IReadOnlyList<DigestPoolReason>> ReasonPoolAsync(IReadOnlyCollection<Guid> recordIds, DateTimeOffset publishedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        if (recordIds.Count == 0)
        {
            return [];
        }

        var ids = recordIds.ToList();
        var by = publishedBy.ToUniversalTime();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var published = await db.Reasons.AsNoTracking()
            .Where(r => ids.Contains(r.RecordId) && r.Status == ReasonStatuses.Published && r.FirstPublicAt != null && r.FirstPublicAt <= by)
            .Select(r => new { r.Id, r.RecordId, r.Side, r.Text, r.ProposalIds, PublishedAt = r.FirstPublicAt!.Value })
            .ToListAsync(cancellationToken);
        var endorsements = await AppealReads.EndorsementCountsAsync(db, published.Select(r => r.Id).ToList(), cancellationToken);
        var named = await reads.NamedProposalsAsync(published.Select(r => r.ProposalIds), cancellationToken);
        return published
            .Select(r => new DigestPoolReason(r.Id, r.RecordId, r.Side, r.Text, endorsements.GetValueOrDefault(r.Id), r.PublishedAt)
            {
                Proposals = named.Of(r.ProposalIds).Select(p => new DigestReasonProposal(p.Title, p.ByAi)).ToList(),
            })
            .ToList();
    }

    public async Task<IReadOnlyList<DigestStatementFacts>> OrganisationStatementsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumbers);
        var numbers = billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList();
        if (numbers.Count == 0)
        {
            return [];
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return (await (from s in db.OrganisationStatements.AsNoTracking()
                       join o in db.Organisations.AsNoTracking() on s.OrganisationId equals o.Id
                       where numbers.Contains(s.BillNumber) && s.Status == StatementStatuses.Published
                       select new
                       {
                           s.Id, OrganisationId = o.Id, o.Slug, o.Name, s.BillNumber, s.Stance, s.Status, OrganisationStatus = o.Status, o.ConfirmedBy,
                           o.KeptOutOfSummariesAt, OrganisationSeenAt = o.SeenAt, s.FirstPublicAt, s.PublishedAt,
                       })
                .ToListAsync(cancellationToken))
            .Select(r => new DigestStatementFacts(
                r.Id, r.OrganisationId, r.Slug, r.Name, r.BillNumber, r.Stance, r.Status, r.OrganisationStatus, r.ConfirmedBy is not null,
                r.KeptOutOfSummariesAt is not null, r.OrganisationSeenAt is not null, r.FirstPublicAt, r.PublishedAt))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, DigestProposals>> ProposalsAsync(
        IReadOnlyCollection<string> billNumbers, DateTimeOffset preparedAt, DigestProposalMinimums minimums, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(billNumbers);
        ArgumentNullException.ThrowIfNull(minimums);
        var result = new Dictionary<string, DigestProposals>(StringComparer.OrdinalIgnoreCase);
        var open = (await proposals.OfBillsAsync(billNumbers.Select(AppealReads.NormaliseBillNumber).Distinct().ToList(), cancellationToken)).Where(p => p.Open).ToList();
        if (open.Count == 0)
        {
            return result;
        }

        var minimum = minimums.Named;
        var counts = await supports.CountsAsync(open.Where(p => p.Described).Select(p => p.Id).ToList(), minimums.Side, minimums.Confirmed, cancellationToken);
        var named = open.GroupBy(p => p.BillNumber).ToDictionary(
            g => g.Key,
            g => DigestProposalRules.Named(
                g.Select(p => new DigestProposalFacts(p.Id, p.RegisteredOn, p.DescribedAt, counts.GetValueOrDefault(p.Id)?.Supporters ?? 0)), minimum, preparedAt));
        var facts = open.ToDictionary(p => p.Id);
        var makers = await proposals.MakersAsync(named.Values.SelectMany(n => n).Select(p => p.Id).ToList(), cancellationToken);
        foreach (var (bill, chosen) in named.Where(n => n.Value.Count > 0))
        {
            // A side's line names only a proposal old enough to be in the prepared summary and supported enough to be named.
            var mayName = open.Where(p => p.BillNumber == bill && p.DescribedAt <= preparedAt && counts.GetValueOrDefault(p.Id)?.Supporters >= minimum).ToList();
            result[bill] = new DigestProposals(
                chosen.Select(p =>
                {
                    var maker = makers.GetValueOrDefault(p.Id);
                    return new DigestProposal(
                        p.Id, facts[p.Id].Title!, facts[p.Id].Source == DescriptionSources.Ai, maker?.Names ?? [], maker?.Institution, p.Supporters, counts[p.Id].Against,
                        DigestProposalRules.Refused(facts[p.Id].Decisions))
                    {
                        Confirmed = counts[p.Id].Confirmed,
                    };
                }).ToList(),
                open.Count(p => p.BillNumber == bill),
                SideProposalRules.Top(mayName.Select(p => (p, counts[p.Id].For))),
                SideProposalRules.Top(mayName.Select(p => (p, counts[p.Id].Against))));
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<PartyNumbers>>> PartyNumbersAsync(IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        var byParty = await supporters.SupportersByPartyAsync(cancellationToken);
        var result = new Dictionary<Guid, IReadOnlyList<PartyNumbers>>();
        if (byParty.Count == 0 || recordIds.Count == 0)
        {
            return result;
        }

        var ids = recordIds.ToList();
        var minimum = await settings.GetAsync(SettingKeys.DigestPartyGroupMinimum, cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var totals = await reads.CountsAsync(db, ids, cancellationToken);

        // One query per party for all the records, not one per record and party.
        var sidesByParty = new Dictionary<string, Dictionary<(Guid RecordId, string Side), int>>();
        foreach (var (party, users) in byParty)
        {
            var userList = users.ToList();
            sidesByParty[party] = (await db.Positions.AsNoTracking()
                    .Where(p => ids.Contains(p.RecordId) && userList.Contains(p.UserId))
                    .GroupBy(p => new { p.RecordId, p.Side })
                    .Select(g => new { g.Key.RecordId, g.Key.Side, Count = g.Count() })
                    .ToListAsync(cancellationToken))
                .ToDictionary(r => (r.RecordId, r.Side), r => r.Count);
        }

        foreach (var recordId in ids)
        {
            var numbers = new List<PartyNumbers>();
            foreach (var (party, _) in byParty)
            {
                var sides = sidesByParty[party];
                var forCount = sides.GetValueOrDefault((recordId, Sides.For));
                var againstCount = sides.GetValueOrDefault((recordId, Sides.Against));

                // Each side's group is published only from Digest:PartyGroupMinimum people (design 6.3, 8.4), and only when
                // the rest of that side is not a smaller group that subtraction from the total shown beside it would reveal.
                var published = new PartyNumbers(
                    party,
                    GroupRules.PublishableBeside(forCount, totals[recordId].For, minimum),
                    GroupRules.PublishableBeside(againstCount, totals[recordId].Against, minimum));
                if (published.For is not null || published.Against is not null)
                {
                    numbers.Add(published);
                }
            }

            result[recordId] = numbers;
        }

        return result;
    }
}
