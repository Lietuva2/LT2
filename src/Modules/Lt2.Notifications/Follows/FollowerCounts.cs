using System.Data.Common;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Outbox;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lt2.Notifications.Follows;

/// <summary>
/// <see cref="IFollowerCounts"/> (design 8.11.2, owner 2026-11-16): how many follow one thing, counted from <c>notify.follow</c>
/// when asked; a number only, never who.
/// </summary>
internal sealed class FollowerCounts(IDbContextFactory<NotificationsDb> contexts) : IFollowerCounts
{
    public Task<int> BillAsync(string billNumber, CancellationToken cancellationToken) =>
        CountAsync(FollowKinds.Bill, billNumber.Trim().ToUpperInvariant(), cancellationToken);

    public async Task<IReadOnlyDictionary<string, int>> BillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken)
    {
        var keys = billNumbers.Select(n => n.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count == 0)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Follows.AsNoTracking()
            .Where(f => f.Kind == FollowKinds.Bill && keys.Contains(f.Key))
            .GroupBy(f => f.Key)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, StringComparer.Ordinal, cancellationToken);
    }

    public Task<int> MpAsync(long seimasPersonId, CancellationToken cancellationToken) =>
        CountAsync(FollowKinds.Mp, FollowRules.MpKey(seimasPersonId), cancellationToken);

    public Task<int> OrganisationAsync(Guid organisationId, CancellationToken cancellationToken) =>
        CountAsync(FollowKinds.Organisation, FollowRules.IdKey(organisationId), cancellationToken);

    public Task<int> MemberAsync(string profileId, CancellationToken cancellationToken) =>
        CountAsync(FollowKinds.Member, profileId, cancellationToken);

    private async Task<int> CountAsync(string kind, string key, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Follows.AsNoTracking().CountAsync(f => f.Kind == kind && f.Key == key, ct);
    }
}

/// <summary>
/// <see cref="IMemberFollowEnd"/> (design 8.25.1): a member's profile switched off or deleted ends every follow of it, in the
/// caller's transaction; followers are not told why. Under the profile's follow lock (<see cref="MemberFollowLock"/>), which
/// following takes too, so a follow added at the same moment is either refused or ended here. Emails about the member still
/// waiting in the outbox go too (<see cref="OutboxWriter.ForgetAboutMemberAsync"/>, by the rows' <c>about_members</c>): a
/// <c>email.follow-member</c> message is deleted, and the member's lines are taken out of a gathered email (deleted when
/// nothing is left), so nothing about a switched-off or deleted profile is sent.
/// </summary>
internal sealed class MemberFollowEnd : IMemberFollowEnd
{
    public async Task<int> EndAsync(string profileId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (transaction is not NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("Ending follows needs a PostgreSQL transaction.", nameof(transaction));
        }

        await using (var locked = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, npgsql))
        {
            locked.Parameters.AddWithValue("key", MemberFollowLock.Key(profileId));
            await locked.ExecuteNonQueryAsync(cancellationToken);
        }

        int ended;
        await using (var command = new NpgsqlCommand("DELETE FROM notify.follow WHERE kind = @kind AND key = @key", connection, npgsql))
        {
            command.Parameters.AddWithValue("kind", FollowKinds.Member);
            command.Parameters.AddWithValue("key", profileId);
            ended = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await OutboxWriter.ForgetAboutMemberAsync(npgsql, profileId, cancellationToken);
        return ended;
    }
}

/// <summary>The advisory lock under which a member's follows are added and ended (design 8.25.1, 8.25.5).</summary>
internal static class MemberFollowLock
{
    public static string Key(string profileId) => "lt2.member-follows:" + profileId;
}