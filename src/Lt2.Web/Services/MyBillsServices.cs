using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Appeals;
using Lt2.Notifications;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The caller's own side and follow for the bills a page shows (design 8.7), composed by the host from the Appeals module
/// (the person's own sides, one read), the Notifications module (the bills they follow, one read) and the Identity module
/// through <see cref="IParticipants"/> (whether they gave the positions consent, so the front page's rows know whether to
/// ask for it, and whether it is an MP's own account, which takes no side: design 8.5.4). Nothing about anyone else; never cached anywhere (the answer is under <c>/api</c>, which says <c>no-store</c>).
/// It is the one handler of <c>GET /me/bills</c> (<c>MyBillsEndpoint</c> and <see cref="ServerMyBillsApi"/> call it), which
/// applies the members' policy to the current request itself (<c>auth.required</c>, <c>forbidden</c>); "seen" is the endpoint's write.
/// </summary>
internal sealed class MyBillsReads(IAppealsModule appeals, IFollows follows, IParticipants participants, IBillNews news, INewsFeed feed, TimeProvider clock, IHttpContextAccessor accessor)
{
    public async Task<Result<MyBillsResponse>> ReadAsync(IReadOnlyList<string> numbers, CancellationToken ct)
    {
        var userId = accessor.HttpContext?.User.UserId();
        if (userId is null)
        {
            return Error.Unauthorized("auth.required");
        }

        if (!await ServerStaff.IsAllowedAsync(accessor, Lt2.Web.Security.Policies.Member))
        {
            return Error.Forbidden("forbidden");
        }

        return await ReadAsync(userId.Value, numbers, ct);
    }

    private async Task<MyBillsResponse> ReadAsync(Guid userId, IReadOnlyList<string> numbers, CancellationToken ct)
    {
        var asked = numbers.Select(n => n.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
        var sides = await appeals.MySidesAsync(userId, numbers, ct);
        var followed = await follows.FollowedBillsAsync(userId, ct);
        var facts = await participants.FindAsync(userId, ct);
        var consent = facts?.HasPositionConsent == true;

        // Design 8.11.8: what is new on the asked bills the person follows, and has not stood on their screen, in one read.
        var since = asked.Where(followed.ContainsKey).ToDictionary(n => n, n => followed[n], StringComparer.Ordinal);
        var counts = since.Count == 0 ? new Dictionary<string, BillNewsCounts>() : await news.CountsAsync(userId, since, await feed.SeenTextsAsync(userId, ct), ct);
        var rows = new List<MyBillResponse>();
        foreach (var number in asked)
        {
            var side = sides.GetValueOrDefault(number);
            var following = followed.ContainsKey(number);
            if (side is not null || following)
            {
                rows.Add(new MyBillResponse(number, side, following, Map(counts.GetValueOrDefault(number))));
            }
        }

        return new MyBillsResponse(rows, consent, facts?.IsMpAccount == true, facts?.OlderPositionConsent == true);
    }

    /// <summary>
    /// The person opened the bill's page (design 8.11.8): on a followed bill the texts new to them are answered by id, and with none the moment
    /// is kept, so what has not stood on the screen stays new; on another bill nothing is kept. On either the page is told which texts to watch for
    /// having been seen (8.35.4): the new ones and those in the person's news.
    /// </summary>
    public async Task<BillSeenResponse> SeenAsync(Guid userId, string number, CancellationToken ct)
    {
        // Before the reads: what is written during them is new the next time.
        var now = clock.GetUtcNow();
        var inNews = (await feed.UnseenTextsOnAsync(userId, number, ct)).ToDictionary(t => t.Id);
        if (!(await follows.FollowedBillsAsync(userId, ct)).TryGetValue(number.Trim().ToUpperInvariant(), out var since))
        {
            return BillSeenResponse.NotFollowing with { Watch = inNews.Values.Select(Watched).ToList() };
        }

        var found = await news.OnBillAsync(userId, number, since, await feed.SeenTextsAsync(userId, ct), ct);
        if (!found.Any)
        {
            await follows.SeenBillAsync(userId, number, now, ct);
        }

        var fresh = found.Reasons.Concat(found.Comments.Select(c => c.Id)).Concat(found.Statements).Concat(found.Responses);
        return new BillSeenResponse(
            true,
            since,
            found.Reasons,
            found.Comments.Select(c => new NewCommentResponse(c.Id, c.TargetKind, c.TargetId)).ToList(),
            found.Statements,
            found.Responses)
        {
            Watch = fresh.Union(inNews.Keys).Select(id => Watched(inNews.GetValueOrDefault(id) ?? UnseenText.Of(id, found.Revisions.TryGetValue(id, out var revision) ? revision : null))).ToList(),
        };
    }

    private static WatchedTextResponse Watched(UnseenText text) => new(text.Id, text.Codes, text.Revision);

    /// <summary>The counts as the lists show them; null when nothing is new.</summary>
    public static BillNewsCountsResponse? Map(BillNewsCounts? counts) =>
        counts is { Any: true } c ? new BillNewsCountsResponse(c.Reasons, c.Comments, c.Statements, c.Responses) : null;
}

/// <summary>
/// Server-side <see cref="IMyBillsApi"/>. The front page's member island asks only in the browser, so this answers only a
/// component that asks on the server by mistake: through <see cref="MyBillsReads"/>, after the endpoint's validator of the
/// query (its refusal named by the query parameter, <c>numbers</c>, as the endpoint names it).
/// </summary>
internal sealed class ServerMyBillsApi(MyBillsReads reads, FluentValidation.IValidator<MyBillsQuery> validator, ErrorMapper errors) : IMyBillsApi
{
    public async Task<ApiResult<MyBillsResponse>> GetAsync(MyBillsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var checkedQuery = await validator.ValidateAsync(query, cancellationToken);
        return checkedQuery.IsValid
            ? errors.ToApiResult(await reads.ReadAsync(query.Numbers, cancellationToken))
            : ApiResult<MyBillsResponse>.Fail(errors.ValidationProblem(MyBillsQueryRefusal.Of(checkedQuery)));
    }
}

/// <summary>The query's refusal as <c>GET /me/bills</c> names it: every error is about the one query parameter.</summary>
internal static class MyBillsQueryRefusal
{
    public static Dictionary<string, string[]> Of(FluentValidation.Results.ValidationResult result) =>
        new() { ["numbers"] = result.Errors.Select(e => e.ErrorMessage).Distinct().ToArray() };
}
