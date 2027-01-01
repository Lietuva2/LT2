namespace Lt2.SharedKernel;

/// <summary>
/// Which MPs initiated a bill (design 7.2), as its e-seimas page names them, the first one first. Only MPs: a bill of the
/// Government, a committee or the President has none, and so has one whose page is not read yet. Implemented by the Parliament module.
/// </summary>
public interface IBillInitiators
{
    /// <summary>The Seimas person numbers of the bill's initiators in the source's order; empty for a bill with none known, or unknown.</summary>
    Task<IReadOnlyList<long>> OfBillAsync(string billNumber, CancellationToken cancellationToken);

    /// <summary>The initiators of each of the given bills; a bill with none known, or unknown, is missing.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<long>>> OfBillsAsync(IReadOnlyCollection<string> billNumbers, CancellationToken cancellationToken);

    /// <summary>The numbers of the bills the MP initiated, alone or with others.</summary>
    Task<IReadOnlyList<string>> BillsOfAsync(long seimasPersonId, CancellationToken cancellationToken);
}
