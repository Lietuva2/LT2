using Lt2.Api.Contracts;
using Lt2.SharedKernel;

namespace Lt2.Web.Services;

/// <summary>The server-side clients' shared answers: a handler's <c>Result</c> as an <c>ApiResult</c> (design 3.1).</summary>
internal static class Mapping
{
    public static ApiResult ToApiResult(this ErrorMapper errors, Result<Unit> result) =>
        result.IsSuccess ? ApiResult.Ok() : ApiResult.Fail(errors.ToProblem(result.Error!));

    /// <summary>A handler's answer as a server-side client returns it: the value, or the problem the endpoint would answer.</summary>
    public static ApiResult<T> ToApiResult<T>(this ErrorMapper errors, Result<T> result) => errors.ToApiResult(result, x => x);

    public static ApiResult<TOut> ToApiResult<TIn, TOut>(this ErrorMapper errors, Result<TIn> result, Func<TIn, TOut> map) =>
        result.IsSuccess ? ApiResult<TOut>.Ok(map(result.Value)) : ApiResult<TOut>.Fail(errors.ToProblem(result.Error!));
}
