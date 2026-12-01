using System.Globalization;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// The pledge emails (design 8.29.4; the Lithuanian texts are drafts for the native reader): a visitor's code, a visitor's
/// pledge that counts, and the campaign's outcome for one pledge (the payment details when the goal was reached, thanks when
/// not). No link carries a code or a token; nothing is tracked.
/// </summary>
internal sealed class PledgeTemplates(IStringLocalizer<EmailTemplates> l, IOptions<SiteOptions> site)
{
    public EmailMessage Code(PledgeCodeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var keys = model.Withdraw ? "Pledge.Withdraw" : "Pledge.Code";
        string[] paragraphs =
        [
            l[EmailText.Greeting],
            l.Format(keys + ".Intro", model.Campaign),
            model.Code,
            l.Format(EmailText.CodeValidity, model.Minutes.ToString(CultureInfo.InvariantCulture)),
            l["Pledge.Code.NewestOnly"],
            l["Pledge.Code.Ignore"],
            l[EmailText.Signature],
        ];
        return EmailLayout.Build(model.To, l.Format(keys + ".Subject", model.Code), paragraphs, EmailLayout.Footer(l, site.Value.Address), highlighted: 2);
    }

    public EmailMessage Confirmed(PledgeConfirmedEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        string[] paragraphs =
        [
            l[EmailText.Greeting],
            l.Format("Pledge.Confirmed.Body", model.Campaign),
            What(model.Amount, model.Kind, model.Months),
            l["Pledge.Confirmed.Next"],
            EmailLayout.LinkLine(l["Pledge.Confirmed.Change"], SiteLinks.Absolute(site.Value.Address, model.Path)),
            l[EmailText.Signature],
        ];
        return EmailLayout.Build(model.To, l["Pledge.Confirmed.Subject"], paragraphs, EmailLayout.Footer(l, site.Value.Address));
    }

    public EmailMessage Outcome(PledgeOutcomeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        string[] paragraphs = model.Reached
            ?
            [
                l[EmailText.Greeting],
                l.Format("Pledge.Reached.Body", model.Campaign),
                What(model.Amount, model.Kind, model.Months),
                l["Pledge.Reached.How"],
                model.PaymentDetails ?? "",
                l["Pledge.Reached.Voluntary"],
                l[EmailText.Signature],
            ]
            :
            [
                l[EmailText.Greeting],
                l.Format("Pledge.NotReached.Body", model.Campaign),
                l["Pledge.NotReached.Nothing"],
                l[EmailText.Signature],
            ];
        return EmailLayout.Build(
            model.To,
            l[model.Reached ? "Pledge.Reached.Subject" : "Pledge.NotReached.Subject"],
            paragraphs,
            EmailLayout.Footer(l, site.Value.Address),
            highlighted: model.Reached ? 4 : null);
    }

    private string What(int amount, string kind, int months) =>
        kind == PledgeKinds.Monthly
            ? l.Format("Pledge.What.Monthly", amount.ToString(CultureInfo.InvariantCulture), months.ToString(CultureInfo.InvariantCulture))
            : l.Format("Pledge.What.Once", amount.ToString(CultureInfo.InvariantCulture));
}
