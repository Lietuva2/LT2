using Lt2.Appeals;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Web.Services;

/// <summary>One piece of news as "Naujienos" shows it (design 8.35.1).</summary>
/// <param name="ElementId">Its element's id, unique on the page: <c>news-{kind}-{what it is about}</c>.</param>
/// <param name="Text">The argument, comment, position or answer it is about; null for news that is not a text.</param>
/// <param name="CommentingMp">The MP in whose name a comment stands.</param>
public sealed record NewsEntry(string ElementId, NewsItem Item, string BillTitle, NewsText? Text, MpFacts? CommentingMp);

/// <param name="Shown">How many of the period's news the page has gone through.</param>
public sealed record NewsView(IReadOnlyList<NewsEntry> Entries, int Shown, int Total, bool FollowsAnything);

/// <summary>One thing the person did as "Veikla" shows it (design 8.35.2).</summary>
/// <param name="ProposalTitle">The supported proposal's title, when it has one.</param>
public sealed record OwnEntry(string ElementId, OwnActivity Item, string BillTitle, string? ProposalTitle, bool TitleByAi);

public sealed record OwnView(IReadOnlyList<OwnEntry> Entries, bool More);

/// <summary>
/// "Mano veikla" (design 8.35) for its server-rendered pages, which have no endpoint and no client (AGENTS.md, "The API is
/// complete", the exception for new pages): Notifications says what happened, Appeals gives the texts and what the person did, and the bills'
/// readable titles are joined here. Only ever the signed-in member of the request, whose account no caller can name.
/// </summary>
internal sealed class ActivityReads(
    INewsFeed news, IMemberActivity activity, IAppealsModule appeals, IBillCatalogue bills, IBillProposals proposals, IMpDirectory mps, IHttpContextAccessor accessor)
{
    /// <summary>The member of the request; null for a visitor and for an account whose registration is not finished.</summary>
    public async Task<Guid?> MemberAsync() =>
        accessor.HttpContext?.User.UserId() is { } id && await ServerStaff.IsAllowedAsync(accessor, Security.Policies.Member) ? id : null;

    public async Task<NewsView?> NewsAsync(int take)
    {
        if (await MemberAsync() is not { } userId)
        {
            return null;
        }

        var ct = Cancelled;
        var page = await news.OfMemberAsync(userId, take, ct);
        var texts = await activity.TextsAsync(
            page.Items.Where(IsText).Select(i => (i.Target.Kind, i.Target.TextId)).Distinct().ToList(), ct);
        var speaking = texts.Values.Where(t => t.Author?.SeimasPersonId is not null).Select(t => t.Author!.SeimasPersonId!.Value).Distinct().ToList();
        var speakers = speaking.Count == 0 ? new Dictionary<long, MpFacts>() : await mps.MpsAsync(speaking, ct);
        var titles = await TitlesAsync(page.Items.Select(i => i.BillNumber), ct);
        var ids = new ElementIds();
        var entries = page.Items
            .Select(i => (Item: i, Text: IsText(i) ? texts.GetValueOrDefault(i.Target.TextId) : null))
            .Where(e => e.Text is not null || !IsText(e.Item))
            .Select(e => new NewsEntry(
                ids.Next("news-" + e.Item.Kind + "-" + e.Item.Target.Id),
                e.Item,
                titles.GetValueOrDefault(e.Item.BillNumber, e.Item.BillNumber),
                e.Text,
                e.Text?.Author?.SeimasPersonId is { } mp ? speakers.GetValueOrDefault(mp) : null))
            .ToList();
        return new NewsView(entries, page.Items.Count, page.Total, page.FollowsAnything);
    }

    public async Task<OwnView?> OwnAsync(int take)
    {
        if (await MemberAsync() is not { } userId)
        {
            return null;
        }

        var ct = Cancelled;
        var page = await activity.OfMemberAsync(userId, take, ct);
        var titles = await TitlesAsync(page.Items.Select(i => i.BillNumber), ct);
        var supported = page.Items.Where(i => i.Kind == OwnActivityKinds.Proposal).Select(i => i.Id).ToList();
        var named = supported.Count == 0 ? [] : (await proposals.OfIdsAsync(supported, ct)).ToDictionary(p => p.Id);
        var ids = new ElementIds();
        return new OwnView(
            page.Items.Select(i => new OwnEntry(
                ids.Next("own-" + i.Kind + "-" + (i.Kind == OwnActivityKinds.Side ? i.BillNumber : i.Id.ToString("N"))),
                i,
                titles.GetValueOrDefault(i.BillNumber, i.BillNumber),
                named.GetValueOrDefault(i.Id)?.Title,
                named.GetValueOrDefault(i.Id)?.Source == DescriptionSources.Ai)).ToList(),
            page.More);
    }

    private CancellationToken Cancelled => accessor.HttpContext?.RequestAborted ?? CancellationToken.None;

    /// <summary>Whether the news is about a text: news of one no longer shown on its bill's page is left out.</summary>
    private static bool IsText(NewsItem item) => item.Target.Kind is NewsTargets.Reason or NewsTargets.Statement or NewsTargets.Response or NewsTargets.Comment;

    /// <summary>The bills' readable titles, as every list of bills shows them (design 8.13.1).</summary>
    private async Task<Dictionary<string, string>> TitlesAsync(IEnumerable<string> of, CancellationToken ct)
    {
        var numbers = of.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (numbers.Count == 0)
        {
            return [];
        }

        var found = (await bills.FindManyAsync(numbers, ct)).Values.ToDictionary(b => b.Number, b => b.Title, StringComparer.OrdinalIgnoreCase);
        foreach (var (number, title) in await appeals.PlainTitlesAsync(numbers, ct))
        {
            found[number] = title.Title;
        }

        return found;
    }

    /// <summary>Two pieces of news may be of one kind about one thing (a proposal's opinion and the vote on it): the second gets "-2".</summary>
    private sealed class ElementIds
    {
        private readonly Dictionary<string, int> used = new(StringComparer.Ordinal);

        public string Next(string id) => (used[id] = used.GetValueOrDefault(id) + 1) is var n and > 1 ? id + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : id;
    }
}
