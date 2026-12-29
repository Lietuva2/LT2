using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Lt2.Api.Contracts.Me;
using Lt2.Identity.Application.Consents;

namespace Lt2.UnitTests;

/// <summary>
/// Design 6.5, 8.25: a consent is given to a version of a text, so a changed text gets a new version and whoever agreed to the
/// earlier one is asked again. Each text is pinned here to its version by a fingerprint: when a text changes on purpose, give it
/// a new version (in the constant and in its pair in SharedKernel) and write both here.
/// </summary>
public sealed class ConsentTextTests
{
    private const string Appeals = "Appeals/AppealUi.resx";
    private const string Account = "UiText.resx";

    public static TheoryData<string, string, string, string, string[]> Texts => new()
    {
        { "positions", PositionConsentText.Version, "2026-12-30 e83842373be5f94c", Appeals, ["Consent.Short", "Consent.Text", "Consent.Check"] },
        { "public profile", ProfileLimits.ConsentVersion, "2026-12-30 96789cdc5165e6f5", Account, ["PublicProfile.Consent"] },
        { "party", PartySupportHandlers.ConsentVersion, "2026-11-13 b29097d3ddb2dde9", Account, ["Party.Consent"] },
        { "party in the public profile", PartyPublicLimits.ConsentVersion, "2026-11-17 f83540d0c164cb16", Account, ["Party.PublicText"] },
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void A_changed_consent_text_gets_a_new_version(string consent, string version, string pinned, string file, string[] keys)
    {
        var values = XDocument.Load(Path.Combine(Lt2.Tests.Repository.RootPath, "src", "Lt2.Web.Client", file)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value);
        var text = string.Join('\n', keys.Select(k => values[k]));
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

        $"{version} {fingerprint}".ShouldBe(pinned, $"the consent \"{consent}\": a new wording needs a new version, a date later than the earlier one");
    }
}
