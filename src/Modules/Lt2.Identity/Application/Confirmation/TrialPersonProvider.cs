using System.Globalization;
using Lt2.Identity.Domain;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;

namespace Lt2.Identity.Application.Confirmation;

/// <summary>
/// The invented provider (design 6.2) of the local stack, a trial site and the tests: its page
/// (<see cref="Page"/>) asks for the number of an invented person, 1 to <see cref="People"/>, and that number is the person, so
/// the same number is the same person on every account; those from <see cref="FirstUnderage"/> on are under 18. It confirms nobody, so it is deployment configuration
/// (<c>Identity:InventedProvider</c>), not a setting, and a site whose data is not invented (<c>Demo:Allowed</c>) refuses to start with it.
/// </summary>
internal sealed class TrialPersonProvider : IPersonProvider
{
    public const string Key = "Identity:InventedProvider";

    public const string Page = "/paskyra/tapatybe/bandymas";

    public const int People = 9999;

    /// <summary>The invented people from this number on are under 18, so the refusal can be seen.</summary>
    public const int FirstUnderage = 9000;

    /// <summary>No country: a hash made of an invented person never equals a real one's.</summary>
    private const string Country = "invented";

    /// <summary>Reads the switch; throws when it is on where the data is not invented, so such a site does not start.</summary>
    public static bool IsOn(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var on = configuration.GetValue<bool>(Key);
        if (on && !configuration.GetValue<bool>("Demo:Allowed"))
        {
            throw new InvalidOperationException($"{Key} is on but Demo:Allowed is not true: the invented identity provider is only for a site with invented data.");
        }

        return on;
    }

    public bool IsConfigured => true;

    public bool IsInvented => true;

    public Task<Result<Uri>> AddressAsync(PersonRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var page = new Uri(new Uri(request.ReturnAddress), Page);
        return Task.FromResult<Result<Uri>>(new Uri(page + "?state=" + Uri.EscapeDataString(request.State)));
    }

    public Task<Result<ProvenPerson>> PersonAsync(PersonAnswer answer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Task.FromResult<Result<ProvenPerson>>(Person(answer.Code) is { } person
            ? person with { Name = answer.WithName ? ProfileRules.ConfirmedName("IŠGALVOTAS", "ASMUO", person.PersonalCode) : null }
            : PersonErrors.NotConfirmed);
    }

    /// <summary>The invented person with this number; null when there is none.</summary>
    public static ProvenPerson? Person(string number) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= People
            ? new ProvenPerson(Country, n.ToString(CultureInfo.InvariantCulture), n < FirstUnderage)
            : null;
}
