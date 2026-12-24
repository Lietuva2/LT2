using Microsoft.Extensions.Configuration;

namespace Lt2.Identity.Application.Register;

/// <summary>
/// The trial switch of design 6.2, <c>Registration:WithoutEmail</c> (owner, 2026-11-27): on a trial site that sends no email, a
/// new address with a working invitation code (any new address while registering needs none) is signed in at registration, with no code to type. It is deployment
/// configuration, not a runtime setting, so no administrator can switch it, and it is refused unless the deployment declares
/// both that every email lands in a catcher (<c>Email:Caught</c>) and that its data is invented (<c>Demo:Allowed</c>, the flag
/// of the migrator's demonstration commands; owner, 2026-12-14): a site whose mail goes out, or that holds real members, never
/// runs with it on, so one mistaken flag is not enough. Off by default.
/// </summary>
internal sealed class RegistrationWithoutEmail
{
    public const string Key = "Registration:WithoutEmail";

    private RegistrationWithoutEmail(bool on) => On = on;

    public bool On { get; }

    /// <summary>Reads the switch; throws when it is on where email is not caught or the data is not invented, so such a site does not start.</summary>
    public static RegistrationWithoutEmail From(IConfiguration configuration)
    {
        var on = configuration.GetValue<bool>(Key);
        if (on && !(configuration.GetValue<bool>("Email:Caught") && configuration.GetValue<bool>("Demo:Allowed")))
        {
            throw new InvalidOperationException(
                $"{Key} is on but Email:Caught and Demo:Allowed are not both true: registration without email is only for a trial site with invented data whose every email is caught.");
        }

        return new RegistrationWithoutEmail(on);
    }
}
