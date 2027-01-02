using System.Data.Common;
using Lt2.SharedKernel;
using Npgsql;

namespace Lt2.Notifications.Follows;

/// <summary>
/// <see cref="ITagFollows"/> (design 8.11.9). Under both tags' follow locks, taken in one order, which following a tag takes too: a follow added at the
/// same moment is either moved here or finds the tag gone.
/// </summary>
internal sealed class TagFollows : ITagFollows
{
    public static string LockKey(string key) => "lt2.tag-follows:" + key;

    public async Task MovedAsync(string from, string? to, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (transaction is not NpgsqlTransaction { Connection: { } connection } npgsql)
        {
            throw new ArgumentException("Moving follows needs a PostgreSQL transaction.", nameof(transaction));
        }

        foreach (var key in new[] { from, to }.OfType<string>().Order(StringComparer.Ordinal))
        {
            await using var locked = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, npgsql);
            locked.Parameters.AddWithValue("key", LockKey(key));
            await locked.ExecuteNonQueryAsync(cancellationToken);
        }

        // Who follows both keeps the one they have.
        await using var moved = new NpgsqlCommand(
            """
            UPDATE notify.follow AS f SET key = @to
            WHERE f.kind = @kind AND f.key = @from AND @to IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM notify.follow AS o WHERE o.user_id = f.user_id AND o.kind = @kind AND o.key = @to);
            DELETE FROM notify.follow WHERE kind = @kind AND key = @from;
            """,
            connection,
            npgsql);
        moved.Parameters.AddWithValue("kind", FollowKinds.Tag);
        moved.Parameters.AddWithValue("from", from);
        moved.Parameters.Add(new NpgsqlParameter("to", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)to ?? DBNull.Value });
        await moved.ExecuteNonQueryAsync(cancellationToken);
    }
}
