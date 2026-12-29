using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// A followed organisation's statement on a bill became public (design 8.14.14, stage B; kind <c>statement</c>, key: the
/// statement): the organisation with its label, the bill and the stance, never the text. Left out when it is no longer public or
/// its organisation is blocked or closed by the time the email is made.
/// </summary>
internal sealed class StatementNotices(IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IOrganisationDirectory organisations)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Statement;

    protected override NoticeSwitch Switch => new(n => n.Statements, n => n.PhoneStatements);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var ids = await FollowedOrganisationsAsync(run, db, cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        var shown = await organisations.PublicStatementsAsync(ids, run.Now - FollowRules.EventLookBack, cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            shown.Select(s => (s.BillNumber, FollowRules.IdKey(s.Id), FollowRules.StatementIsSendable(s.FirstPublicAt, run.Now))).ToList(),
            run.Now,
            cancellationToken,
            byKeyAlone: true);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var ids = await FollowedOrganisationsAsync(pass.Run, pass.Db, cancellationToken);
        var shown = (await pass.Run.OnceAsync("statements", () => organisations.PublicStatementsAsync(ids, pass.Now - FollowRules.EventLookBack, cancellationToken)))
            .ToDictionary(s => FollowRules.IdKey(s.Id), StringComparer.Ordinal);
        var known = await pass.Run.OnceAsync("organisations", () => organisations.FindManyAsync(ids, cancellationToken));
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Organisation, ids.Select(FollowRules.IdKey).ToList(), cancellationToken);
        var facts = await BillsAsync(pass, events.Select(e => e.BillNumber), cancellationToken);
        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            if (shown.GetValueOrDefault(e.Key) is not { } statement
                || known.GetValueOrDefault(statement.OrganisationId) is not { Status: OrganisationStatuses.Active } organisation)
            {
                // No longer public, or its organisation blocked or closed meanwhile: never sent rather than sent late.
                FollowEvents.Dropped(e, pass);
                continue;
            }

            var bill = Bill(facts, e.BillNumber);
            var day = VilniusTime.DateOf(statement.FirstPublicAt);
            foreach (var f in followers[FollowRules.IdKey(organisation.Id)])
            {
                if (FollowRules.IsStatementRecipient(f.CreatedAt, e.FirstSeen, statement.FirstPublicAt) && pass.Tells(f.UserId, e.FirstSeen, Switch))
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowStatementEmail, new FollowStatementEmail(
                        to.To, organisation.Name, organisation.ConfirmedBy, organisation.ConfirmedDomain, bill.Number, bill.Title, statement.Stance,
                        FollowEvents.BillPath(bill.Number), NoticeDelivery.AccountPath, day, to.StopToken))));
                }
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }

    /// <summary>The followed organisations, by id, read once per run.</summary>
    private static async Task<List<Guid>> FollowedOrganisationsAsync(NoticeRun run, NotificationsDb db, CancellationToken ct) =>
        (await FollowEvents.FollowedAsync(run, db, FollowKinds.Organisation, ct))
            .Select(k => Guid.TryParse(k, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
}
