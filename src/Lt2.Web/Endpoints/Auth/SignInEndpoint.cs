using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Auth;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Auth;

/// <summary>
/// <c>POST /api/v1/auth/sign-in</c>: email and the six-digit code; sets the session cookie of a new session on success and
/// answers whether the browser was signed in to another account, whose session ended (design 6.2, owner 2026-11-17).
/// </summary>
internal static class SignInEndpoint
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Auth.SignIn), HandleAsync)
            .WithName("SignInWithCode")
            .WithTags("Auth")
            .WithValidation<SignInRequest>()
            .RequireRateLimiting(RateLimitPolicies.SignIn)
            .Produces<SignInResponse>();

    private static async Task<IResult> HandleAsync(
        SignInRequest request, ClaimsPrincipal user, AuthWrites writes, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await writes.SignInAsync(request, user, cancellationToken));
}
