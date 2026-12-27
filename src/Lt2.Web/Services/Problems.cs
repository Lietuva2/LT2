using Lt2.Api.Contracts;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Localization;

namespace Lt2.Web.Services;

/// <summary>Marker type for the Lithuanian problem texts in ProblemText.resx.</summary>
public sealed class ProblemText;

/// <summary>Turns module errors into RFC 9457 problems with Lithuanian messages and a stable <c>code</c>.</summary>
internal sealed class ErrorMapper(IStringLocalizer<ProblemText> l)
{
    public static int StatusOf(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Kind switch
        {
            ErrorKind.Validation => StatusCodes.Status400BadRequest,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict => StatusCodes.Status409Conflict,
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorKind.TooManyRequests => StatusCodes.Status429TooManyRequests,
            ErrorKind.Gone => StatusCodes.Status410Gone,
            _ => StatusCodes.Status400BadRequest,
        };
    }

    public ApiProblem ToProblem(Error error)
    {
        var status = StatusOf(error);
        var detail = MessageOf(error);

        // A form saved whole or not at all (design 8.28.5) names every refused field, each with its own reason.
        var errors = error.Refusals.Count > 0
            ? error.Refusals.GroupBy(r => r.Field ?? "").ToDictionary(g => g.Key, g => g.Select(MessageOf).ToArray())
            : error.Field is null ? null : new Dictionary<string, string[]> { [error.Field] = [detail] };
        return new ApiProblem
        {
            Status = status,
            Title = l[$"Title.{status}"],
            Detail = detail,
            Code = error.Code,
            Errors = errors,
        };
    }

    /// <summary>The error's message; a rule whose number is a setting says the number that holds now (for example a length).</summary>
    private string MessageOf(Error error)
    {
        var key = error.MessageKey ?? error.Code;
        return error.Numbers.Count > 0
            ? l[key, error.Numbers.Select(n => (object)Lt2.Web.Client.Display.Number(n)).ToArray()].Value
            : l[key].Value;
    }

    /// <summary>A handler's answer as an endpoint returns it: 200 with the value, or the error's problem.</summary>
    public IResult ToResult<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : ToResult(result.Error!);
    }

    public IResult ToResult(Error error)
    {
        var problem = ToProblem(error);
        var extensions = new Dictionary<string, object?> { ["code"] = problem.Code };
        if (problem.Errors is null)
        {
            return TypedResults.Problem(statusCode: problem.Status, title: problem.Title, detail: problem.Detail, extensions: extensions);
        }

        if (problem.Status == StatusCodes.Status400BadRequest)
        {
            return TypedResults.ValidationProblem(problem.Errors, detail: problem.Detail, title: problem.Title, extensions: extensions);
        }

        // A field's refusal that is not a validation (a writing restriction, an out-of-date consent): its own status, the field named.
        var details = new HttpValidationProblemDetails(problem.Errors) { Status = problem.Status, Title = problem.Title, Detail = problem.Detail };
        details.Extensions["code"] = problem.Code;
        return TypedResults.Problem(details);
    }

    public IResult ValidationFailed(IDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(
            errors,
            detail: l["validation"],
            title: l["Title.400"],
            extensions: new Dictionary<string, object?> { ["code"] = "validation" });

    /// <summary>The answer of <see cref="ValidationFailed"/> as a server-side client returns it.</summary>
    public ApiProblem ValidationProblem(IReadOnlyDictionary<string, string[]> errors) => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title = l["Title.400"],
        Detail = l["validation"],
        Code = "validation",
        Errors = errors,
    };
}

/// <summary>Writes a problem body for API responses that would otherwise be empty (401, 403, 404, 405).</summary>
internal static class ProblemStatusPages
{
    public static async Task WriteAsync(StatusCodeContext context)
    {
        var http = context.HttpContext;
        if (!http.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var l = http.RequestServices.GetRequiredService<IStringLocalizer<ProblemText>>();
        var status = http.Response.StatusCode;
        var code = status switch
        {
            StatusCodes.Status401Unauthorized => "auth.required",
            StatusCodes.Status403Forbidden => "forbidden",
            StatusCodes.Status404NotFound => "not-found",
            _ => "http." + status,
        };
        await TypedResults.Problem(
                statusCode: status,
                title: l[$"Title.{status}"],
                detail: l[code],
                extensions: new Dictionary<string, object?> { ["code"] = code })
            .ExecuteAsync(http);
    }
}

/// <summary>Readiness: the database answers.</summary>
internal sealed class DatabaseHealthCheck(Npgsql.NpgsqlDataSource dataSource) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy();
        }
        catch (Npgsql.NpgsqlException ex)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("Database unavailable", ex);
        }
    }
}

/// <summary>
/// Whether emails go (design 9.4), for an outside monitor: an alert about email cannot be an email of ours. Not part of readiness: the
/// site serves its pages while emails wait.
/// </summary>
internal sealed class EmailHealthCheck(Lt2.Notifications.IOutboxHealth outbox) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public const string Name = "email";

    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var stopped = await outbox.StoppedAsync(cancellationToken);
        return stopped.Count == 0
            ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(EmailAlertCodes.Ok)
            : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy(string.Join(' ', stopped));
    }

    /// <summary>The words alone, as plain text; of an outbox that could not be read only that, never the error's text.</summary>
    public static Task WriteAsync(HttpContext http, Microsoft.Extensions.Diagnostics.HealthChecks.HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(report);
        var entry = report.Entries[Name];
        http.Response.ContentType = "text/plain; charset=utf-8";
        return http.Response.WriteAsync(entry.Exception is null && entry.Description is { } words ? words : EmailAlertCodes.Unknown, http.RequestAborted);
    }
}
