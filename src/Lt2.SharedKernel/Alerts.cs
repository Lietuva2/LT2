namespace Lt2.SharedKernel;

/// <summary>What one of the site's alerts sees now (design 9.4).</summary>
/// <param name="Kind">One of <see cref="AlertKinds"/>.</param>
/// <param name="State">One of <see cref="AlertStates"/>.</param>
/// <param name="Values">
/// What the alert's sentence names, in its order: times, counts or <see cref="EmailAlertCodes"/> words; null for something that
/// has never been. Never a person, an address or a position.
/// </param>
public sealed record AlertReading(string Kind, string State, params IReadOnlyList<string?> Values);

/// <summary>
/// Looks at what one alert watches (design 9.4). The module that owns the data implements it, so none reads another's tables;
/// the worker asks every one every few minutes. One that throws is taken as <see cref="AlertStates.Unknown"/>.
/// </summary>
public interface IAlertSource
{
    /// <summary>The alert it answers for, one of <see cref="AlertKinds"/>.</summary>
    string Kind { get; }

    Task<AlertReading> ReadAsync(CancellationToken cancellationToken);
}
