using Lt2.Notifications.Infrastructure;
using Lt2.Notifications.Rhythm;
using Lt2.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Lt2.Notifications.Follows;

/// <summary>
/// A followed member published an argument or a comment in their own voice (design 8.25.5; kind <c>member</c>, key: the text's
/// id, under its bill): the member's display name, the bill and the links to the text and to the member's page, never the text,
/// a side or a count. Told to those who followed the member before it became public and before the job saw it, never to its
/// author; left out when by the time the email is made the text is no longer shown or the member's profile is switched off.
/// </summary>
internal sealed class MemberNotices(
    IDbContextFactory<NotificationsDb> contexts, IBillCatalogue bills, IReadableTitles titles, IPublicProfiles profiles, IMemberTexts texts)
    : FollowNoticeKind(bills, titles)
{
    protected override string Kind => BillEventKinds.Member;

    protected override NoticeSwitch Switch => new(n => n.Members, n => n.PhoneMembers);

    public override async Task<int> RecordAsync(NoticeRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var shown = await FollowedProfilesAsync(run, db, cancellationToken);
        if (shown.Count == 0)
        {
            return 0;
        }

        var published = await texts.PublishedSinceAsync(shown.Values.Select(p => p.UserId).ToList(), run.Now - FollowRules.EventLookBack, cancellationToken);
        return await FollowEvents.RecordNewAsync(
            db,
            Kind,
            published.Select(a => (a.BillNumber, FollowRules.IdKey(a.Id), FollowRules.MemberArgumentIsSendable(a.PublishedAt, run.Now))).ToList(),
            run.Now,
            cancellationToken,
            byKeyAlone: true);
    }

    protected override async Task<IReadOnlyList<DueNotice>> TakeAsync(NoticePass pass, List<BillEvent> events, CancellationToken cancellationToken)
    {
        var shown = await FollowedProfilesAsync(pass.Run, pass.Db, cancellationToken);
        var byAuthor = shown.Values.ToDictionary(p => p.UserId);
        var published = (await pass.Run.OnceAsync("member-texts", () => texts.PublishedSinceAsync(byAuthor.Keys.ToList(), pass.Now - FollowRules.EventLookBack, cancellationToken)))
            .ToDictionary(a => FollowRules.IdKey(a.Id), StringComparer.Ordinal);
        var followers = await FollowEvents.FollowersAsync(pass, FollowKinds.Member, shown.Keys.ToList(), cancellationToken);
        var facts = await BillsAsync(pass, events.Select(e => e.BillNumber), cancellationToken);
        var due = new List<DueNotice>();
        foreach (var e in events)
        {
            if (published.GetValueOrDefault(e.Key) is not { } argument || byAuthor.GetValueOrDefault(argument.AuthorUserId) is not { } author)
            {
                // No longer public, or the profile switched off meanwhile: never sent rather than sent late.
                FollowEvents.Dropped(e, pass);
                continue;
            }

            var bill = Bill(facts, e.BillNumber);
            foreach (var f in followers[author.ProfileId])
            {
                if (FollowRules.IsMemberArgumentRecipient(f.UserId, author.UserId, f.CreatedAt, e.FirstSeen, argument.PublishedAt) && pass.Tells(f.UserId, e.FirstSeen, Switch))
                {
                    due.Add(new DueNotice(f.UserId, e.FirstSeen, to => OutboxMessage.Create(MessageKinds.FollowMemberEmail, new FollowMemberEmail(
                        to.To, author.DisplayName, bill.Number, bill.Title,
                        FollowRules.TextPath(bill.Number, argument.Kind, argument.Id),
                        MemberAddress.Page(author.ProfileId, author.DisplayName),
                        NoticeDelivery.AccountPath,
                        argument.Kind,
                        VilniusTime.DateOf(argument.PublishedAt),
                        to.StopToken)) with { AboutMembers = [author.ProfileId] }));
                }
            }

            FollowEvents.Taken(e, pass);
        }

        return due;
    }

    /// <summary>The followed members whose profile is public now, by profile id, read once per run.</summary>
    private Task<Dictionary<string, PublicProfileFacts>> FollowedProfilesAsync(NoticeRun run, NotificationsDb db, CancellationToken ct) =>
        run.OnceAsync("followed-profiles", async () =>
            new Dictionary<string, PublicProfileFacts>(await profiles.PublicByIdsAsync(await FollowEvents.FollowedAsync(run, db, FollowKinds.Member, ct), ct), StringComparer.Ordinal));
}
