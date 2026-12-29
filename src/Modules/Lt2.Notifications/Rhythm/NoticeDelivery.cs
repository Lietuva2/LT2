using Lt2.Notifications.Follows;
using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.MpMail;
using Lt2.Notifications.Outbox;
using Lt2.Notifications.Push;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lt2.Notifications.Rhythm;

/// <summary>What one delivery wrote: things told by email, emails written to the outbox, and phone notifications.</summary>
internal sealed record DeliveryOutcome(int Notices, int Emails, int Phones);

/// <summary>
/// The one place that decides, for every member and every thing a kind has for them, whether it goes now or waits, and writes
/// the emails (design 8.24). Each run makes, in this order, the run's emails ("Iš karto"), the "planned" dates that cannot wait,
/// the daily email when its morning has come and the weekly one on Monday; then it gathers everything for one person into one
/// email. Between the hours of design 8.34 it also writes the run's phone notifications, one a device. Nothing here knows a kind: each <see cref="IMemberNoticeKind"/> says what it has for a pass.
/// </summary>
internal sealed class NoticeDelivery(
    IDbContextFactory<NotificationsDb> contexts,
    IEnumerable<IMemberNoticeKind> kinds,
    IParticipants participants,
    ISettings settings,
    IOutbox outbox,
    ArgumentCounts argumentCounts,
    MailKeys keys,
    PushKeys pushKeys,
    PushNotes pushNotes,
    TimeProvider clock)
{
    /// <summary>
    /// The follows screen's choice of how often, where "Keisti periodiškumą" in the footer of every email of the rhythm links
    /// (design 8.24.1, owner 2026-11-17; the switches are on the same screen above it).
    /// </summary>
    public const string AccountPath = AccountScreens.EmailRhythm;

    public async Task<int> RecordAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var run = new NoticeRun(now);
        var recorded = 0;
        foreach (var kind in kinds)
        {
            recorded += await kind.RecordAsync(run, cancellationToken);
        }

        return recorded;
    }

    public async Task<DeliveryOutcome> DeliverAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var morningAt = FollowRules.ResponsesAt(await settings.GetAsync(SettingKeys.FollowsResponsesAt, cancellationToken));
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One delivery at a time, so two runs at once never tell one thing twice; and whoever takes a member's notices out of the
        // outbox (a withdrawn consent, a changed address, a deleted account) waits for the ones this run writes.
        await db.Database.ExecuteSqlRawAsync(OutboxWriter.DeliveryLockSql, cancellationToken);
        // The passes share the run's reads (the same bills, dates, votes and people are asked about in each) and each person's
        // switches, read for the people the kinds find.
        var run = new NoticeRun(now);
        Pass[] passes = [Pass.Immediate, Pass.Early, Pass.Daily, Pass.Weekly];
        var due = new List<(Pass Pass, DueNotice Notice)>();
        foreach (var which in passes)
        {
            DateTimeOffset? cut = which switch
            {
                Pass.Daily => RhythmRules.DailyCut(now, morningAt),
                Pass.Weekly => RhythmRules.WeeklyCut(now, morningAt),
                _ => null,
            };

            // At most one daily email a Vilnius day and one weekly email a week (design 8.24): a period's pass is made once,
            // whatever hour Follows:ResponsesAt names later that day; a missed one is made at the next run (a catch-up).
            if (cut is { } periodCut)
            {
                var kind = which == Pass.Daily ? Frequencies.Daily : Frequencies.Weekly;
                var period = VilniusTime.DateOf(periodCut);
                if (await db.RhythmPasses.AnyAsync(r => r.Pass == kind && r.Period == period, cancellationToken))
                {
                    continue;
                }

                db.RhythmPasses.Add(new RhythmPassMade { Pass = kind, Period = period, MadeAt = now });
            }
            var pass = new NoticePass(which, cut, morningAt, db, run);
            foreach (var kind in kinds)
            {
                due.AddRange((await kind.TakeAsync(pass, cancellationToken)).Select(n => (which, n)));
            }

            // Each pass's marks are saved before the next one reads, in the same transaction.
            await db.SaveChangesAsync(cancellationToken);
        }

        var emails = await WriteAsync(db, due, now, transaction, cancellationToken);
        var phones = pushKeys.PublicKey is not null && PushRules.InHours(now) ? await WritePhonesAsync(new NoticePass(Pass.Phone, null, morningAt, db, run), cancellationToken) : 0;
        await transaction.CommitAsync(cancellationToken);
        return new DeliveryOutcome(due.Count, emails, phones);
    }

    /// <summary>
    /// The run's phone notifications (design 8.34): at most one a device, whatever the run holds for the person, with what was
    /// first seen after notifications were turned on in it. Written beside the emails, whatever the person chose about those;
    /// the worker's own loop sends them after the commit. A locked account is told nothing, as by email. A device removed, or
    /// turned on for another account, since the run read it is told nothing (<see cref="StillTheirsAsync"/>).
    /// </summary>
    private async Task<int> WritePhonesAsync(NoticePass pass, CancellationToken ct)
    {
        var due = new List<DueNotice>();
        foreach (var kind in kinds)
        {
            due.AddRange(await kind.TakeAsync(pass, ct));
        }

        var members = due.Count == 0 ? new Dictionary<Guid, ParticipantFacts>() : await participants.FindManyAsync(due.Select(d => d.UserId).Distinct().ToList(), ct);
        var theirs = await StillTheirsAsync(pass, due.Select(d => d.UserId).Distinct().ToList(), ct);
        var written = 0;
        foreach (var person in due.GroupBy(d => d.UserId))
        {
            if (members.GetValueOrDefault(person.Key) is not { IsLocked: false })
            {
                continue;
            }

            // The words come from the email the thing would be, written to nobody: a phone needs neither the address nor the stop link.
            var things = person.Select(d => (d.Seen, d.DeviceId, Message: d.Write(new NoticeAddress("", "")))).ToList();
            foreach (var phone in theirs[person.Key])
            {
                var told = things.Where(t => (t.DeviceId is null || t.DeviceId == phone.DeviceId) && PushRules.Tells(phone.AddedAt, t.Seen)).Select(t => t.Message).ToList();
                if (told.Count > 0)
                {
                    pass.Db.PushMessages.Add(PushService.MessageFor(phone.DeviceId, pushNotes.Of(told), pushKeys.Site, clock.GetUtcNow(), told));
                    written++;
                }
            }
        }

        await pass.Db.SaveChangesAsync(ct);
        return written;
    }

    /// <summary>
    /// The devices the run read for these people that are theirs still, as they were turned on: a browser may since have been
    /// removed, or turned on for another account under the same id. Each row stays locked to the commit, so such a change waits and
    /// then takes the run's notification away with the device; one being changed right now is left out rather than waited for.
    /// </summary>
    private static async Task<ILookup<Guid, Phone>> StillTheirsAsync(NoticePass pass, List<Guid> people, CancellationToken ct)
    {
        var read = people.SelectMany(p => pass.Run.Phones[p].Select(phone => (UserId: p, Phone: phone))).ToList();
        if (read.Count == 0)
        {
            return read.ToLookup(r => r.UserId, r => r.Phone);
        }

        var ids = read.Select(r => r.Phone.DeviceId).ToArray();
        var now = (await pass.Db.PushDevices.FromSqlRaw("SELECT * FROM notify.push_device WHERE id = ANY({0}) FOR KEY SHARE SKIP LOCKED", [ids]).AsNoTracking().ToListAsync(ct))
            .Select(d => (d.UserId, Phone: new Phone(d.Id, d.AddedAt))).ToHashSet();
        return read.Where(now.Contains).ToLookup(r => r.UserId, r => r.Phone);
    }

    /// <summary>
    /// One email per person per run (design 8.24): one thing alone is the email it always was; more make the gathered email, and so do
    /// new arguments to count beside one thing (design 8.24.2), which are looked for only for those who get an email anyway.
    /// Only members get anything (an account deleted or pending meanwhile gets nothing). Every email carries the account's stop
    /// link (design 8.24.1): its token is derived, and its hash is stored with the first email the account is written.
    /// </summary>
    private async Task<int> WriteAsync(NotificationsDb db, List<(Pass Pass, DueNotice Notice)> due, DateTimeOffset now, IDbContextTransaction transaction, CancellationToken ct)
    {
        if (due.Count == 0)
        {
            return 0;
        }

        var people = due.Select(d => d.Notice.UserId).Distinct().ToList();
        var members = await participants.FindManyAsync(people, ct);
        var linked = (await db.MemberMailTokens.Where(t => people.Contains(t.UserId)).Select(t => t.UserId).ToListAsync(ct)).ToHashSet();
        var arguments = await argumentCounts.TakeAsync(db, members.Where(m => !m.Value.IsLocked).Select(m => m.Key).ToList(), now, ct);
        var emails = new List<OutboxMessage>();
        foreach (var person in due.GroupBy(d => d.Notice.UserId))
        {
            // Design 8.3: a locked account's follows send nothing.
            if (members.GetValueOrDefault(person.Key) is not { IsLocked: false } member)
            {
                continue;
            }

            var address = new NoticeAddress(member.Email, StopToken(db, person.Key, linked));
            var messages = person.Select(d => d.Notice.Write(address)).ToList();
            var counted = arguments.GetValueOrDefault(person.Key);
            var message = messages.Count == 1 && counted is null
                ? messages[0]
                : OutboxMessage.Create(MessageKinds.GatheredNoticesEmail, new GatheredNoticesEmail(
                    member.Email,
                    RhythmOf(person.Select(d => d.Pass)),
                    messages.Select(m => new GatheredNotice(m.Kind, m.Payload, m.AboutMembers.Count == 0 ? null : m.AboutMembers)).ToList(),
                    AccountPath,
                    address.StopToken,
                    counted)) with { AboutMembers = messages.SelectMany(m => m.AboutMembers).Distinct(StringComparer.Ordinal).ToList() };
            emails.Add(message);
        }

        // One command for every email of the run, in the delivery's transaction.
        await outbox.EnqueueManyAsync(emails, transaction.GetDbTransaction(), ct);
        await db.SaveChangesAsync(ct);
        return emails.Count;
    }

    /// <summary>The account's stop link token (generation 0); its hash is added to the run's context when the account has none.</summary>
    private string StopToken(NotificationsDb db, Guid userId, HashSet<Guid> linked)
    {
        var token = keys.MemberStopToken(userId, 0);
        if (linked.Add(userId))
        {
            db.MemberMailTokens.Add(new MemberMailToken { UserId = userId, TokenHash = MailKeys.TokenHash(token), Generation = 0, CreatedAt = clock.GetUtcNow() });
        }

        return token;
    }

    /// <summary>Which email a gathered one is, for its subject: the weekly or the daily one when it is one of them.</summary>
    private static string RhythmOf(IEnumerable<Pass> passes)
    {
        var all = passes.ToHashSet();
        return all.Contains(Pass.Weekly) ? Frequencies.Weekly : all.Contains(Pass.Daily) ? Frequencies.Daily : Frequencies.Immediate;
    }
}
