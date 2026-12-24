using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.DemoData;

/// <summary>
/// Part of <c>--demo-appeal</c> (design 6.6): about three in ten of the invented people on <see cref="DemoAppeal.Bill"/> count as
/// confirmed persons, so "iš jų patvirtintų asmenų" can be seen beside the totals and the proposals' supporters. Only the counts
/// know of them: their accounts hold no confirmation, for nobody invented has a personal code to keep a hash of.
/// </summary>
internal static class DemoConfirmed
{
    /// <summary>Marks the share and counts it as the night's job does; repeatable. Returns how many people were marked now.</summary>
    public static async Task<int> SeedAsync(DemoModules modules, InventedRecordSpec people, CancellationToken cancellationToken)
    {
        await using var scope = modules.Scope();
        await using var db = await InventedRecord.Context(scope, cancellationToken);
        var chosen = people.Positions.Select(p => p.UserId).Where((_, i) => i % 10 is 1 or 4 or 8).ToList();
        var there = (await db.ConfirmedPersons.AsNoTracking().Where(c => chosen.Contains(c.UserId)).Select(c => c.UserId).ToListAsync(cancellationToken)).ToHashSet();
        var missing = chosen.Where(u => !there.Contains(u)).ToList();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await AdvisoryLocks.ConfirmedAsync(db, cancellationToken);
            await InventedRecord.AddRangeAsync(db, missing.Select(u => new ConfirmedPerson { UserId = u }), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await ConfirmedCounts.CountAsync(db, SettingKeys.IdentityGroupMinimum.Default, cancellationToken);
        return missing.Count;
    }
}
