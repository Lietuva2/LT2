using Lt2.SharedKernel;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints;

/// <summary>A handler's answer to a write that returns nothing, as the account endpoints (Auth, Me) answer it over HTTP.</summary>
internal static class AccountAnswers
{
    /// <summary>204, or the error's problem.</summary>
    public static IResult NoContent(ErrorMapper errors, Result<Unit> result) =>
        result.IsSuccess ? TypedResults.NoContent() : errors.ToResult(result.Error!);

    /// <summary>202 (a code is on its way, or would be), or the error's problem.</summary>
    public static IResult Accepted(ErrorMapper errors, Result<Unit> result) =>
        result.IsSuccess ? TypedResults.StatusCode(StatusCodes.Status202Accepted) : errors.ToResult(result.Error!);

    /// <summary>200 with the module's WebAuthn options, already JSON, as they are; or the error's problem.</summary>
    public static IResult Json(ErrorMapper errors, Result<string> result) =>
        result.IsSuccess ? TypedResults.Content(result.Value, "application/json") : errors.ToResult(result.Error!);
}
