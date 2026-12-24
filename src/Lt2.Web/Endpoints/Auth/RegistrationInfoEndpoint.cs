using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Auth;

/// <summary>
/// <c>GET /api/v1/auth/registration</c>: whether registering needs an invitation now (design 6.2,
/// <c>Registration:RequireInvitation</c>), the same for everyone. The registration form asks for a code only then.
/// </summary>
internal static class RegistrationInfoEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet(ApiEndpoints.Relative(ApiRoutes.Auth.Registration), HandleAsync)
            .WithName("GetRegistration")
            .WithTags("Auth");

    private static async Task<Ok<RegistrationInfoResponse>> HandleAsync(AuthReads reads, CancellationToken cancellationToken) =>
        TypedResults.Ok(await reads.RegistrationAsync(cancellationToken));
}
