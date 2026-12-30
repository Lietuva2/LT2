using Lt2.SharedKernel;

namespace Lt2.Appeals.Ai;

/// <summary>
/// The <see cref="IBillTextSource"/> of a host that does not read e-seimas (design 8.13): the Parliament module's reader takes
/// its place when the host adds it. The summary job then makes nothing; the moderator's form, with pasted official text
/// (design 8.11.4), is the way to a description.
/// </summary>
internal sealed class UnavailableBillTextSource : IBillTextSource
{
    public bool CanRead => false;

    public Task<IReadOnlyList<BillDocument>?> ReadAsync(string billNumber, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BillDocument>?>(null);

    public Task<BillDocument?> ReadComparisonAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult<BillDocument?>(null);

    public Task<bool> HasAddressAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>
/// The <see cref="INewestBillTexts"/> of a host that reads neither e-seimas nor the register's texts (design 8.13.3): the
/// Parliament module's reader takes its place in the worker. The check job then checks nothing.
/// </summary>
internal sealed class UnavailableNewestBillTexts : INewestBillTexts
{
    public bool CanReadConsidered => false;

    public bool CanReadActs => false;

    public Task<NewestBillText?> ReadConsideredAsync(string billNumber, CancellationToken cancellationToken) => Task.FromResult<NewestBillText?>(null);

    public Task<NewestBillText?> ReadActAsync(string actId, CancellationToken cancellationToken) => Task.FromResult<NewestBillText?>(null);
}
