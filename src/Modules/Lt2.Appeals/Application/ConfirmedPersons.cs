using System.Data.Common;
using Lt2.Appeals.Domain;
using Lt2.Appeals.Infrastructure;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Appeals.Application;

/// <summary>
/// The people whose sides the counts of confirmed persons include (design 6.2, 6.6), told by Identity in its own transaction. No number
/// shown changes here: people join and leave them at the night's count (<see cref="ConfirmedCounts"/>). Every write takes the
/// lock of the confirmed persons, so the count sees each person's change whole.
/// </summary>
internal sealed class ConfirmedPersons : IConfirmedPersons
{
    public async Task AddAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var npgsql = Of(transaction);
        await LockAsync(npgsql, cancellationToken);
        await using var insert = new NpgsqlCommand(
            "INSERT INTO appeals.confirmed_person (user_id, counted) VALUES (@user, false) ON CONFLICT (user_id) DO NOTHING", npgsql.Connection, npgsql);
        insert.Parameters.AddWithValue("user", userId);
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task RemoveAsync(Guid userId, DbTransaction transaction, CancellationToken cancellationToken) => LeaveAsync(userId, Of(transaction), cancellationToken);

    /// <summary>
    /// Deletes the person's row; of one the numbers include, only that someone left is kept, so the next count knows how many it
    /// would show leaving. Someone never confirmed takes no lock.
    /// </summary>
    public static async Task LeaveAsync(Guid userId, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using (var known = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM appeals.confirmed_person WHERE user_id = @user)", transaction.Connection, transaction))
        {
            known.Parameters.AddWithValue("user", userId);
            if (await known.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return;
            }
        }

        await LockAsync(transaction, cancellationToken);
        await using var leave = new NpgsqlCommand(
            """
            WITH gone AS (DELETE FROM appeals.confirmed_person WHERE user_id = @user RETURNING counted)
            INSERT INTO appeals.confirmed_state (id, "left") SELECT @id, 1 FROM gone WHERE counted
            ON CONFLICT (id) DO UPDATE SET "left" = confirmed_state."left" + 1
            """,
            transaction.Connection,
            transaction);
        leave.Parameters.AddWithValue("user", userId);
        leave.Parameters.AddWithValue("id", ConfirmedState.OnlyId);
        await leave.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlTransaction Of(DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return transaction as NpgsqlTransaction ?? throw new ArgumentException("The confirmed persons need a PostgreSQL transaction.", nameof(transaction));
    }

    private static async Task LockAsync(NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(AdvisoryLocks.Sql, transaction.Connection, transaction);
        command.Parameters.AddWithValue("key", AdvisoryLocks.ConfirmedKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>
/// The night's count of the confirmed persons (design 6.6): of each side of every record not closed, and of the supporters of its
/// proposals. It stores only numbers that may be shown (<see cref="ConfirmedRules.Shown"/>), so no small one is anywhere to read.
/// </summary>
internal static class ConfirmedCounts
{
    public static async Task<int> CountAsync(AppealsDb db, int minimum, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.ConfirmedAsync(db, ct);
        var joined = await db.ConfirmedPersons.CountAsync(p => !p.Counted, ct);
        var left = await db.ConfirmedStates.Select(s => s.Left).SingleOrDefaultAsync(ct);
        var step = ConfirmedRules.StepOf(joined, left, minimum);
        if (step == ConfirmedStep.Wait)
        {
            return 0;
        }

        if (step == ConfirmedStep.CountEveryone)
        {
            await db.ConfirmedPersons.Where(p => !p.Counted).ExecuteUpdateAsync(s => s.SetProperty(p => p.Counted, true), ct);
            await db.ConfirmedStates.ExecuteDeleteAsync(ct);
        }

        var changed = await SidesAsync(db, minimum, ct) + await SupportersAsync(db, minimum, ct);
        await transaction.CommitAsync(ct);
        return changed;
    }

    private static async Task<int> SidesAsync(AppealsDb db, int minimum, CancellationToken ct)
    {
        var rows = await (from p in db.Positions
                          join c in db.ConfirmedPersons.Where(c => c.Counted) on p.UserId equals c.UserId into persons
                          from c in persons.DefaultIfEmpty()
                          where db.BillRecords.Any(r => r.Id == p.RecordId && r.Status != BillRecordStatuses.Closed)
                          group c by new { p.RecordId, p.Side } into g
                          select new { g.Key.RecordId, g.Key.Side, Total = g.Count(), Confirmed = g.Count(c => c != null) })
            .Where(g => g.Confirmed >= minimum)
            .ToListAsync(ct);
        var shown = rows.ToDictionary(r => (r.RecordId, r.Side), r => ConfirmedRules.Shown(r.Confirmed, r.Total, minimum));

        var ids = rows.Select(r => r.RecordId).ToHashSet();
        var changed = 0;
        foreach (var record in await db.BillRecords.AsNoTracking()
                     .Where(r => r.Status != BillRecordStatuses.Closed && (ids.Contains(r.Id) || r.ConfirmedFor != null || r.ConfirmedAgainst != null))
                     .Select(r => new { r.Id, r.ConfirmedFor, r.ConfirmedAgainst })
                     .ToListAsync(ct))
        {
            var confirmedFor = shown.GetValueOrDefault((record.Id, Sides.For));
            var confirmedAgainst = shown.GetValueOrDefault((record.Id, Sides.Against));
            if (confirmedFor != record.ConfirmedFor || confirmedAgainst != record.ConfirmedAgainst)
            {
                // Asked again as it is written: a record closed since keeps the numbers it closed with.
                changed += await db.BillRecords.Where(r => r.Id == record.Id && r.Status != BillRecordStatuses.Closed)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConfirmedFor, confirmedFor).SetProperty(r => r.ConfirmedAgainst, confirmedAgainst), ct);
            }
        }

        return changed;
    }

    private static async Task<int> SupportersAsync(AppealsDb db, int minimum, CancellationToken ct)
    {
        var rows = await (from s in db.ProposalSupports
                          join c in db.ConfirmedPersons.Where(c => c.Counted) on s.UserId equals c.UserId into persons
                          from c in persons.DefaultIfEmpty()
                          where db.BillRecords.Any(r => r.Id == s.RecordId && r.Status != BillRecordStatuses.Closed)
                          group c by new { s.ProposalId, s.RecordId } into g
                          select new { g.Key.ProposalId, g.Key.RecordId, Total = g.Count(), Confirmed = g.Count(c => c != null) })
            .Where(g => g.Confirmed >= minimum)
            .ToListAsync(ct);
        var shown = rows.Select(r => (r.ProposalId, r.RecordId, Supporters: ConfirmedRules.Shown(r.Confirmed, r.Total, minimum)))
            .Where(r => r.Supporters is not null)
            .ToDictionary(r => r.ProposalId, r => (r.RecordId, Supporters: r.Supporters!.Value));

        var stored = await db.ConfirmedSupports
            .Where(c => db.BillRecords.Any(r => r.Id == c.RecordId && r.Status != BillRecordStatuses.Closed))
            .ToDictionaryAsync(c => c.ProposalId, ct);
        db.ConfirmedSupports.RemoveRange(stored.Values.Where(c => !shown.ContainsKey(c.ProposalId)));
        foreach (var (proposalId, (recordId, supporters)) in shown)
        {
            if (stored.TryGetValue(proposalId, out var row))
            {
                row.Supporters = supporters;
            }
            else
            {
                db.ConfirmedSupports.Add(new ConfirmedSupport { ProposalId = proposalId, RecordId = recordId, Supporters = supporters });
            }
        }

        return await db.SaveChangesAsync(ct);
    }
}
