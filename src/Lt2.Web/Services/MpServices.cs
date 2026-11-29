using Lt2.SharedKernel;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Mps;
using Lt2.Identity;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>Hand-written mapping of the Identity module's MP link to the API contracts (design 8.5).</summary>
internal static class MpMapping
{
    public static MpLinkResponse Map(MpLinkState link) => new(link.Slug, link.FirstName, link.LastName, link.Part, link.MayWrite);

    public static MpOfferResponse Map(MpOffer offer) => new(offer.Slug, offer.FirstName, offer.LastName);

    public static MpOfficeResponse Map(MpOffice office) =>
        new(office.Members.Select(m => new MpOfficeMemberResponse(m.Id, m.DisplayName, m.Since)).ToList(), office.Limit);

    public static MpOfficeInvitationResponse Map(OfficeInvitation invitation) =>
        new(MpRoutes.OfficeInvitationPath(invitation.Token), invitation.ExpiresAt, invitation.Token, invitation.Emailed);
}

/// <summary>
/// <see cref="IMpApi"/> in-process, for components rendered on the server: the office as the module reads it. Every write is
/// sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerMpApi(IPoliticians politicians, IHttpContextAccessor accessor, ErrorMapper errors) : IMpApi
{
    public Task<ApiResult> ClaimAsync(string slug, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult<MpLinkResponse>> TakeOverAsync(MpTakeoverRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult<Lt2.Api.Contracts.Auth.SignInResponse>> SignInWithRegistrationLinkAsync(MpRegistrationSignInRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult> EndAsync(CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public async Task<ApiResult<MpOfficeResponse>> GetOfficeAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await politicians.OfficeAsync(User, cancellationToken), MpMapping.Map);

    public Task<ApiResult<MpOfficeInvitationResponse>> InviteOfficeMemberAsync(MpOfficeInvitationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult> RemoveOfficeMemberAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult<MpLinkResponse>> AcceptOfficeInvitationAsync(MpOfficeAcceptanceRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    private System.Security.Claims.ClaimsPrincipal User => accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
}
