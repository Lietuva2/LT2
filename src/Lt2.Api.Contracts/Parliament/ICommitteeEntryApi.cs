namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// Design 8.32.2 and 8.32.3 (<c>/api/v1/moderation/committees</c>): staff enter the bills a committee considers on a day as the
/// main committee and the main committee's conclusions, for a moderator or an administrator in a staff-passkey session; anyone
/// else is refused (403).
/// </summary>
public interface ICommitteeEntryApi
{
    /// <summary>The committees, the entered committee days from 7 days back and the latest conclusions.</summary>
    Task<ApiResult<CommitteeWorkResponse>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>What saving a committee's day would do; stores nothing.</summary>
    Task<ApiResult<CommitteeEntryResponse>> PreviewAsync(CommitteeEntryPreviewRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<ICommitteeEntryApi>();

    /// <summary>PUT: the committee day's whole list, read again and applied.</summary>
    Task<ApiResult<CommitteeEntryResponse>> SaveAsync(string committee, DateOnly day, CommitteeEntryRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<ICommitteeEntryApi>();

    /// <summary>PUT: a conclusion, replacing one of the same bill, committee and day.</summary>
    Task<ApiResult<CommitteeConclusionResponse>> SaveConclusionAsync(CommitteeConclusionRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<ICommitteeEntryApi>();
}
