namespace Lt2.Api.Contracts.Parliament;

/// <summary>
/// Design 8.29.4: the moderators' summaries of what was said in the sitting, for a moderator or an administrator in a
/// staff-passkey session; anyone else is refused (403).
/// </summary>
public interface IDebateModerationApi
{
    /// <summary>GET: the debate of the vote's agenda item with its summaries; 404 when nobody spoke on it.</summary>
    Task<ApiResult<DebateModerationResponse>> GetDebateAsync(long voteId, CancellationToken cancellationToken = default);

    /// <summary>PUT: saves every speaker's summary at once.</summary>
    Task<ApiResult> SaveDebateAsync(long voteId, DebateSaveRequest request, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IDebateModerationApi>();

    /// <summary>DELETE: removes the debate's summaries.</summary>
    Task<ApiResult> RemoveDebateAsync(long voteId, CancellationToken cancellationToken = default) =>
        throw BrowserOnly.Write<IDebateModerationApi>();

    /// <summary>GET: "Kalbos be santraukų".</summary>
    Task<ApiResult<DebateQueueResponse>> QueueAsync(CancellationToken cancellationToken = default);
}
