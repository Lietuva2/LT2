using System.Text.Json;
using Lt2.Audit;
using Lt2.Identity;
using Lt2.IntegrationTests.Infrastructure;
using Lt2.Notifications;
using Lt2.Notifications.MpMail;
using Lt2.SharedKernel;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lt2.IntegrationTests;

/// <summary>
/// Design 8.19.3, 8.19.6: the three email streams in the outbox dispatcher. A stream at its daily ceiling, or whose sender the
/// mail server refused, waits while the other streams go on; a sender's limit is never a bad recipient.
/// </summary>
public sealed class EmailStreamDispatchTests(DatabaseFixture database)
{
    private static readonly string[] Ceilings = ["Email:CeilingCodesPerDay", "Email:CeilingNoticesPerDay", "Email:CeilingMpPerDay"];

    private Guid[]? _known;

    private Guid[] _knownSuppressions => _known ?? [];

    private async Task ResetAsync()
    {
        if (_known is null)
        {
            _known = await database.ScalarAsync<Guid[]>("SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM notify.suppression") ?? [];
        }

        await database.ExecuteAsync("DELETE FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions));
        await database.ExecuteAsync("DELETE FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'");
        await database.ExecuteAsync("DELETE FROM notify.stream_send");
        await database.ExecuteAsync("DELETE FROM notify.mailbox_refusal_run");
        await database.ExecuteAsync("DELETE FROM config.setting WHERE key LIKE 'Email:Ceiling%'");
    }

    /// <summary>
    /// The tests share one database and the dispatcher takes every due row, so what other tests left due is put a month ahead for
    /// the length of this test (and the ceiling counts only this test's mail).
    /// </summary>
    private async Task<Guid[]> ParkOthersAsync() =>
        await database.ScalarAsync<Guid[]>(
            "WITH moved AS (UPDATE notify.outbox SET due_at = due_at + interval '30 days' WHERE failed_at IS NULL AND due_at <= now() AND payload->>'to' NOT LIKE '%@streams.pavyzdys.test' RETURNING id) SELECT coalesce(array_agg(id), ARRAY[]::uuid[]) FROM moved")
        ?? [];

    private Task UnparkAsync(Guid[] ids) =>
        database.ExecuteAsync("UPDATE notify.outbox SET due_at = due_at - interval '30 days' WHERE id = ANY(@ids)", ("ids", ids));

    [Fact]
    public async Task A_notices_stream_at_its_ceiling_waits_while_codes_go_on_and_the_rest_goes_when_the_ceiling_is_lifted()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await SetCeilingAsync("Email:CeilingNoticesPerDay", 2);
            (await database.ScalarAsync<long>(
                "SELECT count(*) FROM audit.event WHERE action = 'setting.changed' AND target = 'Email:CeilingNoticesPerDay' AND actor_role = 'migrator'"))
                .ShouldBeGreaterThanOrEqualTo(1, "a change of a ceiling is audited like any setting");

            var transport = new RecordingTransport();
            var notices = Enumerable.Range(0, 4).Select(i => $"pranesimas{i}@streams.pavyzdys.test").ToList();
            var code = "kodas@streams.pavyzdys.test";
            await using (var provider = WorkerServices(transport))
            {
                foreach (var to in notices)
                {
                    await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to), DateTimeOffset.UtcNow.AddHours(-1));
                }

                await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(code, "246810", 10));
                await DrainAsync(provider);
            }

            transport.Sent.Count(m => m.Stream == "notices").ShouldBe(2, "the ceiling");
            transport.Sent.Single(m => m.To == code).Stream.ShouldBe("codes");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'pranesimas%@streams.pavyzdys.test'")).ShouldBe(2, "the rest waits");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'pranesimas%@streams.pavyzdys.test' AND attempts = 0 AND failed_at IS NULL")).ShouldBe(2, "not failed, not dropped, not counted as tried");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'notices'")).ShouldBe(2);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'codes'")).ShouldBe(1);

            // The ceiling lifted (a new worker, so a fresh read of the setting): the rest goes.
            await database.ExecuteAsync("DELETE FROM config.setting WHERE key LIKE 'Email:Ceiling%'");
            await using (var provider = WorkerServices(transport))
            {
                await DrainAsync(provider);
            }

            transport.Sent.Count(m => m.Stream == "notices").ShouldBe(4);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    [Fact]
    public async Task A_ceiling_counts_only_the_last_twenty_four_hours()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await SetCeilingAsync("Email:CeilingNoticesPerDay", 1);
            await database.ExecuteAsync(
                "INSERT INTO notify.stream_send (id, stream, sent_at) VALUES (gen_random_uuid(), 'notices', now() - interval '25 hours'), (gen_random_uuid(), 'notices', now() - interval '1 hour')");
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned("pranesimas@streams.pavyzdys.test"));
            await DrainAsync(provider);

            transport.Sent.ShouldBeEmpty("one went an hour ago, which is the ceiling; the one of 25 hours ago does not count");
            await database.ExecuteAsync("UPDATE notify.stream_send SET sent_at = now() - interval '26 hours'");
            await using var later = WorkerServices(transport);
            await DrainAsync(later);
            transport.Sent.ShouldHaveSingleItem().Stream.ShouldBe("notices");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    [Fact]
    public async Task A_quota_refusal_suppresses_nobody_pauses_that_stream_only_and_the_messages_go_later()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var a = "ruta@streams.pavyzdys.test";
            var b = "jonas@streams.pavyzdys.test";
            var code = "kodas@streams.pavyzdys.test";
            var transport = new RecordingTransport
            {
                // The provider's quota, answered at RCPT TO: not about the recipient's mailbox.
                Refuse = m => m.Stream == "mp"
                    ? new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.4.5 Daily sending limit exceeded")
                    : null,
            };
            await using (var provider = WorkerServices(transport))
            {
                foreach (var to in new[] { a, b })
                {
                    await EnqueueAsync(provider, MpMailKinds.Notice, new MpMailNoticeEmail(to, MpMailNotices.NewLink, "Laima Uosytė", null, "/suvestines/nustatymai/x", null));
                }

                await DrainAsync(provider);
                (await database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions))).ShouldBe(0, "a sender's limit is not a bad recipient");
                (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test' AND attempts = 0 AND failed_at IS NULL")).ShouldBe(2);
                var tried = transport.Tried;
                tried.ShouldBe(1, "the stream stopped at the first refusal; the second message was not even tried");

                // The stream is paused: even once the quota is lifted this worker leaves it alone, and codes still go.
                transport.Refuse = null;
                await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(code, "246810", 10));
                await DrainAsync(provider);
                transport.Sent.Select(m => m.To).ShouldBe([code]);
            }

            // A worker that starts again (or an hour later) tries the stream again, and both go.
            await using (var provider = WorkerServices(transport))
            {
                await DrainAsync(provider);
            }

            transport.Sent.Where(m => m.Stream == "mp").Select(m => m.To).ShouldBe([a, b], ignoreOrder: true);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions))).ShouldBe(0);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 8.19.6: a mail server that cannot be reached (a refused connection, TLS, a timeout) says nothing about the message.
    /// However long it lasts, no message counts an attempt or gives up; that stream pauses for a few minutes while the others go on.
    /// </summary>
    [Fact]
    public async Task A_mail_server_that_cannot_be_reached_fails_no_message_and_pauses_that_stream_only()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var a = "pranesimas1@streams.pavyzdys.test";
            var b = "pranesimas2@streams.pavyzdys.test";
            var code = "kodas@streams.pavyzdys.test";
            var transport = new RecordingTransport
            {
                Refuse = m => m.Stream == "notices" ? new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused) : null,
            };
            await using (var provider = WorkerServices(transport))
            {
                await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(a));
                await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(b));
                await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(code, "135790", 10));
                await DrainAsync(provider);

                transport.Tried.ShouldBe(2, "the code, and one notice: the stream paused at the first failure");
                transport.Sent.Select(m => m.To).ShouldBe([code]);
                (await database.ScalarAsync<long>(
                    "SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'pranesimas%@streams.pavyzdys.test' AND attempts = 0 AND failed_at IS NULL AND last_error IS NULL AND claimed_until IS NULL"))
                    .ShouldBe(2, "not failed, not counted as tried, given back");

                // Draining again while it is paused tries nothing.
                await DrainAsync(provider);
                transport.Tried.ShouldBe(2);
            }

            // When the server is back (a worker that starts again, or after the pause), both go.
            transport.Refuse = null;
            await using (var provider = WorkerServices(transport))
            {
                await DrainAsync(provider);
            }

            transport.Sent.Where(m => m.Stream == "notices").Select(m => m.To).ShouldBe([a, b], ignoreOrder: true);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    [Fact]
    public async Task A_refusal_of_the_mailbox_still_suppresses_an_mp_address()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var to = "ruta@streams.pavyzdys.test";
            var transport = new RecordingTransport
            {
                Refuse = m => new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.1.1 User unknown"),
            };
            await using var provider = WorkerServices(transport);
            await EnqueueAsync(provider, MpMailKinds.Notice, new MpMailNoticeEmail(to, MpMailNotices.NewLink, "Laima Uosytė", null, "/suvestines/nustatymai/x", null));
            await DrainAsync(provider);

            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions))).ShouldBe(1);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: a member's address that does not exist ends its email at once, not as one that gave up, so a handful of them raise
    /// no alert (9.4). The fifth in a row with no send between looks like our own fault: it is retried as any failed attempt.
    /// </summary>
    [Fact]
    public async Task A_members_address_refused_for_good_ends_its_email_and_the_fifth_in_a_row_is_retried()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        const string Mine = "payload->>'to' LIKE 'nera%@streams.pavyzdys.test'";
        try
        {
            var transport = new RecordingTransport
            {
                Refuse = m => m.To.StartsWith("nera", StringComparison.Ordinal)
                    ? new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.1.1 User unknown")
                    : null,
            };
            await using var provider = WorkerServices(transport);
            async Task DispatchAsync(string to)
            {
                await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to));
                await DrainAsync(provider);
            }

            for (var i = 1; i <= 4; i++)
            {
                await DispatchAsync($"nera{i}@streams.pavyzdys.test");
            }

            transport.Tried.ShouldBe(4, "none is tried again");
            (await database.ScalarAsync<long>($"SELECT count(*) FROM notify.outbox WHERE {Mine}")).ShouldBe(0);
            await DispatchAsync("yra@streams.pavyzdys.test");
            for (var i = 5; i <= 9; i++)
            {
                await DispatchAsync($"nera{i}@streams.pavyzdys.test");
            }

            (await database.ScalarAsync<string>($"SELECT string_agg(concat_ws('|', payload->>'to', attempts, (failed_at IS NULL)::text), ',') FROM notify.outbox WHERE {Mine}"))
                .ShouldBe("nera9@streams.pavyzdys.test|1|true", "the send in between ended the first run");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions))).ShouldBe(0, "a member's address is not suppressed");
            await DispatchAsync("yra2@streams.pavyzdys.test");
            transport.Sent.Count.ShouldBe(2, "the stream does not pause");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 8.19.6 (owner, 2026-12-14): five mailbox refusals in a row on the MP stream are more likely our fault than five dead
    /// mailboxes. The first four suppress their addresses; the fifth suppresses nobody, is retried as a failed attempt and pauses
    /// the stream; so does every later one until a send succeeds, which ends the run, across batches and workers.
    /// </summary>
    [Fact]
    public async Task Five_mailbox_refusals_in_a_row_pause_the_mp_stream_and_suppress_nobody_until_a_send_succeeds()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        const string Mine = "payload->>'to' LIKE 'eile%@streams.pavyzdys.test'";
        Task<long> SuppressedAsync() => database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions));
        Task<int> RunAsync() => database.ScalarAsync<int>("SELECT coalesce(max(refusals), 0) FROM notify.mailbox_refusal_run WHERE stream = 'mp'");
        try
        {
            var transport = new RecordingTransport
            {
                Refuse = m => new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.1.1 User unknown"),
            };
            Task EnqueueNoticeAsync(IServiceProvider provider, string to) =>
                EnqueueAsync(provider, MpMailKinds.Notice, new MpMailNoticeEmail(to, MpMailNotices.NewLink, "Laima Uosytė", null, "/suvestines/nustatymai/x", null));

            await using (var provider = WorkerServices(transport))
            {
                for (var i = 1; i <= 6; i++)
                {
                    await EnqueueNoticeAsync(provider, $"eile{i}@streams.pavyzdys.test");
                }

                await DrainAsync(provider);
                transport.Tried.ShouldBe(5, "the stream paused at the fifth refusal; the sixth was not tried");
                (await SuppressedAsync()).ShouldBe(4, "the first four are suppressed as dead mailboxes");
                (await RunAsync()).ShouldBe(5);
                (await database.ScalarAsync<long>($"SELECT count(*) FROM notify.outbox WHERE {Mine} AND attempts = 1 AND failed_at IS NULL AND due_at > now()"))
                    .ShouldBe(1, "the fifth is retried later as a failed attempt");
                (await database.ScalarAsync<long>($"SELECT count(*) FROM notify.outbox WHERE {Mine} AND attempts = 0")).ShouldBe(1);
            }

            // A worker that starts again (or an hour later) tries again: a sixth refusal in a row suppresses nobody and pauses again.
            await using (var provider = WorkerServices(transport))
            {
                await DrainAsync(provider);
            }

            transport.Tried.ShouldBe(6);
            (await SuppressedAsync()).ShouldBe(4);
            (await RunAsync()).ShouldBe(6);

            // A send that goes ends the run; both waiting messages go, and the next refusal suppresses its address again.
            transport.Refuse = null;
            await database.ExecuteAsync($"UPDATE notify.outbox SET due_at = now() WHERE {Mine}");
            await using (var provider = WorkerServices(transport))
            {
                await DrainAsync(provider);
                transport.Sent.Select(m => m.To).Count().ShouldBe(2);
                (await RunAsync()).ShouldBe(0);
                (await SuppressedAsync()).ShouldBe(4);

                transport.Refuse = m => new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.1.1 User unknown");
                await EnqueueNoticeAsync(provider, "eile7@streams.pavyzdys.test");
                await DrainAsync(provider);
            }

            (await SuppressedAsync()).ShouldBe(5);
            (await RunAsync()).ShouldBe(1);
            (await database.ScalarAsync<long>($"SELECT count(*) FROM notify.outbox WHERE {Mine}")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: each sent message is finished in its own transaction. A database error while finishing one (here a trigger that
    /// refuses to delete its row) leaves that one claimed and sends none of the others again; it comes due when its claim runs out.
    /// </summary>
    [Fact]
    public async Task A_failure_while_finishing_one_message_sends_none_of_the_others_again()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        var stuck = "uzstriges@streams.pavyzdys.test";
        try
        {
            await database.ExecuteAsync(
                $"""
                CREATE FUNCTION notify.test_refuse_outbox_delete() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.payload->>'to' = '{stuck}' THEN RAISE EXCEPTION 'refused by the test'; END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER test_refuse_outbox_delete BEFORE DELETE ON notify.outbox FOR EACH ROW EXECUTE FUNCTION notify.test_refuse_outbox_delete();
                """);
            var transport = new RecordingTransport();
            var others = new[] { "pirmas@streams.pavyzdys.test", "antras@streams.pavyzdys.test", "trecias@streams.pavyzdys.test" };
            await using var provider = WorkerServices(transport);
            await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(others[0], "246810", 10), DateTimeOffset.UtcNow.AddMinutes(-3));
            await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(stuck, "246811", 10), DateTimeOffset.UtcNow.AddMinutes(-2));
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(others[1]), DateTimeOffset.UtcNow.AddMinutes(-1));
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(others[2]));
            await DrainAsync(provider);
            await DrainAsync(provider);

            transport.Sent.Select(m => m.To).ShouldBe([.. others, stuck], ignoreOrder: true, "each once: the failed finish rolled back nobody else's");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(1);
            (await database.ScalarAsync<bool>("SELECT claimed_until > now() AND attempts = 0 FROM notify.outbox WHERE payload->>'to' = @to", ("to", stuck)))
                .ShouldBeTrue("the unfinished one keeps its claim and is not counted as a failed attempt");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send")).ShouldBe(3, "the three finished sends are counted");

            // The claim runs out: the one message goes again (at least once), the others do not.
            await database.ExecuteAsync("DROP TRIGGER test_refuse_outbox_delete ON notify.outbox; DROP FUNCTION notify.test_refuse_outbox_delete()");
            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = now() - interval '1 second' WHERE payload->>'to' = @to", ("to", stuck));
            await DrainAsync(provider);
            transport.Sent.Count(m => m.To == stuck).ShouldBe(2);
            transport.Sent.Count.ShouldBe(5);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await database.ExecuteAsync("DROP TRIGGER IF EXISTS test_refuse_outbox_delete ON notify.outbox; DROP FUNCTION IF EXISTS notify.test_refuse_outbox_delete()");
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: a worker that claimed a batch and stopped before sending it (simulated by a claim with no send) holds its rows only
    /// until the claim runs out; meanwhile no other worker sends them, and after it they go, each once.
    /// </summary>
    [Fact]
    public async Task Messages_claimed_by_a_worker_that_stopped_come_due_again_when_the_claim_runs_out()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        var claimedIds = Array.Empty<Guid>();
        try
        {
            var transport = new RecordingTransport();
            var addresses = new[] { "pirmas@streams.pavyzdys.test", "antras@streams.pavyzdys.test" };
            await using var stopped = WorkerServices(transport);
            foreach (var to in addresses)
            {
                await EnqueueAsync(stopped, MessageKinds.SignInCodeEmail, new SignInCodeEmail(to, "246810", 10));
            }

            var claim = await ((Lt2.Notifications.Outbox.OutboxDispatcher)stopped.GetRequiredService<INotificationsDispatcher>()).ClaimAsync(CancellationToken.None);
            claimedIds = [.. claim.Rows.Select(r => r.Id)];
            claim.Rows.Count.ShouldBe(2);
            (claim.Lease - DateTimeOffset.UtcNow).ShouldBeGreaterThan(TimeSpan.FromMinutes(14));

            await using var other = WorkerServices(transport);
            await DrainAsync(other);
            transport.Sent.ShouldBeEmpty("claimed rows are due to nobody else while the claim lasts");

            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = now() - interval '1 second' WHERE id = ANY(@ids)", ("ids", claimedIds));
            await DrainAsync(other);
            transport.Sent.Select(m => m.To).ShouldBe(addresses, ignoreOrder: true);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE id = ANY(@ids)", ("ids", claimedIds))).ShouldBe(0);
        }
        finally
        {
            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = NULL WHERE id = ANY(@ids)", ("ids", claimedIds));
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 8.19.3: a claim takes its share of the ceiling, so a second worker cannot spend it while the first is still sending;
    /// a claim that ran out gives its share back.
    /// </summary>
    [Fact]
    public async Task Rows_claimed_and_not_yet_sent_count_against_the_ceiling()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        var claimedIds = Array.Empty<Guid>();
        try
        {
            await SetCeilingAsync("Email:CeilingNoticesPerDay", 2);
            var transport = new RecordingTransport();
            await using var first = WorkerServices(transport);
            for (var i = 0; i < 3; i++)
            {
                await EnqueueAsync(first, MessageKinds.FollowPlannedEmail, Planned($"pranesimas{i}@streams.pavyzdys.test"));
            }

            var claim = await ((Lt2.Notifications.Outbox.OutboxDispatcher)first.GetRequiredService<INotificationsDispatcher>()).ClaimAsync(CancellationToken.None);
            claimedIds = [.. claim.Rows.Select(r => r.Id)];
            claim.Rows.Count.ShouldBe(2, "the ceiling");

            await using var second = WorkerServices(transport);
            await DrainAsync(second);
            transport.Sent.ShouldBeEmpty("the two claimed take what the ceiling has left; the third waits");

            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = now() - interval '1 second' WHERE id = ANY(@ids)", ("ids", claimedIds));
            await DrainAsync(second);
            transport.Sent.Count.ShouldBe(2, "the ceiling holds over the two workers");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'pranesimas%@streams.pavyzdys.test' AND claimed_until IS NULL AND attempts = 0")).ShouldBe(1);
        }
        finally
        {
            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = NULL WHERE id = ANY(@ids)", ("ids", claimedIds));
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: no row is locked while its email is being sent, so deleting an account forgets its unsent mail at once, even a
    /// message being sent at that moment; the send's finish then finds nothing to delete and still counts the send.
    /// </summary>
    [Fact]
    public async Task An_account_forgotten_while_its_email_is_being_sent_neither_waits_nor_breaks_the_send()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var to = "pamirstas@streams.pavyzdys.test";
            var forgotten = -1;
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            transport.During = async _ =>
            {
                await using var connection = await provider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
                await using var transaction = await connection.BeginTransactionAsync();
                forgotten = await provider.GetRequiredService<IOutbox>().ForgetAsync([to], transaction).WaitAsync(TimeSpan.FromSeconds(30));
                await transaction.CommitAsync();
            };
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to));
            await DrainAsync(provider);

            forgotten.ShouldBe(1, "the row was not locked by the send");
            transport.Sent.ShouldHaveSingleItem().To.ShouldBe(to);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' = @to", ("to", to))).ShouldBe(0);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'notices'")).ShouldBe(1, "the finish went through");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: the dispatcher keeps one SMTP connection from batch to batch while messages are due (here three batches of at
    /// most 20) and closes it when nothing is left.
    /// </summary>
    [Fact]
    public async Task One_smtp_connection_carries_many_batches_and_is_closed_when_the_outbox_is_empty()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await using var server = new FakeSmtpServer();
            var notices = Enumerable.Range(0, 45).Select(i => $"daug{i}@streams.pavyzdys.test").ToList();
            await using (var provider = WorkerServices(server))
            {
                foreach (var to in notices)
                {
                    await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to), DateTimeOffset.UtcNow.AddHours(-1));
                }

                await DrainAsync(provider);
                server.Recipients.Order(StringComparer.Ordinal).ShouldBe(notices.Order(StringComparer.Ordinal));
                server.Opened.ShouldBe(1, "one connection for every batch");
                await WaitForAsync(() => server.Closed == 1);
                server.Closed.ShouldBe(1, "closed once the outbox had nothing due");
            }

            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// A server that drops a kept connection (an idle timeout, a cap on messages per connection) costs no attempt: the transport
    /// connects again once and the message goes, each message exactly once.
    /// </summary>
    [Fact]
    public async Task A_dropped_smtp_connection_is_made_again_and_no_message_fails_or_goes_twice()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await using var server = new FakeSmtpServer { DropAfter = 5 };
            var notices = Enumerable.Range(0, 12).Select(i => $"nutrukes{i}@streams.pavyzdys.test").ToList();
            await using (var provider = WorkerServices(server))
            {
                foreach (var to in notices)
                {
                    await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to), DateTimeOffset.UtcNow.AddHours(-1));
                }

                await DrainAsync(provider);
            }

            server.Recipients.Order(StringComparer.Ordinal).ShouldBe(notices.Order(StringComparer.Ordinal), "each once");
            server.Opened.ShouldBe(2, "the dropped connection, then one more");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0, "none failed");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'notices'")).ShouldBe(12);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 6.8: a sign-in code that comes due while a batch of notices is going out goes next, before the rest of the batch.</summary>
    [Fact]
    public async Task A_code_that_comes_due_during_a_notices_batch_goes_before_the_rest_of_it()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var code = "kodas-viduryje@streams.pavyzdys.test";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            for (var i = 0; i < 5; i++)
            {
                await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned($"partija{i}@streams.pavyzdys.test"), DateTimeOffset.UtcNow.AddHours(-1));
            }

            var queued = 0;
            transport.During = async message =>
            {
                if (message.Stream == "notices" && Interlocked.Exchange(ref queued, 1) == 0)
                {
                    await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(code, "135790", 10));
                }
            };

            var dispatcher = provider.GetRequiredService<INotificationsDispatcher>();
            (await dispatcher.DispatchDueAsync(CancellationToken.None)).ShouldBe(1, "the batch stops after the notice being sent");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'partija%@streams.pavyzdys.test' AND claimed_until IS NULL AND attempts = 0"))
                .ShouldBe(4, "the rest of the batch went back untried");
            await DrainAsync(provider);

            var sent = transport.Sent;
            sent.Count.ShouldBe(6);
            sent[0].Stream.ShouldBe("notices");
            sent[1].To.ShouldBe(code);
            sent.Skip(2).ShouldAllBe(m => m.Stream == "notices");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 6.8: four emails of a batch go at once, each on a connection of its own, kept over the batches; each goes once.</summary>
    [Fact]
    public async Task Several_emails_go_at_once_each_exactly_once_over_as_many_connections()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var notices = Enumerable.Range(0, 45).Select(i => $"kartu{i}@streams.pavyzdys.test").ToList();
            var underway = 0;
            var most = 0;
            var transport = new RecordingTransport
            {
                During = async _ =>
                {
                    InterlockedMax(ref most, Interlocked.Increment(ref underway));
                    await Task.Delay(20);
                    Interlocked.Decrement(ref underway);
                },
            };
            await using (var provider = WorkerServices(transport, senders: 4))
            {
                await EnqueueNoticesAsync(provider, notices);
                await DrainAsync(provider);
            }

            transport.Sent.Select(m => m.To).Order(StringComparer.Ordinal).ShouldBe(notices.Order(StringComparer.Ordinal), "each once");
            most.ShouldBe(4);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'notices'")).ShouldBe(45);

            await using var server = new FakeSmtpServer();
            await using (var provider = WorkerServices(server, senders: 4))
            {
                await EnqueueNoticesAsync(provider, notices);
                await DrainAsync(provider);
                server.Recipients.Order(StringComparer.Ordinal).ShouldBe(notices.Order(StringComparer.Ordinal), "each once");
                server.Opened.ShouldBeInRange(1, 4, "one connection a sender for every batch");
                await WaitForAsync(() => server.Closed == server.Opened);
                server.Closed.ShouldBe(server.Opened, "closed once the outbox had nothing due");
            }

            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 6.8: with several going at once a code still waits only for the emails being sent, never for the rest of the batch.</summary>
    [Fact]
    public async Task A_code_that_comes_due_while_several_go_at_once_waits_only_for_those()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var code = "kodas-kartu@streams.pavyzdys.test";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport, senders: 4);
            await EnqueueNoticesAsync(provider, [.. Enumerable.Range(0, 20).Select(i => $"partija{i}@streams.pavyzdys.test")]);

            var queued = new TaskCompletionSource();
            var first = 0;
            transport.During = async message =>
            {
                if (message.Stream == "notices" && Interlocked.Exchange(ref first, 1) == 0)
                {
                    await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail(code, "135790", 10));
                    queued.SetResult();
                }

                await queued.Task;
            };

            var dispatcher = provider.GetRequiredService<INotificationsDispatcher>();
            var handled = await dispatcher.DispatchDueAsync(CancellationToken.None);
            handled.ShouldBeInRange(1, 4, "only the emails being sent");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'partija%@streams.pavyzdys.test' AND claimed_until IS NULL AND attempts = 0"))
                .ShouldBe(20 - handled, "the rest of the batch went back untried");
            var before = transport.Sent.Count;
            transport.During = null;
            await using (var alone = WorkerServices(transport))
            {
                await DrainAsync(alone);
            }

            transport.Sent[before].To.ShouldBe(code);
            transport.Sent.Count.ShouldBe(21);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 8.19.6: the run of mailbox refusals is counted in the database, so several at once suppress no more than four.</summary>
    [Fact]
    public async Task Mailbox_refusals_of_emails_sent_at_once_suppress_no_more_than_four()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var transport = new RecordingTransport
            {
                Refuse = m => new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, (SmtpStatusCode)550, new MimeKit.MailboxAddress("", m.To), "550 5.1.1 User unknown"),
            };
            await using var provider = WorkerServices(transport, senders: 4);
            for (var i = 0; i < 12; i++)
            {
                await EnqueueAsync(
                    provider, MpMailKinds.Notice, new MpMailNoticeEmail($"atmestas{i}@streams.pavyzdys.test", MpMailNotices.NewLink, "Laima Uosytė", null, "/suvestines/nustatymai/x", null));
            }

            await DrainAsync(provider);

            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.suppression WHERE id <> ALL(@known)", ("known", _knownSuppressions))).ShouldBe(4);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'atmestas%@streams.pavyzdys.test' AND failed_at IS NULL AND claimed_until IS NULL"))
                .ShouldBe(8, "the rest wait for the stream");
            transport.Tried.ShouldBeInRange(5, 8, "the fifth refusal paused the stream; at most three more were being sent then");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: a code replaced while its batch is going out, before it was started, is not sent; the new one goes, and so does
    /// another browser's code to the same address.
    /// </summary>
    [Fact]
    public async Task A_code_replaced_after_its_batch_was_claimed_is_not_sent()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            const string to = "pakeistas@streams.pavyzdys.test";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            await EnqueueCodeAsync(provider, "kitas@streams.pavyzdys.test", "111111", "kitas", DateTimeOffset.UtcNow.AddMinutes(-3));
            await EnqueueCodeAsync(provider, to, "222222", "narsykle", DateTimeOffset.UtcNow.AddMinutes(-2));
            await EnqueueCodeAsync(provider, to, "333333", "zinoma-narsykle", DateTimeOffset.UtcNow.AddMinutes(-1));
            var replaced = 0;
            transport.During = async _ =>
            {
                if (Interlocked.Exchange(ref replaced, 1) == 0)
                {
                    await EnqueueCodeAsync(provider, to, "444444", "narsykle");
                }
            };

            await DrainAsync(provider);

            CodesOf(transport).ShouldBe(["111111", "333333", "444444"]);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.stream_send WHERE stream = 'codes'")).ShouldBe(3, "the replaced one is not counted as sent");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8, 8.33.8: what is taken out of the outbox, or moved to a changed address, while the batch that claimed it is going out
    /// is taken out or moved in what is sent too.
    /// </summary>
    [Fact]
    public async Task What_leaves_the_outbox_or_moves_while_its_batch_is_going_out_is_not_sent_as_it_was()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            const string first = "pirmas@streams.pavyzdys.test", alone = "vienas@streams.pavyzdys.test", gathered = "kartu@streams.pavyzdys.test";
            const string old = "senas@streams.pavyzdys.test", next = "naujas@streams.pavyzdys.test";
            static ProposalNewsEmail News(string to) =>
                new(to, "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "Mažesnis tarifas šeimos verslui", false, [new ProposalNewsLine("withdrawn")], false, "/seimas/XVP-0412#pasiulymai", "/paskyra");
            static GatheredNotice Part<T>(string kind, T payload) => new(kind, JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web));
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(first), DateTimeOffset.UtcNow.AddMinutes(-9));
            await EnqueueAsync(provider, MessageKinds.ProposalNewsEmail, News(alone), DateTimeOffset.UtcNow.AddMinutes(-8));
            await EnqueueAsync(
                provider, MessageKinds.GatheredNoticesEmail,
                new GatheredNoticesEmail(gathered, "immediate", [Part(MessageKinds.FollowPlannedEmail, Planned(gathered)), Part(MessageKinds.ProposalNewsEmail, News(gathered))], "/paskyra"),
                DateTimeOffset.UtcNow.AddMinutes(-7));
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(old), DateTimeOffset.UtcNow.AddMinutes(-6));
            var changed = 0;
            transport.During = async _ =>
            {
                if (Interlocked.Exchange(ref changed, 1) == 0)
                {
                    await using var connection = await provider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
                    await using var transaction = await connection.BeginTransactionAsync();
                    var outbox = provider.GetRequiredService<IOutbox>();
                    await outbox.ForgetKindAsync(Guid.NewGuid(), alone, MessageKinds.ProposalNewsEmail, transaction);
                    await outbox.ForgetKindAsync(Guid.NewGuid(), gathered, MessageKinds.ProposalNewsEmail, transaction);
                    await outbox.MoveNoticesAsync(old, next, transaction);
                    await transaction.CommitAsync();
                }
            };

            await DrainAsync(provider);

            transport.Sent.Select(m => m.To).ShouldBe([first, gathered, next]);
            transport.Sent[1].TextBody.ShouldContain("XVP-0412");
            transport.Sent[1].TextBody.ShouldNotContain("Mažesnis tarifas");
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE recipient LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 9.4: a code between two tries keeps the moment it was first due, which the alert on codes counts from.</summary>
    [Fact]
    public async Task A_code_that_fails_keeps_since_when_it_waits_through_its_retries()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            var transport = new RecordingTransport { Refuse = _ => new InvalidOperationException("Refused for now.") };
            await using var provider = WorkerServices(transport);
            var due = DateTimeOffset.UtcNow.AddMinutes(-1);
            await EnqueueCodeAsync(provider, "laukia@streams.pavyzdys.test", "111111", "laukia", due);
            Task<string?> StateAsync() => database.ScalarAsync<string>(
                "SELECT concat_ws('|', attempts, waiting_since = created_at, due_at > now()) FROM notify.outbox WHERE recipient = 'laukia@streams.pavyzdys.test'");
            await DrainAsync(provider);
            (await StateAsync()).ShouldBe("1|t|t");
            await database.ExecuteAsync("UPDATE notify.outbox SET due_at = now() WHERE recipient = 'laukia@streams.pavyzdys.test'");
            await DrainAsync(provider);
            (await StateAsync()).ShouldBe("2|t|t");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: a code whose time is over before it could go (the mail service was down) is given up, not sent, and forgotten a
    /// day later; one still good goes, and one that runs out while its batch is going out does not.
    /// </summary>
    [Fact]
    public async Task A_code_past_its_time_is_given_up_and_never_sent()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            const string expired = "SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test' AND failed_at IS NOT NULL";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            await EnqueueCodeAsync(provider, "senas@streams.pavyzdys.test", "111111", "senas", DateTimeOffset.UtcNow.AddMinutes(-11), usefulFor: TimeSpan.FromMinutes(-1));
            await EnqueueCodeAsync(provider, "geras@streams.pavyzdys.test", "222222", "geras", DateTimeOffset.UtcNow.AddMinutes(-2), usefulFor: TimeSpan.FromMinutes(8));
            await EnqueueCodeAsync(provider, "bebaigiantis@streams.pavyzdys.test", "333333", "bebaigiantis", DateTimeOffset.UtcNow.AddMinutes(-1), usefulFor: TimeSpan.FromMinutes(8));
            transport.During = _ => database.ExecuteAsync("UPDATE notify.outbox SET useful_until = now() - interval '1 second' WHERE payload->>'code' = '333333'");

            await DrainAsync(provider);

            CodesOf(transport).ShouldBe(["222222"]);
            (await database.ScalarAsync<long>(expired)).ShouldBe(1, "the one that ran out in the batch stays claimed until the claim is over");
            await database.ExecuteAsync("UPDATE notify.outbox SET claimed_until = now() - interval '1 second' WHERE payload->>'code' = '333333'");
            await DrainAsync(provider);
            CodesOf(transport).ShouldBe(["222222"]);
            (await database.ScalarAsync<long>(expired)).ShouldBe(2, "given up, not waiting");
            (await database.ScalarAsync<string>("SELECT last_error FROM notify.outbox WHERE payload->>'code' = '111111'")).ShouldBe("Expired");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 6.8: codes are replaced by what they are for, never by their digits, which two of them may share.</summary>
    [Fact]
    public async Task Two_codes_with_the_same_digits_are_two_emails_and_replacing_one_leaves_the_other()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            const string to = "vienodi@streams.pavyzdys.test";
            const string waiting = "SELECT count(*) FROM notify.outbox WHERE payload->>'to' = 'vienodi@streams.pavyzdys.test'";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport);
            await EnqueueCodeAsync(provider, to, "111111", "narsykle", DateTimeOffset.UtcNow.AddMinutes(-3));
            await EnqueueCodeAsync(provider, to, "111111", "zinoma-narsykle", DateTimeOffset.UtcNow.AddMinutes(-2));
            (await database.ScalarAsync<long>(waiting)).ShouldBe(2);

            await EnqueueCodeAsync(provider, to, "222222", "narsykle", DateTimeOffset.UtcNow.AddMinutes(-1));
            (await database.ScalarAsync<long>(waiting)).ShouldBe(2, "the new one took the place of its own earlier one");

            await DrainAsync(provider);

            CodesOf(transport).ShouldBe(["111111", "222222"], ignoreOrder: true);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 6.8: a code already being sent when it is replaced (a slow connection) arrives before the new one, never after it, and
    /// another member's code does not wait for it.
    /// </summary>
    [Fact]
    public async Task A_code_replaced_while_it_is_being_sent_arrives_before_the_new_one()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            const string to = "letas@streams.pavyzdys.test";
            const string other = "kitas@streams.pavyzdys.test";
            var transport = new RecordingTransport();
            await using var provider = WorkerServices(transport, senders: 4);
            await EnqueueCodeAsync(provider, to, "111111", "narsykle", DateTimeOffset.UtcNow.AddMinutes(-2));
            await EnqueueCodeAsync(provider, other, "222222", "kitas", DateTimeOffset.UtcNow.AddMinutes(-1));
            var held = new TaskCompletionSource();
            var started = new TaskCompletionSource();
            transport.During = async message =>
            {
                if (message.TextBody.Contains("111111", StringComparison.Ordinal))
                {
                    started.SetResult();
                    await held.Task;
                }
            };

            var draining = DrainAsync(provider);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await EnqueueCodeAsync(provider, to, "333333", "narsykle");
            await WaitForAsync(() => transport.Sent.Count > 0);
            CodesOf(transport).ShouldBe(["222222"], "the other member's code goes on");
            held.SetResult();
            await draining;

            CodesOf(transport).ShouldBe(["222222", "111111", "333333"]);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE '%@streams.pavyzdys.test'")).ShouldBe(0);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>
    /// Design 8.19.3, 9.6: streams that use one account share each sender's connection to it, each with its own sender address, so
    /// a provider that allows as many connections as there are senders refuses none.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 3)]
    public async Task Streams_on_one_account_never_open_more_connections_than_there_are_senders(int senders, int each)
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await using var server = new FakeSmtpServer { MaxSessions = senders };
            await using (var provider = WorkerServices(null, server, senders, batch: senders))
            {
                for (var i = 0; i < each * senders; i++)
                {
                    await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail($"kodas{i}@streams.pavyzdys.test", "246810", 10), DateTimeOffset.UtcNow.AddHours(-3));
                    await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned($"pranesimas{i}@streams.pavyzdys.test"), DateTimeOffset.UtcNow.AddHours(-2));
                    await EnqueueAsync(
                        provider, MpMailKinds.Notice, new MpMailNoticeEmail($"narys{i}@streams.pavyzdys.test", MpMailNotices.NewLink, "Laima Uosytė", null, "/suvestines/nustatymai/x", null),
                        DateTimeOffset.UtcNow.AddHours(-1));
                }

                await DrainAsync(provider);
            }

            server.Refused.ShouldBe(0, "no connection beyond the account's limit");
            server.MostOpen.ShouldBeInRange(1, senders);
            server.Envelopes.Count.ShouldBe(3 * each * senders, "every message went");
            server.Envelopes.Where(e => e.To.StartsWith("kodas", StringComparison.Ordinal)).ShouldAllBe(e => e.From == "prisijungimas@lt2.localhost");
            server.Envelopes.Where(e => e.To.StartsWith("pranesimas", StringComparison.Ordinal)).ShouldAllBe(e => e.From == "pranesimai@lt2.localhost");
            server.Envelopes.Where(e => e.To.StartsWith("narys", StringComparison.Ordinal)).ShouldAllBe(e => e.From == "suvestines@lt2.localhost");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    /// <summary>Design 8.19.3: a stream with an account of its own keeps a connection of its own.</summary>
    [Fact]
    public async Task A_stream_with_its_own_account_goes_over_its_own_connection()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            await using var common = new FakeSmtpServer { MaxSessions = 1 };
            await using var own = new FakeSmtpServer { MaxSessions = 1 };
            await using (var provider = WorkerServices(null, common, 1, noticesServer: own))
            {
                await EnqueueAsync(provider, MessageKinds.SignInCodeEmail, new SignInCodeEmail("kodas@streams.pavyzdys.test", "246810", 10));
                await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned("pranesimas@streams.pavyzdys.test"));
                await DrainAsync(provider);
            }

            common.Recipients.ShouldBe(["kodas@streams.pavyzdys.test"]);
            own.Recipients.ShouldBe(["pranesimas@streams.pavyzdys.test"]);
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    private static List<string> CodesOf(RecordingTransport transport) =>
        [.. transport.Sent.Select(m => new[] { "111111", "222222", "333333", "444444" }.Single(c => m.TextBody.Contains(c, StringComparison.Ordinal)))];

    /// <summary>A code as its issuer writes it: the unsent email of the one it replaces is taken back in the same transaction.</summary>
    private static async Task EnqueueCodeAsync(IServiceProvider provider, string to, string code, string replaceKey, DateTimeOffset? due = null, TimeSpan? usefulFor = null)
    {
        await using var connection = await provider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var outbox = provider.GetRequiredService<IOutbox>();
        await outbox.WithdrawAsync("test:" + replaceKey, transaction);
        await outbox.EnqueueAsync(
            OutboxMessage.Create(MessageKinds.SignInCodeEmail, new SignInCodeEmail(to, code, 10), due) with
            {
                ReplaceKey = "test:" + replaceKey,
                UsefulUntil = usefulFor is { } time ? DateTimeOffset.UtcNow + time : null,
            },
            transaction);
        await transaction.CommitAsync();
    }

    /// <summary>Design 6.8: when the worker stops mid-batch the rows not yet started go back at once; those being sent keep their claim.</summary>
    [Fact]
    public async Task A_worker_that_stops_mid_batch_gives_back_every_email_it_had_not_started()
    {
        await ResetAsync();
        var parked = await ParkOthersAsync();
        try
        {
            using var stopping = new CancellationTokenSource();
            var underway = 0;
            var transport = new RecordingTransport
            {
                During = async _ =>
                {
                    if (Interlocked.Increment(ref underway) == 4)
                    {
                        await stopping.CancelAsync();
                    }

                    await Task.Delay(Timeout.Infinite, stopping.Token);
                },
            };
            await using var provider = WorkerServices(transport, senders: 4);
            await EnqueueNoticesAsync(provider, [.. Enumerable.Range(0, 20).Select(i => $"stabdoma{i}@streams.pavyzdys.test")]);

            await Should.ThrowAsync<OperationCanceledException>(() => provider.GetRequiredService<INotificationsDispatcher>().DispatchDueAsync(stopping.Token));

            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'stabdoma%@streams.pavyzdys.test' AND claimed_until IS NULL")).ShouldBe(16);
            (await database.ScalarAsync<long>("SELECT count(*) FROM notify.outbox WHERE payload->>'to' LIKE 'stabdoma%@streams.pavyzdys.test' AND claimed_until > now()")).ShouldBe(4, "they may have gone");
        }
        finally
        {
            await ResetAsync();
            await UnparkAsync(parked);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        for (var seen = Volatile.Read(ref target); value > seen; seen = Volatile.Read(ref target))
        {
            Interlocked.CompareExchange(ref target, value, seen);
        }
    }

    private static async Task EnqueueNoticesAsync(IServiceProvider provider, IReadOnlyList<string> notices)
    {
        foreach (var to in notices)
        {
            await EnqueueAsync(provider, MessageKinds.FollowPlannedEmail, Planned(to), DateTimeOffset.UtcNow.AddHours(-1));
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }
    }

    private static FollowPlannedEmail Planned(string to) =>
        new(to, "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", null, new DateOnly(2026, 12, 1), "/seimas/XVP-0412", "/paskyra");

    private async Task SetCeilingAsync(string key, int value)
    {
        key.ShouldBeOneOf(Ceilings);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(database.MigratorConnectionString));
        services.AddAuditModule();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISettingsAdministration>()
            .SetAsServerAsync(key, JsonSerializer.SerializeToElement(value), "migrator", CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }

    private static async Task DrainAsync(IServiceProvider provider)
    {
        var dispatcher = provider.GetRequiredService<INotificationsDispatcher>();
        while (await dispatcher.DispatchDueAsync(CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>One email at a time unless the test says otherwise: the tests of a stream's stops and of the order count on it.</summary>
    private ServiceProvider WorkerServices(RecordingTransport transport, int senders = 1) => WorkerServices(transport, null, senders);

    /// <summary>A worker whose mail goes over real SMTP (MailKit) to the given server, the notices on the common account.</summary>
    private ServiceProvider WorkerServices(FakeSmtpServer server, int senders = 1) => WorkerServices(null, server, senders);

    private ServiceProvider WorkerServices(RecordingTransport? transport, FakeSmtpServer? server, int senders, int? batch = null, FakeSmtpServer? noticesServer = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Security:MailHashKey"] = "test-mail-hash-key",
            ["Outbox:Senders"] = senders.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (server is not null)
        {
            settings["Email:Smtp:Host"] = "127.0.0.1";
            settings["Email:Smtp:Port"] = server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (noticesServer is not null)
        {
            settings["Email:Notices:Smtp:Host"] = "127.0.0.1";
            settings["Email:Notices:Smtp:Port"] = noticesServer.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (batch is { } size)
        {
            settings["Outbox:BatchSize"] = size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(database.WorkerConnectionString));
        services.AddNotificationsModule(configuration);
        services.AddNotificationsDispatcher(configuration);
        services.AddAuditModule();
        services.AddIdentityDirectory();
        if (transport is not null)
        {
            services.AddSingleton<IEmailTransport>(transport);
        }

        return services.BuildServiceProvider();
    }

    private static async Task EnqueueAsync<T>(IServiceProvider provider, string kind, T payload, DateTimeOffset? due = null)
    {
        await using var connection = await provider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await provider.GetRequiredService<IOutbox>().EnqueueAsync(OutboxMessage.Create(kind, payload, due), transaction);
        await transaction.CommitAsync();
    }

    /// <summary>A mail server that records what it took and can refuse what it is told to.</summary>
    private sealed class RecordingTransport : IEmailTransport
    {
        private readonly List<EmailMessage> _sent = [];
        private int _tried;

        public Func<EmailMessage, Exception?>? Refuse { get; set; }

        /// <summary>Runs while a message is being sent, before the server takes it.</summary>
        public Func<EmailMessage, Task>? During { get; set; }

        public int Tried => _tried;

        public List<EmailMessage> Sent
        {
            get
            {
                lock (_sent)
                {
                    return [.. _sent];
                }
            }
        }

        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (!message.To.EndsWith("@streams.pavyzdys.test", StringComparison.Ordinal))
            {
                return; // another test's mail that came due meanwhile
            }

            Interlocked.Increment(ref _tried);
            if (During is { } during)
            {
                await during(message);
            }

            if (Refuse?.Invoke(message) is { } error)
            {
                throw error;
            }

            lock (_sent)
            {
                _sent.Add(message);
            }
        }
    }
}
