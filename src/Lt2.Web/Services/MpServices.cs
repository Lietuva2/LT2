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
/// The handler of the MP account's reads (design 8.5.4), the one place each is written: <c>Endpoints/Mps</c> and
/// <see cref="ServerMpApi"/> both call it. It applies the members' policy to the current request itself (<c>auth.required</c>
/// without a session, <c>forbidden</c> without the policy); over HTTP the endpoint's <c>RequireAuthorization</c> answers first.
/// </summary>
internal sealed class MpReads(IPoliticians politicians, IHttpContextAccessor accessor)
{
    /// <summary>The office of the MP the account speaks for (design 8.5.4).</summary>
    public async Task<Result<MpOfficeResponse>> OfficeAsync(CancellationToken ct)
    {
        if (accessor.HttpContext?.User is not { } user || user.UserId() is null)
        {
            return Error.Unauthorized("auth.required");
        }

        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Member))
        {
            return Error.Forbidden("forbidden");
        }

        var office = await politicians.OfficeAsync(user, ct);
        return office.IsSuccess ? MpMapping.Map(office.Value) : office.Error!;
    }
}

/// <summary>
/// <see cref="IMpApi"/> in-process, for components rendered on the server: the office through <see cref="MpReads"/>. Every
/// write is sent by the browser over HTTP (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerMpApi(MpReads reads, ErrorMapper errors) : IMpApi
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
        errors.ToApiResult(await reads.OfficeAsync(cancellationToken));

    public Task<ApiResult<MpOfficeInvitationResponse>> InviteOfficeMemberAsync(MpOfficeInvitationRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult> RemoveOfficeMemberAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();

    public Task<ApiResult<MpLinkResponse>> AcceptOfficeInvitationAsync(MpOfficeAcceptanceRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<IMpApi>();
}
