using System.Globalization;
using Lt2.Parliament.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Lt2.Parliament.Import;

/// <summary>One line of what a run changed (<see cref="ImportChange"/>), before it is stored.</summary>
internal sealed record ImportChangeNote(string Kind, string? Subject, int Count);

/// <summary>
/// Design 7.2, "What each run brought": what the changes one applied answer makes, as the change tracker holds them before
/// they are saved, mean to a reader. Rows that only come with another change (a result's ballots, a vote's bills, the
/// statistics) are not counted on their own; every change not named is <see cref="ImportChangeKinds.Other"/>.
/// </summary>
internal static class ImportChangeNotes
{
    public static IReadOnlyList<ImportChangeNote> Of(IEnumerable<EntityEntry> entries)
    {
        var counts = new Dictionary<(string Kind, string? Subject), int>();
        void Add(string kind, string? subject = null) =>
            counts[(kind, subject)] = counts.GetValueOrDefault((kind, subject)) + 1;

        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var added = entry.State == EntityState.Added;
            var modified = entry.State == EntityState.Modified;
            switch (entry.Entity)
            {
                case FetchState or RawDocument or ImportRun or ImportChange or Ballot or VoteBill or FactionPositionRow or MpStat or BillProposalAuthor or BillInitiator or PastCommitteeSitting or BillCommittee:
                    break;
                case Term or Session or Person or Mandate or Body or Membership or Contact:
                    Add(ImportChangeKinds.Members);
                    break;
                case Sitting sitting:
                    var id = Id(sitting.Id);
                    if (added)
                    {
                        Add(ImportChangeKinds.SittingListed, id);
                    }

                    var started = sitting.StartsAt is not null && (added || Was(entry, nameof(Sitting.StartsAt)) is null);
                    var ended = sitting.EndsAt is not null && (added || Was(entry, nameof(Sitting.EndsAt)) is null);
                    if (started)
                    {
                        Add(ImportChangeKinds.SittingStarted, id);
                    }

                    if (ended)
                    {
                        Add(ImportChangeKinds.SittingEnded, id);
                    }

                    if (modified && !started && !ended)
                    {
                        Add(ImportChangeKinds.Other, RecordOf(entry.Entity));
                    }

                    break;
                case AgendaItem item:
                    var listedBefore = !added && entry.State != EntityState.Deleted && (bool)Was(entry, nameof(AgendaItem.Listed))!;
                    var listedNow = entry.State != EntityState.Deleted && item.Listed;
                    if (listedNow && !listedBefore)
                    {
                        Add(ImportChangeKinds.AgendaAdded, Id(item.SittingId));
                    }
                    else if (listedBefore && !listedNow)
                    {
                        Add(ImportChangeKinds.AgendaRemoved, Id(item.SittingId));
                    }
                    else if (OthersModified(entry, nameof(AgendaItem.Position)) || added || entry.State == EntityState.Deleted)
                    {
                        // An item only the proceedings know, a new stage or title; a new place in the agenda alone is not news.
                        Add(ImportChangeKinds.Other, RecordOf(entry.Entity));
                    }

                    break;
                case Vote vote:
                    if (added)
                    {
                        Add(ImportChangeKinds.VoteAdded, Id(vote.Id));
                    }
                    else if (modified && vote.HasResult && !(bool)Was(entry, nameof(Vote.HasResult))!)
                    {
                        Add(ImportChangeKinds.VoteResult, Id(vote.Id));
                    }
                    else
                    {
                        Add(ImportChangeKinds.Other, RecordOf(entry.Entity));
                    }

                    break;
                case Bill bill when added:
                    Add(ImportChangeKinds.BillAdded, bill.Number);
                    break;
                case Speech speech when added:
                    Add(ImportChangeKinds.Speeches, Id(speech.AgendaItemId));
                    break;
                default:
                    Add(ImportChangeKinds.Other, RecordOf(entry.Entity));
                    break;
            }
        }

        return counts.Select(c => new ImportChangeNote(c.Key.Kind, c.Key.Subject, c.Value)).ToList();
    }

    /// <summary>A day's approved agenda that changed <paramref name="count"/> of the day's planned rows (design 8.4).</summary>
    public static ImportChangeNote ApprovedDay(DateOnly day, int count) =>
        new(ImportChangeKinds.ApprovedAgenda, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), count);

    private static string RecordOf(object entity) => entity switch
    {
        Sitting => ImportRecordKinds.Sitting,
        AgendaItem => ImportRecordKinds.AgendaItem,
        Vote => ImportRecordKinds.Vote,
        Bill => ImportRecordKinds.Bill,
        Speech => ImportRecordKinds.Speech,
        Agenda.PlannedItem => ImportRecordKinds.PlannedItem,
        CommitteeSitting => ImportRecordKinds.CommitteeSitting,
        BillProposal => ImportRecordKinds.Proposal,
        LegalAct => ImportRecordKinds.LegalAct,
        BillOutcome => ImportRecordKinds.BillOutcome,
        _ => ImportRecordKinds.Record,
    };

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static object? Was(EntityEntry entry, string property) => entry.Property(property).OriginalValue;

    private static bool OthersModified(EntityEntry entry, params string[] except) =>
        entry.State == EntityState.Modified
        && entry.Properties.Any(p => p.IsModified && !except.Contains(p.Metadata.Name) && p.Metadata.Name != nameof(AgendaItem.Listed));
}
