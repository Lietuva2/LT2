using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Me;
using Lt2.Identity;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>
/// The handler of confirming one's identity (design 6.2), called by <c>IdentityConfirmationEndpoints</c> and, for the read, by
/// <see cref="ServerIdentityConfirmationApi"/>. The address the provider returns to is this site's own (<c>Site:Address</c>, else the
/// request's host).
/// </summary>
internal sealed class IdentityConfirmations(IIdentityConfirmation identity, IRepresentatives representatives, IHttpContextAccessor accessor, IConfiguration configuration)
{
    public async Task<Result<IdentityConfirmationResponse>> MineAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var mine = await identity.MineAsync(user, ct);
        if (!mine.IsSuccess)
        {
            return mine.Error!;
        }

        var standing = await representatives.StandingAsync(user, ct);
        return new IdentityConfirmationResponse(mine.Value.Offered, mine.Value.ConfirmedAt, mine.Value.Invented, mine.Value.ByAdministrator)
        {
            OnlyByAdministrator = mine.Value.OnlyByAdministrator,
            Counting = mine.Value.Counting,
            RepresentativesFrom = standing.From,
            RepresentativeRefusal = standing.Refusal,
        };
    }

    public async Task<Result<IdentityStartResponse>> StartAsync(IdentityStartRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = await identity.StartAsync(user, request.Purpose, ReturnAddress(), ct);
        return started.IsSuccess ? new IdentityStartResponse(started.Value.AbsoluteUri) : started.Error!;
    }

    public async Task<Result<IdentityCompleteResponse>> CompleteAsync(IdentityCompleteRequest request, ClaimsPrincipal user, string? ipHash, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var completed = await identity.CompleteAsync(user, request.State, request.Code, ReturnAddress(), ipHash, ct);
        return completed.IsSuccess ? new IdentityCompleteResponse(completed.Value) : completed.Error!;
    }

    public Task<Result<Unit>> UsePasskeyCodeAsync(IdentityPasskeyCodeRequest request, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return identity.UsePasskeyCodeAsync(user, request.Code, ct);
    }

    public Task<Result<Unit>> RemoveAsync(ClaimsPrincipal user, string? ipHash, CancellationToken ct) => identity.RemoveAsync(user, ipHash, ct);

    private string ReturnAddress()
    {
        var site = SiteLinks.IsValid(configuration["Site:Address"]) && !string.IsNullOrWhiteSpace(configuration["Site:Address"])
            ? configuration["Site:Address"]
            : accessor.HttpContext is { } http ? "https://" + http.Request.Host.Value : null;
        return SiteLinks.Absolute(site, IdentityRoutes.ReturnPage);
    }
}

/// <summary>Server-side <see cref="IIdentityConfirmationApi"/> for the island the server prerenders: the read; the browser sends the writes.</summary>
internal sealed class ServerIdentityConfirmationApi(IdentityConfirmations identity, IHttpContextAccessor accessor, ErrorMapper errors) : IIdentityConfirmationApi
{
    public async Task<ApiResult<IdentityConfirmationResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await identity.MineAsync(accessor.HttpContext?.User ?? new ClaimsPrincipal(), cancellationToken));

    public Task<ApiResult<IdentityStartResponse>> StartAsync(IdentityStartRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IIdentityConfirmationApi>();

    public Task<ApiResult<IdentityCompleteResponse>> CompleteAsync(IdentityCompleteRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IIdentityConfirmationApi>();

    public Task<ApiResult> UsePasskeyCodeAsync(IdentityPasskeyCodeRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IIdentityConfirmationApi>();

    public Task<ApiResult> RemoveAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IIdentityConfirmationApi>();
}
