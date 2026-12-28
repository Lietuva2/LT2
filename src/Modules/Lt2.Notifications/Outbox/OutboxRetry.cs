using Npgsql;

namespace Lt2.Notifications.Outbox;

/// <summary>
/// Makes the messages that gave up due again (design 6.8, the worker's <c>jobs outbox-retry</c>): each starts again with no
/// attempts, at once, but never one that is no longer of use (an expired code); and the MP delivery it stands for goes back to waiting (<c>queued</c>, or <c>introduced</c> for an
/// introduction letter in place of a summary), so it is marked with what becomes of it.
/// </summary>
internal sealed class OutboxRetry(NpgsqlDataSource dataSource, TimeProvider clock) : IOutboxRetry
{
    private const string GaveUp = "failed_at IS NOT NULL AND (useful_until IS NULL OR useful_until > @now)";

    public async Task<int> CountFailedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT count(*) FROM notify.outbox WHERE {GaveUp}");
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        return (int)(long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            WITH retried AS (
                UPDATE notify.outbox SET failed_at = NULL, attempts = 0, due_at = @now, waiting_since = NULL, claimed_until = NULL
                WHERE {GaveUp}
                RETURNING kind, payload),
            waiting AS (
                UPDATE notify.digest_delivery d
                SET status = CASE WHEN r.kind = @letter AND run.kind <> @introductionRun THEN @introduced ELSE @queued END
                FROM retried r JOIN notify.digest_run run ON run.id = (r.payload->'delivery'->>'runId')::uuid
                WHERE d.run_id = run.id
                    AND d.mp_slug = r.payload->'delivery'->>'mpSlug'
                    AND d.recipient = r.payload->'delivery'->>'recipient'
                    AND d.office_user_id = coalesce((r.payload->'delivery'->>'officeUserId')::uuid, @none)
                    AND d.status = @failed)
            SELECT count(*) FROM retried
            """);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        command.Parameters.AddWithValue("letter", MpMail.MpMailKinds.Introduction);
        command.Parameters.AddWithValue("introductionRun", Digests.SendingRules.Introduction);
        command.Parameters.AddWithValue("introduced", Digests.DeliveryStatuses.Introduced);
        command.Parameters.AddWithValue("queued", Digests.DeliveryStatuses.Queued);
        command.Parameters.AddWithValue("failed", Digests.DeliveryStatuses.Failed);
        command.Parameters.AddWithValue("none", Guid.Empty);
        return (int)(long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
