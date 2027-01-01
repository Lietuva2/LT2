using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Comments;

namespace Lt2.Web.Client.Comments;

/// <summary>
/// The caller's own answer about a bill's comments (design 8.23.6), asked once per page in the browser and shared by every
/// thread on it, as <c>MyBillState</c> is for sides; and the moderators' answer for the bill. Never asked while the server
/// prerenders, so the page's HTML is the same for every reader. <see cref="Changed"/> tells the other threads after a member's
/// action (the first "Sutinku" anywhere changes how every "Sutinku" asks). A failed answer (refused, or lost on the network or
/// timed out: null, <see cref="Components.SharedRead"/>) is not kept, so the next thread asks again.
/// Whether the caller's name stands beside any "Sutinku" (<see cref="MyCommentsResponse.AgreedBefore"/>) is the account's, not the bill's,
/// and decides whether the next press asks first: after any of the caller's actions the answers about every bill are forgotten.
/// </summary>
public sealed class CommentState(ICommentsApi comments, ICommentModerationApi moderation, Components.PageScope page)
{
    private readonly Components.PageCache<MyCommentsResponse> mine = new();
    private readonly Components.PageCache<IReadOnlyList<QueueCommentResponse>> moderated = new();
    private int shownPage;

    /// <summary>How many times the caller's answers were forgotten after an action.</summary>
    private int forgotten;

    /// <summary>Raised after the caller wrote, deleted, agreed or took an agreement back, with the bill's number.</summary>
    public event Action<string>? Changed;

    /// <summary>Raised when a discussion was read again after the caller's action in it, for the other places that show something of it.</summary>
    public event Action<CommentsReread>? Reread;

    /// <summary>The caller's answer about the bill; one asked before an action of theirs and answered after it is asked again.</summary>
    public async Task<MyCommentsResponse?> MineAsync(string number)
    {
        while (true)
        {
            ForgetEarlierPage();
            var asked = forgotten;
            var answer = await mine.GetAsync(number, async () => (await comments.GetMineAsync(number)).Value);
            if (asked == forgotten)
            {
                return answer;
            }
        }
    }

    /// <summary>
    /// Takes the caller's "Sutinku" back. It may be their only one: what was known of any bill counts no longer from the moment it is
    /// sent, so a press elsewhere while it is on its way asks the server.
    /// </summary>
    public async Task<ApiResult> RemoveAgreementAsync(Guid commentId)
    {
        ForgetMine();
        try
        {
            return await comments.RemoveAgreementAsync(commentId);
        }
        finally
        {
            ForgetMine();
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
        ForgetMine();
        moderated.Remove(number);
        Changed?.Invoke(number);
    }

    /// <summary>
    /// Tells the other rows of the page what a discussion is now. Comments stand oldest first and as many are read as were shown, so one
    /// that was shown and is not there now has been deleted or hidden.
    /// </summary>
    public void Tell(CommentThreadResponse? before, CommentThreadResponse now)
    {
        ArgumentNullException.ThrowIfNull(now);
        Reread?.Invoke(new CommentsReread(now, (before?.Items ?? []).Select(c => c.Id).Except(now.Items.Select(c => c.Id)).ToHashSet()));
    }

    private void ForgetMine()
    {
        forgotten++;
        mine.Clear();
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

/// <param name="Thread">The discussion as it is now.</param>
/// <param name="Gone">The comments shown before that are not in it any more.</param>
public sealed record CommentsReread(CommentThreadResponse Thread, IReadOnlySet<Guid> Gone);
