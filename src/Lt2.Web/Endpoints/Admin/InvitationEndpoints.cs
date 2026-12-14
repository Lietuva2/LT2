using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Me;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Admin;

/// <summary>
/// <c>GET /api/v1/admin/invitations?days=</c> (numbers per day, per code and per level; never who invited whom), <c>POST
/// /api/v1/admin/invitations/find</c> (the same with one code found, the code in the body so that no address or log holds it)
/// and <c>POST /api/v1/admin/invitations/{id}/switch-off|switch-on</c> (with a statement; audited). An administrator
/// in a staff-passkey session (design 6.2).
/// </summary>
internal static class InvitationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(ApiRoutes.Admin.Invitations), async (int? days, AdminReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
                errors.ToResult(await reads.InvitationStatsAsync(days, null, cancellationToken)))
            .WithName("GetInvitationStats")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .Produces<InvitationStatsResponse>();

        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Admin.FindInvitation), async (InvitationFindRequest request, AdminReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
                errors.ToResult(await reads.InvitationStatsAsync(null, request.Code, cancellationToken)))
            .WithName("FindInvitation")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<InvitationFindRequest>()
            .Produces<InvitationStatsResponse>();

        foreach (var (route, on) in new[] { (ApiRoutes.Admin.SwitchOffInvitation, false), (ApiRoutes.Admin.SwitchOnInvitation, true) })
        {
            api.MapPost(ApiEndpoints.Relative(route), async (Guid id, StatementRequest request, ClaimsPrincipal user, HttpContext context, IInvitations invitations, IpHasher ipHasher, ErrorMapper errors, CancellationToken cancellationToken) =>
                {
                    var result = await invitations.SwitchAsync(id, on, request.Statement, user.UserId()!.Value, Roles.Administrator, ipHasher.Hash(context), cancellationToken);
                    return result.IsSuccess ? Results.NoContent() : errors.ToResult(result.Error!);
                })
                .WithName(on ? "SwitchOnInvitation" : "SwitchOffInvitation")
                .WithTags("Admin")
                .RequireAuthorization(Policies.Administrator)
                .WithValidation<StatementRequest>()
                .Produces(StatusCodes.Status204NoContent)
                .ProducesProblem(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
