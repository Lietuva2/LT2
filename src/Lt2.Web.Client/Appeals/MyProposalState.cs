using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client.Components;

namespace Lt2.Web.Client.Appeals;

/// <summary>
/// The proposals the caller supports, for the list of proposals (design 8.33.4): asked once a page, in the browser only, and
/// shared by its islands, one a bill; the bill's own page reads them with the rest of the caller's part (<see cref="MyBillState"/>).
/// Forgotten when another page arrives (<see cref="PageScope"/>); a failed answer is not kept (<see cref="SharedRead"/>).
/// </summary>
public sealed class MyProposalState(IProposalsApi proposals, PageScope page)
{
    private Task<MyProposalsResponse?>? _mine;
    private int _page;

    /// <summary>The caller gave the positions consent in one bill's rows: the others read again.</summary>
    public event Action? Changed;

    public Task<MyProposalsResponse?> MineAsync()
    {
        if (_page != page.Number)
        {
            _page = page.Number;
            _mine = null;
        }

        if (!SharedRead.Keeps(_mine))
        {
            _mine = SharedRead.QuietAsync(async () => (await proposals.GetMineAsync()).Value);
        }

        return _mine;
    }

    public void Announce()
    {
        _mine = null;
        Changed?.Invoke();
    }
}
