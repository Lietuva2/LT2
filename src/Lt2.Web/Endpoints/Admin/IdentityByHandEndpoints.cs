using System.Security.Claims;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Admin;
using Lt2.Identity;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Admin;

/// <summary>
/// Confirming a person's identity by hand (design 6.2), administrators only, in a staff-passkey session with a fresh passkey
/// confirmation: <c>POST /api/v1/admin/accounts/identity/confirm</c> with the account's address and the personal code from the
/// document, and <c>.../remove</c>, which takes back only what an administrator confirmed; both are emailed to the person. And
/// <c>.../passkey-code</c>: a one-time code with which the account's confirmed person, their document seen again, replaces a lost
/// passkey. The address and the personal code travel in the body and are kept nowhere; every action is audited.
/// </summary>
internal static class IdentityByHandEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Admin.ConfirmIdentity), (ConfirmIdentityRequest request, ClaimsPrincipal user, HttpContext context, IIdentityModule identity,
                IIdentityConfirmation confirmation, IpHasher ipHasher, ErrorMapper errors, CancellationToken cancellationToken) =>
                AccountLockEndpoints.ActAsync(user, context, identity, ipHasher, errors, administrator =>
                    confirmation.ConfirmByHandAsync(request.Email, request.PersonalCode, administrator, cancellationToken), cancellationToken))
            .WithName("ConfirmIdentityByHand")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<ConfirmIdentityRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Admin.RemoveIdentity), (RemoveIdentityRequest request, ClaimsPrincipal user, HttpContext context, IIdentityModule identity,
                IIdentityConfirmation confirmation, IpHasher ipHasher, ErrorMapper errors, CancellationToken cancellationToken) =>
                AccountLockEndpoints.ActAsync(user, context, identity, ipHasher, errors, administrator =>
                    confirmation.RemoveByHandAsync(request.Email, administrator, cancellationToken), cancellationToken))
            .WithName("RemoveIdentityByHand")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<RemoveIdentityRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost(ApiEndpoints.Relative(ApiRoutes.Admin.PasskeyCode), PasskeyCodeAsync)
            .WithName("CreatePasskeyCode")
            .WithTags("Admin")
            .RequireAuthorization(Policies.Administrator)
            .WithValidation<PasskeyCodeRequest>()
            .Produces<PasskeyCodeResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> PasskeyCodeAsync(
        PasskeyCodeRequest request, ClaimsPrincipal user, HttpContext context, IIdentityModule identity, IIdentityConfirmation confirmation, IpHasher ipHasher,
        ErrorMapper errors, CancellationToken cancellationToken)
    {
        if (await FreshConfirmation.RequireAsync(identity, user, errors, cancellationToken) is { } refused)
        {
            return refused;
        }

        var made = await confirmation.PasskeyCodeByHandAsync(
            request.Email, request.PersonalCode, new StaffActor(user.UserId()!.Value, Roles.Administrator, ipHasher.Hash(context)), cancellationToken);
        return made.IsSuccess ? TypedResults.Ok(new PasskeyCodeResponse(made.Value)) : errors.ToResult(made.Error!);
    }
}
