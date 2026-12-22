using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament;
using Lt2.Web.Endpoints.Moderation;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// Design 8.29.4: a debate's summaries, for a moderator or an administrator in a staff-passkey session.
/// <c>GET /api/v1/moderation/votes/{id}/debate</c> is the debate of the vote's agenda item with the sitting's page on lrs.lt
/// (404 <c>debate.none</c> when nobody spoke); <c>PUT</c> saves every speaker's summary at once (an AI agent ticks
/// <c>writtenByAi</c>); <c>DELETE</c> removes them. <c>GET /api/v1/moderation/debates</c> is "Kalbos be santraukų". Each write is
/// audited with the vote and the source, never the text.
/// </summary>
internal static class DebateEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.VoteDebate), GetAsync)
            .WithName("GetVoteDebate")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces<DebateModerationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut(ApiEndpoints.Relative(ParliamentRoutes.VoteDebate), SaveAsync)
            .WithName("SaveVoteDebate")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .WithValidation<DebateSaveRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete(ApiEndpoints.Relative(ParliamentRoutes.VoteDebate), RemoveAsync)
            .WithName("RemoveVoteDebate")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.Debates), QueueAsync)
            .WithName("GetDebatesWithoutSummaries")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces<DebateQueueResponse>();
    }

    private static async Task<IResult> GetAsync(long id, DebateReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await reads.StateAsync(id, cancellationToken));

    private static Task<IResult> SaveAsync(long id, DebateSaveRequest request, HttpContext context, IDebateSummaries debates, CancellationToken cancellationToken) =>
        ModeratorEndpoint.ActAsync(context, m => debates.SaveAsync(
            id, request.StenogramUrl, request.Speakers.Select(s => new DebateSpeakerSummary(s.Key, s.Motive, s.Text, s.Reply, s.RepliedBy)).ToList(), request.WrittenByAi, m, cancellationToken));

    private static Task<IResult> RemoveAsync(long id, HttpContext context, IDebateSummaries debates, CancellationToken cancellationToken) =>
        ModeratorEndpoint.ActAsync(context, m => debates.RemoveAsync(id, m, cancellationToken));

    private static async Task<IResult> QueueAsync(DebateReads reads, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await reads.QueueAsync(cancellationToken));
}
