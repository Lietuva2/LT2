using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Comments;

namespace Lt2.Web.Client.Comments;

/// <summary>
/// The caller's own answer about a bill's comments (design 8.23.6), asked once per page in the browser and shared by every
/// thread on it, as <c>MyBillState</c> is for sides; and the moderators' answer for the bill. Never asked while the server
/// prerenders, so the page's HTML is the same for every reader. <see cref="Changed"/> tells the other threads after a member's
/// action. A failed answer (refused, or lost on the network or timed out: null, <see cref="Components.SharedRead"/>) is not kept, so
/// the next thread asks again.
/// One discussion may stand in several rows of "Veikla" (design 8.35.3): what any of them learns of it is told here to all,
/// in the order it was asked for.
/// </summary>
public sealed class CommentState(ICommentsApi comments, ICommentModerationApi moderation, Components.PageScope page)
{
    private readonly Components.PageCache<MyCommentsResponse> mine = new();
    private readonly Components.PageCache<IReadOnlyList<QueueCommentResponse>> moderated = new();
    private int shownPage;

    /// <summary>How many times the caller's answers were forgotten after an action.</summary>
    private int forgotten;

    /// <summary>The caller's "Sutinku" being taken back now.</summary>
    private Task withdrawing = Task.CompletedTask;

    /// <summary>Numbers the readings of discussions in the order they were asked for, and what is known without one.</summary>
    private int asked;

    /// <summary>The latest number told of each discussion.</summary>
    private readonly Dictionary<Guid, int> told = [];

    /// <summary>Raised after the caller wrote, deleted, agreed or took an agreement back, with the bill's number.</summary>
    public event Action<string>? Changed;

    /// <summary>Raised with each discussion as it is now known to be, for every place that shows something of it.</summary>
    public event Action<CommentsReread>? Reread;

    /// <summary>The caller's answer about the bill; one asked before an action of theirs and answered after it is asked again.</summary>
    public async Task<MyCommentsResponse?> MineAsync(string number)
    {
        while (true)
        {
            ForgetEarlierPage();
            var before = forgotten;
            var answer = await mine.GetAsync(number, async () => (await comments.GetMineAsync(number)).Value);
            if (before == forgotten)
            {
                return answer;
            }
        }
    }

    /// <summary>
    /// "Sutinku" (design 8.23.10). The server refuses a person's first (<see cref="Vocabulary.AgreementCodes.NameUnconfirmed"/>) until
    /// <paramref name="nameShown"/> says they know that their name will be seen. One being taken back elsewhere on the page may be their
    /// only one, so this is sent after it.
    /// </summary>
    public async Task<ApiResult> AgreeAsync(Guid commentId, bool nameShown)
    {
        await withdrawing;
        return await comments.AgreeAsync(commentId, new AgreementRequest { NameShown = nameShown });
    }

    /// <summary>Takes the caller's "Sutinku" back.</summary>
    public async Task<ApiResult> RemoveAgreementAsync(Guid commentId)
    {
        var done = new TaskCompletionSource();
        withdrawing = Task.WhenAll(withdrawing, done.Task);
        try
        {
            return await comments.RemoveAgreementAsync(commentId);
        }
        finally
        {
            done.SetResult();
        }
    }

    /// <summary>The moderators' answer for the bill; null for anyone else (the server refuses it).</summary>
    public Task<IReadOnlyList<QueueCommentResponse>?> ModerationAsync(string number)
    {
        ForgetEarlierPage();
        return moderated.GetAsync(number, async () => (await moderation.GetOnBillAsync(number)).Value);
    }

    /// <summary>Forgets the caller's answers after their action on the bill and tells its other threads.</summary>
    public void Forget(string number)
    {
        forgotten++;
        mine.Remove(number);
        moderated.Remove(number);
        Changed?.Invoke(number);
    }

    /// <summary>A discussion is about to be read: its place in the order, for <see cref="Tell"/>.</summary>
    public int Ask() => ++asked;

    /// <summary>Something later than <paramref name="number"/> is known of the discussion already: that answer is out of date.</summary>
    public bool Late(Guid targetId, int number) => told.GetValueOrDefault(targetId) > number;

    /// <summary>
    /// A discussion was read: told to every row, unless the answer came after that of a later question. False then, and nobody is told.
    /// </summary>
    /// <param name="number">From <see cref="Ask"/>, before the request.</param>
    /// <param name="before">What the reader of it showed.</param>
    public bool Tell(int number, CommentThreadResponse? before, CommentThreadResponse now)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (Late(now.TargetId, number))
        {
            return false;
        }

        told[now.TargetId] = number;
        Reread?.Invoke(new CommentsReread(now, CommentsReread.Missing(before, now), FromStart: true));
        return true;
    }

    /// <summary>
    /// What the server confirmed of a discussion, known without reading it again: a comment edited, or <paramref name="gone"/>, deleted or
    /// hidden. An answer asked for before this is out of date.
    /// </summary>
    public void Know(CommentThreadResponse now, Guid? gone = null)
    {
        ArgumentNullException.ThrowIfNull(now);
        told[now.TargetId] = Ask();
        Reread?.Invoke(new CommentsReread(now, gone is { } id ? new HashSet<Guid> { id } : []));
    }

    /// <summary>The answers were read for an earlier page of the tab (<see cref="Components.PageScope"/>): forgotten.</summary>
    private void ForgetEarlierPage()
    {
        if (shownPage == page.Number)
        {
            return;
        }

        shownPage = page.Number;
        mine.Clear();
        moderated.Clear();
    }
}

/// <param name="Thread">The discussion as it is now, as far as it was read.</param>
/// <param name="Gone">The comments known to be in it no more.</param>
/// <param name="FromStart">It was read now, so its comments are all there are up to the last of them.</param>
public sealed record CommentsReread(CommentThreadResponse Thread, IReadOnlySet<Guid> Gone, bool FromStart = false)
{
    /// <summary>
    /// The comments shown before that were deleted or hidden since. Comments stand oldest first, and a restored one may push others onto
    /// the next page: one is gone only when the part that was read reaches past its place.
    /// </summary>
    public static IReadOnlySet<Guid> Missing(CommentThreadResponse? before, CommentThreadResponse now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var there = now.Items.Select(c => c.Id).ToHashSet();
        var whole = now.Items.Count >= now.Count;
        return (before?.Items ?? [])
            .Where(c => !there.Contains(c.Id) && (whole || c.CreatedAt < now.Items[^1].CreatedAt))
            .Select(c => c.Id).ToHashSet();
    }

    /// <summary>
    /// The same discussion open in another row, with what is known now and as many comments as that row showed (all, when it showed all);
    /// where less is known than it shows, its own later comments stay after them, without those gone: one restored among the first is shown too.
    /// </summary>
    public CommentThreadResponse Over(CommentThreadResponse shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var all = shown.Items.Count >= shown.Count;
        if (Thread.Items.Count >= Thread.Count || Thread.Items.Count >= shown.Items.Count)
        {
            return Thread with { Items = all ? Thread.Items : Thread.Items.Take(shown.Items.Count).ToList(), NextCursor = null };
        }

        var gone = FromStart ? Gone.Union(Missing(shown, Thread)) : Gone;
        return Thread with
        {
            // Oldest first, as the server lists them; of one time, in the order they stand in.
            Items = Thread.Items.Concat(shown.Items.Where(c => !gone.Contains(c.Id))).DistinctBy(c => c.Id).OrderBy(c => c.CreatedAt).ToList(),
            Cards = (shown.Cards ?? []).Concat(Thread.Cards ?? []).DistinctBy(c => c.ProfileId).ToList(),
            NextCursor = null,
        };
    }
}
