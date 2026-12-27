using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// The alerts to the moderators and administrators who chose them (design 9.4): what was seen and since when, what to look at, and the page
/// where the alerts are chosen. No person and no number about one.
/// </summary>
internal sealed class AlertTemplates(IStringLocalizer<EmailTemplates> l, IOptions<SiteOptions> site)
{
    /// <summary>The staff's page of the alerts (<c>AlertRoutes.Page</c>, which this module cannot name).</summary>
    internal const string Page = "/moderavimas/ispejimai";

    public EmailMessage Alert(AlertEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var name = l["Alert.Name." + model.Kind].Value;
        var over = model.Step == AlertSteps.Over;
        return Build(
            model.To,
            l.Format("Alert.Subject." + model.Step, name),
            over
                ? [l.Format("Alert.Over", VilniusTime.Minute(model.Since), VilniusTime.Minute(model.Until ?? model.Since)), l.Format("Alert.Was", model.Detail)]
                : [l.Format("Alert.Since", VilniusTime.Minute(model.Since)), model.Detail, l["Alert.What." + model.Kind]]);
    }

    public EmailMessage Test(AlertTestEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Build(
            model.To,
            l["AlertTest.Subject"],
            [
                l["AlertTest.Body"],
                model.Kinds.Count == 0
                    ? l["AlertTest.None"]
                    : l.Format("AlertTest.Kinds", string.Join("; ", model.Kinds.Select(k => l["Alert.Name." + k].Value))),
            ]);
    }

    private EmailMessage Build(string to, string subject, IReadOnlyList<string> body) =>
        EmailLayout.Build(
            to,
            subject,
            [l[EmailText.Greeting], .. body, l.Format("Alert.Link", SiteLinks.Absolute(site.Value.Address, Page)), l[EmailText.Signature]],
            EmailLayout.Footer(l, site.Value.Address));
}
