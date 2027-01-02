using Lt2.Api.Contracts.Agenda;
using Lt2.Appeals;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Vocabulary;

namespace Lt2.Web.Services;

/// <summary>One bill's entry on "Veikla" (design 8.35): the bill once, as its row in every list has it, and what happened on it, the newest first.</summary>
/// <param name="Record">The bill's public numbers.</param>
/// <param name="Reader">What the reader asks for on the bill, where its sides can be taken; null elsewhere.</param>
/// <param name="Older">There is more, older, than the entry holds.</param>
public sealed record BillEntry<T>(string Number, string Title, bool BroadInterest, AgendaRecordResponse? Record, ReaderSide? Reader, IReadOnlyList<T> Items, bool Older)
{
    /// <summary>The MP the reader speaks for initiated the bill.</summary>
    public bool Initiated { get; init; }

    /// <summary>What the bill is about (design 8.13.5), as its page shows it.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Those of its tags the reader follows, when its news came by them (design 8.11.9).</summary>
    public IReadOnlyList<string> ByTags { get; init; } = [];
}

/// <summary>One piece of news as "Naujienos" shows it (design 8.35.1).</summary>
/// <param name="ElementId">Its element's id, unique on the page: <c>news-{kind}-{what it is about}</c>, of an active bill <c>active-…</c>.</param>
/// <param name="Text">The argument, comment, position or answer it is about; null for news that is not a text.</param>
/// <param name="CommentingMp">The MP in whose name a comment stands.</param>
public sealed record NewsEntry(string ElementId, NewsItem Item, NewsText? Text, MpFacts? CommentingMp);

/// <summary>A reader who may take a side: not an MP's own account (design 8.5.4).</summary>
/// <param name="Side">What they ask for on the bill (null: nothing); for that reader alone.</param>
public sealed record ReaderSide(string? Side);

/// <param name="Moderator">A moderator in a staff-passkey session, whose discussions have the moderators' actions.</param>
/// <param name="OfMp">The reader speaks for an MP, so the MP's own bills, proposals and answers are in the news too.</param>
public sealed record NewsView(IReadOnlyList<BillEntry<NewsEntry>> Bills, bool More, bool FollowsAnything, bool Moderator, bool OfMp)
{
    /// <inheritdoc cref="NewsPage.Marks"/>
    public bool Marks { get; init; }

    /// <inheritdoc cref="NewsPage.OnlyNew"/>
    public bool OnlyNew { get; init; }

    /// <inheritdoc cref="NewsPage.Visit"/>
    public DateTimeOffset Visit { get; init; }

    /// <inheritdoc cref="NewsPage.Similar"/>
    public IReadOnlyList<BillEntry<SimilarEntry>> Similar { get; init; } = [];

    /// <inheritdoc cref="NewsPage.Active"/>
    public IReadOnlyList<BillEntry<NewsEntry>> Active { get; init; } = [];
}

/// <summary>Why a bill stands under "Panašūs projektai" (design 8.35.5): the bill of the person's it is like, and the tags both have; and the bill itself, for "Man neaktualu".</summary>
public sealed record SimilarEntry(string Number, string Title, string LikeNumber, string LikeTitle, IReadOnlyList<string> Tags);

/// <summary>One thing the person did as "Veikla" shows it (design 8.35.2).</summary>
/// <param name="ProposalTitle">The supported proposal's title, when it has one.</param>
public sealed record OwnEntry(string ElementId, OwnActivity Item, string? ProposalTitle, bool TitleByAi);

public sealed record OwnView(IReadOnlyList<BillEntry<OwnEntry>> Bills, bool More, bool Moderator);

/// <summary>
/// "Veikla" (design 8.35) for its server-rendered pages, which have no endpoint and no client (AGENTS.md, "The API is
/// complete", the exception for new pages): Notifications says what happened, Appeals gives the texts and what the person did, and the bills'
/// readable titles are joined here. Only ever the signed-in member of the request, whose account no caller can name.
/// </summary>
internal sealed class ActivityReads(
    INewsFeed news, IMemberActivity activity, IAppealsModule appeals, IBillCatalogue bills, IBillProposals proposals, IMpDirectory mps, IHttpContextAccessor accessor)
{
    /// <summary>The member of the request; null for a visitor and for an account whose registration is not finished.</summary>
    public async Task<Guid?> MemberAsync() =>
        accessor.HttpContext?.User.UserId() is { } id && await ServerStaff.IsAllowedAsync(accessor, Security.Policies.Member) ? id : null;

    public async Task<NewsView?> NewsAsync(NewsRead read)
    {
        if (await MemberAsync() is not { } userId)
        {
            return null;
        }

        var ct = Cancelled;
        var page = await news.OfMemberAsync(userId, read, ct);
        var all = page.Bills.Concat(page.Active).ToList();
        var items = all.SelectMany(b => b.Items).ToList();
        var texts = await activity.TextsAsync(userId, items.Where(IsText).Select(i => (i.Target.Kind, i.Target.TextId)).Distinct().ToList(), ct);
        var speaking = texts.Values.Where(t => t.Author?.SeimasPersonId is not null).Select(t => t.Author!.SeimasPersonId!.Value).Distinct().ToList();
        var speakers = speaking.Count == 0 ? new Dictionary<long, MpFacts>() : await mps.MpsAsync(speaking, ct);
        var numbers = all.Select(b => b.BillNumber).Concat(page.Similar.Select(b => b.Number)).ToList();
        var rows = await RowsAsync(numbers.Union(page.Similar.Select(b => b.LikeNumber)).ToList(), ct);
        var sides = await activity.SidesAsync(userId, numbers, ct);
        // Taking part closes with the Seimas's last word, which the record follows a little later (design 8.1).
        var ends = numbers.Count == 0 ? new Dictionary<string, BillEnd>() : await appeals.BillEndsAsync(numbers, ct);
        ReaderSide? Side(string number) => sides is null || ends.ContainsKey(number) ? null : new ReaderSide(sides.GetValueOrDefault(number));
        var ids = new ElementIds();
        List<BillEntry<NewsEntry>> Entries(IEnumerable<BillFeedEntry<NewsItem>> of, string prefix) => of
            .Select(b => rows.Entry(b, b.Items
                .Select(i => (Item: i, Text: IsText(i) ? texts.GetValueOrDefault(i.Target.TextId) : null))
                .Where(e => e.Text is not null || !IsText(e.Item))
                .Select(e => new NewsEntry(
                    ids.Next(prefix + "-" + e.Item.Kind + "-" + e.Item.Target.Id),
                    e.Item,
                    e.Text,
                    e.Text?.Author?.SeimasPersonId is { } mp ? speakers.GetValueOrDefault(mp) : null))
                .ToList(),
                Side(b.BillNumber)) with { Initiated = page.Initiated.Contains(b.BillNumber), ByTags = page.ByTags.GetValueOrDefault(b.BillNumber) ?? [] })
            .Where(b => b.Items.Count > 0)
            .ToList();
        return new NewsView(Entries(page.Bills, "news"), page.More, page.FollowsAnything, await ModeratorAsync(), page.OfMp)
        {
            Marks = page.Marks, OnlyNew = page.OnlyNew, Visit = page.Visit, Active = Entries(page.Active, "active"),
            Similar = page.Similar
                .Select(b => rows.Entry(new BillFeedEntry<SimilarBill>(b.Number, [b], false), [new SimilarEntry(b.Number, rows.Title(b.Number), b.LikeNumber, rows.Title(b.LikeNumber), b.Tags)], Side(b.Number)))
                .ToList(),
        };
    }

    public async Task<OwnView?> OwnAsync(int take)
    {
        if (await MemberAsync() is not { } userId)
        {
            return null;
        }

        var ct = Cancelled;
        var page = await activity.OfMemberAsync(userId, take, ct);
        var rows = await RowsAsync(page.Bills.Select(b => b.BillNumber).ToList(), ct);
        var supported = page.Bills.SelectMany(b => b.Items).Where(i => i.Kind == OwnActivityKinds.Proposal).Select(i => i.Id).ToList();
        var named = supported.Count == 0 ? [] : (await proposals.OfIdsAsync(supported, ct)).ToDictionary(p => p.Id);
        return new OwnView(
            page.Bills.Select(b => rows.Entry(b, b.Items.Select(i => new OwnEntry(
                "own-" + i.Kind + "-" + (i.Kind == OwnActivityKinds.Side ? i.BillNumber : i.Id.ToString("N")),
                i,
                named.GetValueOrDefault(i.Id)?.Title,
                named.GetValueOrDefault(i.Id)?.Source == DescriptionSources.Ai)).ToList(), null)).ToList(),
            page.More,
            await ModeratorAsync());
    }

    private Task<bool> ModeratorAsync() => ServerStaff.IsAllowedAsync(accessor, Security.Policies.Moderator);

    private CancellationToken Cancelled => accessor.HttpContext?.RequestAborted ?? CancellationToken.None;

    /// <summary>Whether the news is about a text: news of one no longer shown on its bill's page is left out.</summary>
    private static bool IsText(NewsItem item) => item.Target.Kind is NewsTargets.Reason or NewsTargets.Statement or NewsTargets.Response or NewsTargets.Comment;

    /// <summary>The bills as every list's rows show them, read once for the page: the readable title (design 8.13.1), the public numbers and "Aktualus".</summary>
    private async Task<BillRows> RowsAsync(List<string> numbers, CancellationToken ct) =>
        numbers.Count == 0
            ? new BillRows(new Dictionary<string, BillFacts>(), new Dictionary<string, BillRecordState>())
            : new BillRows(await bills.FindManyAsync(numbers, ct), await appeals.BillStatesAsync(numbers, ct));

    private sealed class BillRows(IReadOnlyDictionary<string, BillFacts> facts, IReadOnlyDictionary<string, BillRecordState> states)
    {
        /// <summary>The readable title, the official one while there is none.</summary>
        public string Title(string number) => states.GetValueOrDefault(number)?.PlainTitle ?? facts.GetValueOrDefault(number)?.Title ?? number;

        public BillEntry<TEntry> Entry<TItem, TEntry>(BillFeedEntry<TItem> bill, IReadOnlyList<TEntry> items, ReaderSide? reader)
        {
            var state = states.GetValueOrDefault(bill.BillNumber);
            return new(
                bill.BillNumber, Title(bill.BillNumber), state?.BroadInterest == true,
                AgendaReads.RecordOf(state), reader, items, bill.Older) { Tags = state?.Tags ?? [] };
        }
    }

    /// <summary>Two pieces of news may be of one kind about one thing (a proposal's opinion and the vote on it): the second gets "-2".</summary>
    private sealed class ElementIds
    {
        private readonly Dictionary<string, int> used = new(StringComparer.Ordinal);

        public string Next(string id) => (used[id] = used.GetValueOrDefault(id) + 1) is var n and > 1 ? id + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : id;
    }
}

/// <summary>Server-side <see cref="Lt2.Api.Contracts.Me.IMyNewsApi"/>: all its operations are writes, which only the browser makes.</summary>
internal sealed class ServerMyNewsApi : Lt2.Api.Contracts.Me.IMyNewsApi;
