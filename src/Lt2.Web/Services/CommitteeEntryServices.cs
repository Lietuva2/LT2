using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Parliament;
using Lt2.Identity;
using Lt2.Parliament;
using Lt2.SharedKernel;
using Lt2.Web.Security;

namespace Lt2.Web.Services;

/// <summary>
/// Design 8.32.2 and 8.32.3: the handler of the committee entry's operations over <see cref="ICommitteeWork"/>, called by the
/// endpoints and, for the list, by the server-side <see cref="ICommitteeEntryApi"/>, which applies the moderators' policy to the
/// current request itself. A save that created bills makes the search copy of the bills current at once, as the plenary entry's
/// (<see cref="AgendaEntryWrites"/>).
/// </summary>
internal sealed class CommitteeEntryWrites(
    ICommitteeWork work, Lt2.Appeals.IBillCards billCards, IHttpContextAccessor accessor, ILogger<CommitteeEntryWrites> logger)
{
    /// <summary>The conclusions listed under the form.</summary>
    public const int ConclusionsListed = 20;

    public async Task<Result<CommitteeWorkResponse>> GetAsync(CancellationToken ct)
    {
        if (!await ServerStaff.IsAllowedAsync(accessor, Policies.Moderator))
        {
            return Error.Forbidden("forbidden");
        }

        var committees = await work.CommitteesAsync(ct);
        var days = await work.EnteredDaysAsync(ct);
        var conclusions = await work.LatestConclusionsAsync(ConclusionsListed, ct);
        return new CommitteeWorkResponse(
            committees.Select(Ref).ToList(),
            days.Select(d => new CommitteeEntryDayResponse(Ref(d.Committee), d.Day, d.Bills, d.LastSaved, d.SourceUrl)).ToList(),
            conclusions.Select(Map).ToList());
    }

    public async Task<Result<CommitteeEntryResponse>> PreviewAsync(CommitteeEntryPreviewRequest request, CancellationToken ct)
    {
        var result = await work.PreviewAsync(request.Committee, request.Day, request.SourceUrl, request.Lines, ct);
        return result.IsSuccess ? Map(result.Value) : result.Error!;
    }

    public async Task<Result<CommitteeEntryResponse>> SaveAsync(string committee, DateOnly day, CommitteeEntryRequest request, StaffActor staff, CancellationToken ct)
    {
        var result = await work.SaveAsync(committee, day, request.SourceUrl, request.Lines, staff, ct);
        if (!result.IsSuccess)
        {
            return result.Error!;
        }

        if (result.Value.Bills.Any(b => b.Created))
        {
            try
            {
                await billCards.RefreshAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The search copy of the bills could not be refreshed after an entered committee day created bills");
            }
        }

        return Map(result.Value);
    }

    public async Task<Result<CommitteeConclusionResponse>> SaveConclusionAsync(CommitteeConclusionRequest request, StaffActor staff, CancellationToken ct)
    {
        var result = await work.SaveConclusionAsync(
            new CommitteeConclusionInput(
                request.BillNumber, request.Committee, request.Day, request.Decision, request.Consensus, request.For, request.Against, request.Abstain, request.SourceUrl),
            staff,
            ct);
        return result.IsSuccess ? Map(result.Value) : result.Error!;
    }

    public static CommitteeRefResponse Ref(CommitteeRef c) => new(c.Slug, c.Name);

    public static CommitteeConclusionResponse Map(CommitteeConclusionInfo c) =>
        new(c.BillNumber, c.BillTitle, Ref(c.Committee), c.Day, c.Decision, c.Consensus, c.For, c.Against, c.Abstain, c.SourceUrl);

    private static CommitteeEntryResponse Map(CommitteeEntryOutcome o) =>
        new(
            Ref(o.Committee),
            o.Day,
            o.SourceUrl,
            o.Saved,
            o.Count(AgendaEntryChanges.Added),
            o.Count(AgendaEntryChanges.StageChanged),
            o.Count(AgendaEntryChanges.Unchanged),
            o.Removed.Count,
            o.Bills.Count(b => b.Created),
            o.Bills.Select(b => new AgendaEntryBillResponse(b.Line, b.Number, b.Stage, b.Title, b.Created, b.Change)).ToList(),
            o.Removed,
            o.Refused.Select(r => new AgendaEntryRefusalResponse(r.Line, r.Reason)).ToList());
}

/// <summary>
/// Server-side <see cref="ICommitteeEntryApi"/> (design 8.32.2), for the entry page prerendered for a moderator: the list from
/// <see cref="CommitteeEntryWrites"/>, which applies the policy. The preview and the saves are sent by the browser over HTTP
/// (<see cref="ServerWrites"/>).
/// </summary>
internal sealed class ServerCommitteeEntryApi(CommitteeEntryWrites writes, ErrorMapper errors) : ICommitteeEntryApi
{
    public async Task<ApiResult<CommitteeWorkResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        errors.ToApiResult(await writes.GetAsync(cancellationToken));

    public Task<ApiResult<CommitteeEntryResponse>> PreviewAsync(CommitteeEntryPreviewRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<ICommitteeEntryApi>();

    public Task<ApiResult<CommitteeEntryResponse>> SaveAsync(string committee, DateOnly day, CommitteeEntryRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<ICommitteeEntryApi>();

    public Task<ApiResult<CommitteeConclusionResponse>> SaveConclusionAsync(CommitteeConclusionRequest request, CancellationToken cancellationToken = default) =>
        throw ServerWrites.BrowserOnly<ICommitteeEntryApi>();
}
