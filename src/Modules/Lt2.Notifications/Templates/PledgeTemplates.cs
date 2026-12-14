using System.Globalization;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// The pledge emails (design 8.30.4; the Lithuanian texts are drafts for the native reader): a visitor's code, a visitor's
/// pledge that counts, the campaign's outcome for one pledge (the payment details when the goal was reached, thanks when
/// not), and an administrator's reminder of a pledge not yet paid in full. No link carries a token; the link to pay through Paysera
/// (design 8.30.5) carries the payment code after the <c>#</c> only. Nothing is tracked.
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
        List<string> paragraphs =
        [
            l[EmailText.Greeting],
            l.Format("Pledge.Confirmed.Body", model.Campaign),
            What(model.Amount, model.Kind, model.Months),
        ];
        if (PayLine(model.PayPath) is { } pay)
        {
            paragraphs.Add(pay);
        }

        paragraphs.Add(l[model.GoalReached ? "Pledge.Confirmed.Due" : "Pledge.Confirmed.Next"]);
        paragraphs.Add(EmailLayout.LinkLine(l[model.Member ? "Pledge.Confirmed.ChangeMember" : "Pledge.Confirmed.Change"], SiteLinks.Absolute(site.Value.Address, model.Path)));
        paragraphs.Add(l[EmailText.Signature]);
        return EmailLayout.Build(model.To, l["Pledge.Confirmed.Subject"], paragraphs, EmailLayout.Footer(l, site.Value.Address), highlighted: 2);
    }

    public EmailMessage Outcome(PledgeOutcomeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paid = model.Paid > 0 ? l.Format("Pledge.Paid", model.Paid.ToString(CultureInfo.InvariantCulture)) : null;
        string[] paragraphs = model.Reached
            ?
            [
                l[EmailText.Greeting],
                l.Format("Pledge.Reached.Body", model.Campaign),
                What(model.Amount, model.Kind, model.Months),
                .. PayLine(model.PayPath) is { } pay ? [pay] : Array.Empty<string>(),
                .. paid is null ? Array.Empty<string>() : [paid],
                l.Format("Pledge.Reached.Trust", Day(model.KeepUntil)),
                l[EmailText.Signature],
            ]
            :
            [
                l[EmailText.Greeting],
                l.Format("Pledge.NotReached.Body", model.Campaign),
                model.Paid > 0 ? l.Format("Pledge.NotReached.Paid", model.Paid.ToString(CultureInfo.InvariantCulture)) : l["Pledge.NotReached.Nothing"],
                l[EmailText.Signature],
            ];
        return EmailLayout.Build(
            model.To,
            l[model.Reached ? "Pledge.Reached.Subject" : "Pledge.NotReached.Subject"],
            paragraphs,
            EmailLayout.Footer(l, site.Value.Address),
            highlighted: model.Reached ? 2 : null);
    }

    /// <summary>
    /// The ask to pay a pledge not yet paid in full once the goal is reached (design 8.30.4): an administrator's send, or a
    /// monthly pledge's monthly email (its month's sum, or what is left when less).
    /// </summary>
    public EmailMessage Reminder(PledgeReminderEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var left = Math.Max(0, (model.Kind == PledgeKinds.Monthly ? (long)model.Amount * model.Months : model.Amount) - model.Paid);
        List<string> paragraphs =
        [
            l[EmailText.Greeting],
            l.Format(model.Monthly ? "Pledge.Monthly.Body" : "Pledge.Reminder.Body", model.Campaign),
            What(model.Amount, model.Kind, model.Months),
        ];
        if (model.Paid > 0)
        {
            paragraphs.Add(l.Format("Pledge.Paid", model.Paid.ToString(CultureInfo.InvariantCulture)));
        }

        paragraphs.Add(model.Monthly
            ? l.Format("Pledge.Monthly.Now", Math.Min(model.Amount, left).ToString(CultureInfo.InvariantCulture), left.ToString(CultureInfo.InvariantCulture))
            : l.Format("Pledge.Reminder.Left", left.ToString(CultureInfo.InvariantCulture)));
        if (PayLine(model.PayPath) is { } pay)
        {
            paragraphs.Add(pay);
        }

        paragraphs.Add(model.KeepUntil is { } until ? l.Format("Pledge.Reminder.Until", Day(until)) : l["Pledge.Reminder.Thanks"]);

        // Owner, 2026-12-14: every ask says in one line how to withdraw the pledge, on the campaign's page.
        if (model.Path is not null)
        {
            paragraphs.Add(EmailLayout.LinkLine(l["Pledge.Reminder.Withdraw"], SiteLinks.Absolute(site.Value.Address, model.Path)));
        }

        paragraphs.Add(l[EmailText.Signature]);
        return EmailLayout.Build(model.To, l[model.Monthly ? "Pledge.Monthly.Subject" : "Pledge.Reminder.Subject"], paragraphs, EmailLayout.Footer(l, site.Value.Address), highlighted: 2);
    }

    /// <summary>Design 8.30.5: the link to pay the pledge through Paysera, when it is offered.</summary>
    private string? PayLine(string? path) =>
        path is null ? null : EmailLayout.LinkLine(l["Pledge.PayOnline"], SiteLinks.Absolute(site.Value.Address, path));

    private static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private string What(int amount, string kind, int months) =>
        kind == PledgeKinds.Monthly
            ? l.Format("Pledge.What.Monthly", amount.ToString(CultureInfo.InvariantCulture), months.ToString(CultureInfo.InvariantCulture))
            : l.Format("Pledge.What.Once", amount.ToString(CultureInfo.InvariantCulture));
}
