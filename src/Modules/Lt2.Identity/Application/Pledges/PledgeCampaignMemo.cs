namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// The current pledge campaign and its totals, kept a few seconds in this process (design 8.30.3): the line at the top of every
/// page reads it on every request. Every write of <see cref="PledgeHandlers"/> clears it, so a pledge or an administrator's
/// change shows at once; a change made elsewhere (an account erased with its pledge) shows within <see cref="Kept"/>.
/// </summary>
internal sealed class PledgeCampaignMemo
{
    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(10);

    private Entry? _entry;

    /// <summary>The campaign as read last (its <c>Info</c> null when there is none), or null when nothing fresh is kept.</summary>
    public Entry? Get(DateTimeOffset now) => Volatile.Read(ref _entry) is { } e && now < e.Until ? e : null;

    public void Set(PledgeCampaignInfo? info, DateTimeOffset now) => Volatile.Write(ref _entry, new Entry(info, now + Kept));

    public void Clear() => Volatile.Write(ref _entry, null);

    internal sealed record Entry(PledgeCampaignInfo? Info, DateTimeOffset Until);
}
