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
}
