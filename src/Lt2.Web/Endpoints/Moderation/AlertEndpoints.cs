using System.Security.Claims;
using Lt2.Api.Contracts.Alerts;
using Lt2.Identity;
using Lt2.Notifications;
using Lt2.SharedKernel;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Moderation;

/// <summary>
/// The site's alerts for moderators and administrators, each for themselves (design 9.4): <c>GET</c> and <c>PUT
/// /api/v1/moderation/alerts</c> (what each alert says, one's own choice) and <c>POST …/test</c> (a test email to oneself).
/// </summary>
internal static class AlertEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(AlertRoutes.Alerts), async (AlertReads reads, ErrorMapper errors, CancellationToken ct) =>
                errors.ToResult(await reads.GetAsync(ct)))
            .WithName("GetAlerts").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .Produces<AlertsResponse>();

        api.MapPut(ApiEndpoints.Relative(AlertRoutes.Alerts), (ChooseAlertsRequest request, HttpContext context, IAlertChoices alerts, CancellationToken ct) =>
                ModeratorEndpoint.ActAsync(context, person => alerts.ChooseAsync(request.Kinds, person, ct)))
            .WithName("ChooseAlerts").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .WithValidation<ChooseAlertsRequest>()
            .WithMetadata(ChangesNoPage.Instance)
            .Produces(StatusCodes.Status204NoContent);

        api.MapPost(ApiEndpoints.Relative(AlertRoutes.Test), (HttpContext context, IAlertChoices alerts, CancellationToken ct) =>
                ModeratorEndpoint.ActAsync(context, person => alerts.TestAsync(person.UserId, ct)))
            .WithName("TestAlerts").WithTags("Moderation").RequireAuthorization(Policies.Moderator)
            .WithMetadata(ChangesNoPage.Instance)
            .Produces(StatusCodes.Status204NoContent);
    }
}
