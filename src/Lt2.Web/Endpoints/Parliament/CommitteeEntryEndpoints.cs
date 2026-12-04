using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Web.Endpoints.Moderation;
using Lt2.Web.Security;
using Lt2.Web.Services;

namespace Lt2.Web.Endpoints.Parliament;

/// <summary>
/// Design 8.32.2 and 8.32.3, for a moderator or an administrator in a staff-passkey session: <c>GET /api/v1/moderation/committees</c>
/// lists the committees, the entered committee days from 7 days back and the latest conclusions; <c>POST …/committees/preview</c>
/// says what saving a committee day's lines would do; <c>PUT …/committees/{committee}/{day}</c> applies them as that committee
/// day's whole list, audited (<c>committee-agenda.entered</c>); <c>PUT …/committees/conclusion</c> stores a main committee's
/// conclusion, audited (<c>committee-conclusion.entered</c>). Refusals: <see cref="CommitteeWorkProblems"/> (400).
/// </summary>
internal static class CommitteeEntryEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet(ApiEndpoints.Relative(ParliamentRoutes.CommitteeWork), GetAsync)
            .WithName("GetCommitteeWork")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .Produces<CommitteeWorkResponse>();

        api.MapPost(ApiEndpoints.Relative(ParliamentRoutes.CommitteeEntryPreview), PreviewAsync)
            .WithName("PreviewCommitteeEntry")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .WithValidation<CommitteeEntryPreviewRequest>()
            .Produces<CommitteeEntryResponse>();

        api.MapPut(ApiEndpoints.Relative(ParliamentRoutes.CommitteeConclusion), SaveConclusionAsync)
            .WithName("SaveCommitteeConclusion")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .WithValidation<CommitteeConclusionRequest>()
            .Produces<CommitteeConclusionResponse>();

        api.MapPut(ApiEndpoints.Relative(ParliamentRoutes.CommitteeEntryDay), SaveAsync)
            .WithName("SaveCommitteeEntry")
            .WithTags("Moderation")
            .RequireAuthorization(Policies.Moderator)
            .WithValidation<CommitteeEntryRequest>()
            .Produces<CommitteeEntryResponse>();
    }

    private static async Task<IResult> GetAsync(CommitteeEntryWrites writes, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await writes.GetAsync(cancellationToken));

    private static async Task<IResult> PreviewAsync(CommitteeEntryPreviewRequest request, CommitteeEntryWrites writes, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await writes.PreviewAsync(request, cancellationToken));

    private static async Task<IResult> SaveAsync(
        string committee, string day, CommitteeEntryRequest request, HttpContext context, CommitteeEntryWrites writes, ErrorMapper errors, CancellationToken cancellationToken)
    {
        if (!AgendaEntryWrites.TryDay(day, out var date))
        {
            return errors.ToResult(Error.Validation(CommitteeWorkProblems.Day, "day"));
        }

        return errors.ToResult(await writes.SaveAsync(committee, date, request, await ModeratorEndpoint.ModeratorAsync(context), cancellationToken));
    }

    private static async Task<IResult> SaveConclusionAsync(
        CommitteeConclusionRequest request, HttpContext context, CommitteeEntryWrites writes, ErrorMapper errors, CancellationToken cancellationToken) =>
        errors.ToResult(await writes.SaveConclusionAsync(request, await ModeratorEndpoint.ModeratorAsync(context), cancellationToken));
}
