using System.Threading.RateLimiting;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Feedback;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// Ten feedback items a day per account (design 8.10), counted in this process's memory only: no table holds the count,
/// so an unlinked item gets no link to its author through it. Shared by the API endpoint and the server-rendered form.
/// </summary>
internal sealed class FeedbackLimiter : IDisposable
{
    public const int PerDay = 10;

    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(user =>
        RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PerDay,
            Window = TimeSpan.FromDays(1),
            QueueLimit = 0,
        }));

    public bool TryTake(Guid userId)
    {
        using var lease = _limiter.AttemptAcquire(userId);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>
/// The handler of feedback (design 8.10), the one place each operation the server runs is written: <c>FeedbackEndpoints</c> and
/// <see cref="ServerFeedbackApi"/> call it. Sending is the daily limit, then the module (the endpoint and the server-rendered
/// form alike, each after the endpoint's checks); the staff's list applies the moderators' policy to the current request
/// itself (<c>forbidden</c>), and over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class FeedbackReads(IFeedback feedback, FeedbackLimiter limiter, IHttpContextAccessor accessor)
{
    public async Task<Result<Unit>> SendAsync(Guid userId, FeedbackRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!limiter.TryTake(userId))
        {
            return Error.Conflict("feedback.limit");
        }

        return await feedback.SendAsync(userId, new NewFeedback(request.Text, request.Kind, request.PagePath, request.Browser, request.MayReply), ct);
    }

    public async Task<Result<IReadOnlyList<FeedbackItemResponse>>> ListAsync(string? kind, string? status, CancellationToken ct) =>
        await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator)
            ? Result<IReadOnlyList<FeedbackItemResponse>>.Success((await feedback.ListAsync(kind, status, ct)).Select(Map).ToList())
            : Error.Forbidden("forbidden");

    public static FeedbackItemResponse Map(FeedbackInfo f) => new(
        f.Id, f.Kind, f.Text, f.Status, f.Note, f.PagePath, f.Browser, f.CreatedOn, f.Linked, f.DisplayName,
        f.Replies.Select(r => new FeedbackReplyResponse(r.At, r.Text)).ToList());
}

/// <summary>
/// Server-side <see cref="IFeedbackApi"/>: the server-rendered form sends here (design 8.10), and the prerendered staff page
/// reads here, both through <see cref="FeedbackReads"/>. The form's write has the endpoint's checks in the endpoint's order
/// (the terms of use, <see cref="Policies.Member"/>, the shared validator); the staff's writes are sent by the browser over HTTP.
/// </summary>
internal sealed class ServerFeedbackApi(FeedbackReads reads, IHttpContextAccessor accessor, ErrorMapper errors) : IFeedbackApi
{
    public async Task<ApiResult> SendAsync(FeedbackRequest request, CancellationToken cancellationToken = default)
    {
        var http = accessor.HttpContext;

        // Design 8.22.2: the server-rendered form does not pass through the API's TermsGate, so it asks the same question.
        if (http?.User is { Identity.IsAuthenticated: true } user && await Identity.TermsRequiredAsync(user, cancellationToken))
        {
            return ApiResult.Fail(errors.ToProblem(Error.Forbidden(TermsOfUse.RequiredCode)));
        }

        if (await ServerWrites.RefusalAsync(http, Policies.Member, request, errors, cancellationToken) is { } refused)
        {
            return ApiResult.Fail(refused);
        }

        return errors.ToApiResult(await reads.SendAsync(http!.User.UserId()!.Value, request, cancellationToken));
    }

    public async Task<ApiResult<IReadOnlyList<FeedbackItemResponse>>> ListAsync(string? kind = null, string? status = null, CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await reads.ListAsync(kind, status, cancellationToken));

    public Task<ApiResult> UpdateAsync(Guid id, FeedbackUpdateRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFeedbackApi>();

    public Task<ApiResult> ReplyAsync(Guid id, FeedbackReplyRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IFeedbackApi>();

    /// <summary>Asked only with a request.</summary>
    private IIdentityModule Identity => accessor.HttpContext!.RequestServices.GetRequiredService<IIdentityModule>();
}
