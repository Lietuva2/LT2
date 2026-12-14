using System.Collections.Concurrent;
using Lt2.Identity.Domain;

namespace Lt2.Identity.Application.Pledges;

/// <summary>
/// When this process last read each payment back from Paysera for the return page's status poll (design 8.30.5), so a payment is
/// read back at most once in <see cref="PaymentRules.ReadBackEvery"/> however often the page asks. Only payments this site made
/// and has not counted get here, so the list stays short; entries older than the interval go as new ones come.
/// </summary>
internal sealed class PaymentReadBacks
{
    private const int PruneAbove = 256;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _last = new(StringComparer.Ordinal);

    /// <summary>Whether the payment may be read back <paramref name="now"/>; if so, the time is kept.</summary>
    public bool MayReadBack(string paymentReference, DateTimeOffset now)
    {
        if (_last.Count > PruneAbove)
        {
            foreach (var (key, at) in _last)
            {
                if (now - at >= PaymentRules.ReadBackEvery)
                {
                    _last.TryRemove(key, out _);
                }
            }
        }

        while (true)
        {
            if (!_last.TryGetValue(paymentReference, out var last))
            {
                if (_last.TryAdd(paymentReference, now))
                {
                    return true;
                }

                continue;
            }

            if (now - last < PaymentRules.ReadBackEvery)
            {
                return false;
            }

            if (_last.TryUpdate(paymentReference, now, last))
            {
                return true;
            }
        }
    }
}
