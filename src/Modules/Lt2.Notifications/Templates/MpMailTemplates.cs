using System.Globalization;
using System.Text;
using Lt2.Notifications.Digests;
using Lt2.Notifications.MpMail;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// MP mail (design 8.19.3 to 8.19.5, appendix A): the summary as an MP or a copy's recipient reads it, the introduction letter,
/// and the emails that confirm a change of the MP's choices. Both sides always, with the 30-day counts; the MP's own response
/// or the link to answer; at the end what the numbers are and are not, the public copy, the preferences link and the sentence on
/// taking over the profile. Links are full addresses of the site (<see cref="SiteLinks.Absolute"/>); nothing is tracked. The
/// moderators' summaries screen shows the part common to every MP (design 8.19.2, owner 2026-11-17).
/// </summary>
internal sealed class MpMailTemplates(IStringLocalizer<EmailTemplates> l, IOptions<SiteOptions> site)
{
    public const string ListUnsubscribe = "List-Unsubscribe";
    public const string ListUnsubscribePost = "List-Unsubscribe-Post";

    public EmailMessage Digest(MpDigestEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var (subject, blocks) = Blocks(model);
        return EmailLayout.BuildMp(model.To, subject, blocks, EmailLayout.Footer(l, site.Value.Address), Headers(model.UnsubscribePath, model.CopyStopPath));
    }

    public EmailMessage Introduction(MpIntroductionEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var blocks = new List<EmailBlock>();
        if (model.Test)
        {
            blocks.Add(l["Intro.Test"].Value);
        }

        // The letter as the administrator typed it (design 8.2, "A text's layout"): the plain part keeps it so, the HTML part
        // shows its paragraphs and lists. The signer is the signature: the name in semibold, the role muted below it.
        var letter = model.Text.ReplaceLineEndings("\n").Trim();
        blocks.Add(new EmailBlock(letter, EmailLayout.TypedHtml(letter)));
        var name = model.SignerName.Trim();
        var role = model.SignerRole.Trim();
        blocks.Add(new EmailBlock(name + "\n" + role, EmailLayout.SignatureHtml(name, role)));
        blocks.AddRange(Closing(model.PreferencesPath ?? (model.Test ? MpMailPaths.Preferences("…") : null), null, signOff: false));
        return EmailLayout.BuildMp(model.To, (model.Test ? l["Intro.TestSubject"] + " " : "") + model.Subject.Trim(), blocks, EmailLayout.Footer(l, site.Value.Address), Headers(model.UnsubscribePath, null));
    }

    public EmailMessage Notice(MpMailNoticeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!MpMailNotices.All.Contains(model.Notice))
        {
            throw new InvalidOperationException($"Unknown MP mail notice '{model.Notice}'.");
        }

        var link = model.Path is { } path ? Link(path) : "";
        var blocks = new List<EmailBlock>
        {
            l[EmailText.Greeting].Value,
            l.Format($"MpMail.{model.Notice}.Body", model.MpName, model.ExtraAddress ?? "", link, model.ValidHours?.ToString(CultureInfo.InvariantCulture) ?? ""),
        };
        if (model.Notice == MpMailNotices.Changed && model.Frequency is { } frequency)
        {
            blocks.Add(l.Format("MpMail.Now", l["MpMail.Frequency." + frequency]));
            if (frequency == Frequencies.Stopped)
            {
                blocks.Add(l["MpMail.StoppedNote"].Value);
            }
        }

        if (model.Notice is MpMailNotices.Changed or MpMailNotices.ExtraConfirmed or MpMailNotices.ExtraRemoved)
        {
            blocks.Add(l.Format("MpMail.NotYou", link));
        }

        blocks.Add(Signature());

        // The welcome to an extra recipient carries its stop link where every copy carries it, in the footer (owner,
        // 2026-11-20): the letter says what happened, the way out stays at hand without being spelled out.
        var footer = model.Notice == MpMailNotices.ExtraWelcome && link.Length > 0
            ? l.Format("Digest.CopyStop", link) + "\n" + EmailLayout.Footer(l, site.Value.Address)
            : EmailLayout.Footer(l, site.Value.Address);
        return EmailLayout.BuildMp(model.To, l[$"MpMail.{model.Notice}.Subject"], blocks, footer, null);
    }

    /// <summary>The subject and paragraphs of one MP's summary: the email's text part.</summary>
    public (string Subject, IReadOnlyList<string> Paragraphs) Text(MpDigestEmail model)
    {
        var (subject, blocks) = Blocks(model);
        return (subject, blocks.Select(b => b.Text).ToList());
    }

    /// <summary>One MP's summary as blocks: each with its text and, where its HTML has a shape of its own, that HTML.</summary>
    private (string Subject, List<EmailBlock> Blocks) Blocks(MpDigestEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        // A copy: to the MP's confirmed extra recipient, or to an office member (design 8.19.3, owner 2026-11-17).
        var office = model.Recipient == Recipients.Office;
        var copy = office || model.Recipient == Recipients.Extra;
        var day = model.RunDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var blocks = new List<EmailBlock> { l[EmailText.Greeting].Value };
        if (copy)
        {
            blocks.Add(office
                ? l.Format("Digest.CopyOfOffice", model.MpName, Link(AccountScreens.MpLink))
                : l.Format("Digest.CopyOf", model.MpName));
        }

        blocks.Add(l.Format("Digest.Intro", model.Bills.Count));
        // Bills whose main committee is one of the MP's come first, under "Jūsų komitete"; the rest then under "Kiti projektai"
        // (design 8.32.5). A summary with none of the first has no headings.
        var grouped = model.Bills.Any(b => b.InYourCommittee);
        var others = false;
        if (grouped)
        {
            blocks.Add(Heading(l["Digest.InYourCommittee"]));
        }

        foreach (var bill in model.Bills)
        {
            if (grouped && !bill.InYourCommittee && !others)
            {
                blocks.Add(Heading(l["Digest.OtherBills"]));
                others = true;
            }

            blocks.Add(Bill(bill, copy, model));
        }

        if (Texts(model.Texts, copy) is { } texts)
        {
            blocks.Add(texts);
        }

        blocks.AddRange(Closing(copy ? null : model.PreferencesPath, copy ? model.CopyStopPath : null, model.PublicCopyPath));
        // The one before a committee's sitting names that sitting's day (design 8.32.5).
        var subject = copy ? l.Format("Digest.CopySubject", day)
            : model.Kind == DigestRules.BeforeCommittee && model.Bills.Select(b => b.Item.Committee?.Day).FirstOrDefault() is { } sitting
                ? l.Format("Digest.SubjectBeforeCommittee", sitting.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : l.Format("Digest.Subject", day);
        return (subject, blocks);
    }

    /// <summary>The line of numbers (design 8.36): what was written about the MP since the previous summary; a number that is 0 is left out, and so is an empty line.</summary>
    private string? Texts(MpDigestTexts? texts, bool copy)
    {
        if (texts is null || (texts.Mentioning == 0 && texts.OnOwn == 0))
        {
            return null;
        }

        var whose = copy ? ".Copy" : "";
        return l.Format("Digest.Texts", Day(texts.Since))
            + (texts.Mentioning > 0 ? " " + l.Format("Digest.Texts.Mentioning" + whose, N(texts.Mentioning)) : "")
            + (texts.OnOwn > 0 ? " " + l.Format("Digest.Texts.OnOwn" + whose, N(texts.OnOwn)) : "");
    }

    private static EmailBlock Heading(string heading) =>
        new(heading, "<h2 style=\"margin:24px 0 10px;font-size:16px;line-height:1.35;font-weight:700;color:#1e293b\">" + EmailLayout.Encode(heading) + "</h2>");

    private const string ForColour = "#1b6034";
    private const string AgainstColour = "#85322f";

    /// <summary>The bar's light colours, the ones the page's <c>SplitBar</c> has in the light theme (owner, 2026-12-28).</summary>
    private const string ForBarColour = "#a1c3ab";
    private const string AgainstBarColour = "#d8adaa";

    /// <summary>
    /// One bill (appendix A) as text and as a card modelled on the public copy (<c>DigestPage.razor</c>): the number muted
    /// before the title (the readable one, with the official one small under it, design 8.13.1), which links to the bill's page; the stage and planned day as one muted line; the two counts large in the
    /// side's colour with a proportion bar and the "older than 30 days" figure as a small note; the party lines; each side's
    /// arguments under its heading; then one action: the MP's own response with its link, or the button to answer. The text part
    /// has the same lines, each address once.
    /// </summary>
    private EmailBlock Bill(MpDigestBill bill, bool copy, MpDigestEmail model)
    {
        var lt = CultureInfo.GetCultureInfo("lt-LT");
        var item = bill.Item;
        var billLink = Link("/seimas/" + Uri.EscapeDataString(item.BillNumber));
        var text = new StringBuilder();
        var html = new StringBuilder("<div style=\"margin:0 0 20px;padding:16px;border:1px solid #e2e8f0;border-radius:8px;background-color:#f8fafc;color:#1e293b\">");
        void Line(string line) => text.Append('\n').Append(line);

        text.Append(CultureInfo.InvariantCulture, $"{item.BillNumber} · {item.PlainTitle ?? item.BillTitle}");
        html.Append("<h3 style=\"margin:0 0 4px;font-size:18px;line-height:1.35;font-weight:700\"><span style=\"color:#64748b;font-weight:600\">")
            .Append(EmailLayout.Encode(item.BillNumber)).Append("</span> <a href=\"").Append(System.Net.WebUtility.HtmlEncode(billLink))
            .Append("\" style=\"color:#1e293b\">").Append(EmailLayout.Encode(item.PlainTitle ?? item.BillTitle)).Append("</a></h3>");
        if (item.PlainTitle is not null)
        {
            var official = l.Format("Digest.OfficialTitle", item.BillTitle);
            Line(official);
            html.Append("<p style=\"margin:0 0 4px;font-size:13px;line-height:1.4;color:#64748b\">").Append(EmailLayout.Encode(official)).Append("</p>");
        }

        var stage = item.Stage is { } s && l["Stage." + s] is { ResourceNotFound: false } name ? Capital(name.Value) : null;
        string? when = null;
        if (item.PlannedDate is { } planned)
        {
            when = stage is null
                ? l.Format("Digest.Planned", planned.ToString("MMMM d", lt))
                : l.Format("Digest.StagePlanned", stage, planned.ToString("MMMM d", lt));
        }
        else if (stage is not null)
        {
            when = stage;
        }

        // A bill in the MP's committee says when the committee plans it, under the stage line (design 8.32.5).
        string? committee = null;
        if (bill.InYourCommittee && item.Committee is { } c)
        {
            var at = c.StartsAt is { } starts ? " " + TimeZoneInfo.ConvertTime(starts, VilniusTime.Zone).ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            committee = l.Format("Digest.CommitteePlanned", c.Day.ToString("MMMM d", lt), at);
        }

        if (when is not null || committee is not null)
        {
            html.Append("<p style=\"margin:0 0 14px;font-size:14px;color:#64748b\">");
            if (when is not null)
            {
                Line(when);
                html.Append(EmailLayout.Encode(when));
            }

            if (committee is not null)
            {
                Line(committee);
                html.Append(when is null ? "" : "<br>").Append(EmailLayout.Encode(committee));
            }

            html.Append("</p>");
        }
        else
        {
            html.Append("<div style=\"margin:0 0 10px\"></div>");
        }

        // The one note under each number (design 6.6): the confirmed persons or, while neither side has enough to say, the older accounts.
        var ofConfirmed = SideNotes.OfConfirmed(item.ForConfirmed, item.AgainstConfirmed);
        var forNote = SideNote(ofConfirmed, item.ForConfirmed, item.ForOlderThan30Days);
        var againstNote = SideNote(ofConfirmed, item.AgainstConfirmed, item.AgainstOlderThan30Days);
        Line(l.Format("Digest.For", N(item.For)) + InBrackets(forNote));
        if (SideProposal(item.Proposals?.For) is { } ofFor)
        {
            Line("  " + ofFor);
        }

        Line(l.Format("Digest.Against", N(item.Against)) + InBrackets(againstNote));
        if (SideProposal(item.Proposals?.Against) is { } ofAgainst)
        {
            Line("  " + ofAgainst);
        }

        html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;margin:0 0 10px\"><tr>")
            .Append(Figure(l["Digest.ForLabel"], item.For, forNote, ForColour, "0 8px 0 0", SideProposal(item.Proposals?.For)))
            .Append(Figure(l["Digest.AgainstLabel"], item.Against, againstNote, AgainstColour, "0 0 0 8px", SideProposal(item.Proposals?.Against)))
            .Append("</tr></table>").Append(Bar(item.For, item.Against));

        // A committee decides on the proposals, so before its sitting they stand right under the numbers (design 8.33.5).
        var proposalsFirst = model.Kind == DigestRules.BeforeCommittee;
        if (proposalsFirst)
        {
            Proposals(item, Line, html, first: true);
        }

        var party = new List<string>();
        if (bill.Party is { } mine)
        {
            if (mine.For is { } f)
            {
                party.Add(l.Format("Digest.PartyFor", mine.Party, N(f)));
            }

            if (mine.Against is { } a)
            {
                party.Add(l.Format("Digest.PartyAgainst", mine.Party, N(a)));
            }
        }

        foreach (var line in party)
        {
            Line(line);
            html.Append("<p style=\"margin:0 0 2px;font-size:13px;color:#64748b\">").Append(EmailLayout.Encode(line.Trim())).Append("</p>");
        }

        if (item.SurgeSharePercent is { } share)
        {
            var surge = l.Format("Digest.Surge", item.SurgeWindowHours, share) + (ofConfirmed ? "" : " " + l["Digest.Surge.NotInOlder"]);
            Line(surge);
            html.Append("<p style=\"margin:10px 0 0;padding:8px 10px;border-left:3px solid #94a3b8;font-size:13px;line-height:1.5;color:#475569\">").Append(EmailLayout.Encode(surge.Trim())).Append("</p>");
        }

        foreach (var side in Sides.All)
        {
            var colour = side == Sides.For ? ForColour : AgainstColour;
            var reasons = item.Reasons.Where(r => r.Side == side).ToList();
            if (reasons.Count == 0)
            {
                // A side may have no published argument (design 8.1: records open without arguments).
                var none = l["Digest.NoReasons." + side].Value;
                Line(none);
                html.Append(SideHeading(none.Trim(), colour, muted: true));
                continue;
            }

            var of = DigestReasonCount.Shown(side == Sides.For ? item.ForReasonCount : item.AgainstReasonCount, reasons.Count);
            var heading = of is { } total ? l.Format("Digest.ReasonsOf." + side, N(total)) : l["Digest.Reasons." + side].Value;
            Line(heading);
            html.Append(SideHeading(heading.Trim(), colour, muted: false));
            for (var i = 0; i < reasons.Count; i++)
            {
                var url = ReasonLink(model, item.BillNumber, side, i + 1);
                var (body, count, cut) = Reason(reasons[i]);
                Line($"  · {body} ({count})");
                html.Append("<div style=\"margin:0 0 8px;padding:8px 10px;border:1px solid #e2e8f0;border-radius:6px;background-color:#ffffff;font-size:15px;line-height:1.5\">")
                    .Append(EmailLayout.Encode(body)).Append(" <span style=\"color:#64748b;white-space:nowrap\">(").Append(EmailLayout.Encode(count)).Append(")</span>");
                foreach (var proposal in reasons[i].Proposals)
                {
                    // Design 8.33.7: what the argument is about, when it names proposals to the bill.
                    var about = l.Format(proposal.ByAi ? "Digest.ReasonProposal.Ai" : "Digest.ReasonProposal", proposal.Title);
                    Line("    " + about);
                    html.Append("<br><span style=\"font-size:14px;color:#64748b\">").Append(EmailLayout.Encode(about)).Append("</span>");
                }

                if (cut)
                {
                    Line("    " + l.Format("Digest.WholeReason", url));
                    html.Append("<br><span style=\"font-size:14px\">").Append(EmailLayout.ActionAnchor(url, l["Digest.WholeReasonLabel"])).Append("</span>");
                }

                html.Append("</div>");
            }
        }

        Organisations(item, Line, html);
        if (!proposalsFirst)
        {
            Proposals(item, Line, html, first: false);
        }

        // One action: the response with the way to change it, or the button to answer. The bill's page is linked once in the
        // text part, as the line's address (the heading carries it in the HTML part too).
        if (bill.Response is { } response)
        {
            var stance = l["Digest.Stance." + response.Stance];
            var day = VilniusTime.DateOf(response.WrittenAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (copy)
            {
                var line = l.Format("Digest.ResponseCopy", stance, day);
                Line(line);
                html.Append("<p style=\"margin:14px 0 0;font-size:15px\">").Append(EmailLayout.Encode(line.Trim())).Append("</p>");
                Line(l.Format("Digest.AllNumbers", billLink));
            }
            else
            {
                var line = l.Format("Digest.Response", stance, day, billLink);
                Line(line);
                html.Append("<p style=\"margin:14px 0 0;font-size:15px\">").Append(EmailLayout.LinkLineHtml(line.Trim())).Append("</p>");
            }
        }
        else
        {
            Line(l.Format("Digest.Answer", billLink));
            html.Append("<div style=\"margin:14px 0 0\">").Append(EmailLayout.ButtonHtml(billLink, l["Digest.AnswerButton"], "0")).Append("</div>");
        }

        return new EmailBlock(text.ToString(), html.Append("</div>").ToString());
    }

    /// <summary>
    /// The organisations' line under the arguments (design 8.14.4, owner 2026-11-20): per stance one sentence naming the
    /// organisations, "Organizacijos, prašančios balsuoti už: A, B.", for, against, then remarks; nothing when none is named or
    /// the snapshot predates the line. The HTML part sets it apart by a thin rule, the words muted and each name a link to its
    /// statement on the bill's page; the text part keeps the sentence and gives each name's address in full on a line of its own.
    /// Never a statement's text.
    /// </summary>
    private void Organisations(DigestItemInfo item, Action<string> line, StringBuilder html)
    {
        if (item.Organisations is not { Count: > 0 } named)
        {
            return;
        }

        html.Append("<div style=\"margin:16px 0 0;padding-top:10px;border-top:1px solid #e2e8f0\">");
        foreach (var stance in StatementStances.All)
        {
            var of = named.Where(o => o.Stance == stance).ToList();
            if (of.Count == 0)
            {
                continue;
            }

            var label = l["Digest.Organisations." + stance].Value;
            line("  " + label + " " + string.Join(", ", of.Select(o => o.Name)) + ".");
            html.Append("<p style=\"margin:0 0 4px;font-size:14px;line-height:1.5;color:#64748b\">").Append(EmailLayout.Encode(label)).Append(' ');
            for (var i = 0; i < of.Count; i++)
            {
                var url = Link(BillTextLinks.ToStatement(item.BillNumber, of[i].StatementId));
                line("    " + of[i].Name + ": " + url);
                html.Append(i == 0 ? "" : ", ").Append("<a href=\"").Append(System.Net.WebUtility.HtmlEncode(url))
                    .Append("\" style=\"color:#1e293b\">").Append(EmailLayout.Encode(of[i].Name)).Append("</a>");
            }

            html.Append(".</p>");
        }

        html.Append("</div>");
    }

    /// <summary>
    /// The supported proposals under the organisations' line, or right under the numbers (<paramref name="first"/>) before a
    /// committee's sitting (design 8.33.5): a heading with how many the Seimas is considering,
    /// then each with its support, how many of its supporters ask to vote against the bill when that may be said, and who made
    /// it; that AI wrote the titles, when it wrote one; and one link to the bill's proposals. Nothing when none is named.
    /// </summary>
    private void Proposals(DigestItemInfo item, Action<string> line, StringBuilder html, bool first)
    {
        if (item.Proposals is not { Named.Count: > 0 } proposals)
        {
            return;
        }

        var heading = l.Format("Digest.Proposals", N(proposals.Open));
        line("  " + heading);
        html.Append(first ? "<div style=\"margin:14px 0 14px\">" : "<div style=\"margin:16px 0 0;padding-top:10px;border-top:1px solid #e2e8f0\">")
            .Append(first ? "<p style=\"margin:0 0 6px;font-size:15px;line-height:1.4;font-weight:700\">" : "<p style=\"margin:0 0 6px;font-size:14px;line-height:1.5;color:#64748b\">").Append(EmailLayout.Encode(heading)).Append("</p>");
        foreach (var p in proposals.Named)
        {
            var support = p.Against is { } against
                ? l.Format("Digest.Proposals.SupportAgainst", N(p.Supporters), N(against))
                : l.Format("Digest.Proposals.Support", N(p.Supporters));
            support += p.Confirmed is { } confirmed ? " " + l.Format("Digest.Proposals.Confirmed", N(confirmed)) : "";
            var makers = p.Institution ?? string.Join(", ", p.Names.Take(NamedMakers)) + (p.Names.Count > NamedMakers ? " " + l.Format("Digest.Proposals.More", p.Names.Count - NamedMakers) : "");
            var about = support + (makers.Length > 0 ? " " + l.Format("Digest.Proposals.By", makers) : "")
                + string.Concat((p.Refused ?? []).Select(r => " " + (r.Parts is { } parts ? l.Format("Digest.Proposals.RefusedPart", Day(r.On), parts) : l.Format("Digest.Proposals.Refused", Day(r.On)))));
            line("  · " + p.Title + ": " + about);
            html.Append("<p style=\"margin:0 0 8px;font-size:15px;line-height:1.5\">").Append(EmailLayout.Encode(p.Title))
                .Append("<br><span style=\"font-size:14px;color:#64748b\">").Append(EmailLayout.Encode(about)).Append("</span></p>");
        }

        if (proposals.Named.Any(p => p.TitleByAi) || proposals.For?.TitleByAi == true || proposals.Against?.TitleByAi == true)
        {
            var ai = l["Digest.Proposals.Ai"].Value;
            line("  " + ai);
            html.Append("<p style=\"margin:0 0 6px;font-size:13px;line-height:1.5;color:#64748b\">").Append(EmailLayout.Encode(ai)).Append("</p>");
        }

        var url = Link(BillTextLinks.ToProposals(item.BillNumber));
        line("  " + l.Format("Digest.Proposals.Link", url));
        html.Append("<p style=\"margin:0;font-size:14px\">").Append(EmailLayout.ActionAnchor(url, l["Digest.Proposals.LinkLabel"])).Append("</p></div>");
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A proposal's makers named before "ir dar N", as on the site.</summary>
    private const int NamedMakers = 3;

    /// <summary>One side's figure in the pair (as the page's <c>figure</c>): the label, the number large in the side's colour, the small note under it (<see cref="SideNote"/>), and the proposal most of the side support.</summary>
    private static string Figure(string label, int count, string? note, string colour, string padding, string? proposal) =>
        $"<td width=\"50%\" valign=\"top\" style=\"width:50%;padding:{padding}\">"
        + $"<div style=\"font-size:13px;line-height:1.3;color:#475569\">{EmailLayout.Encode(label)}</div>"
        + $"<div style=\"font-size:30px;line-height:1.2;font-weight:700;color:{colour}\">{EmailLayout.Encode(N(count))}</div>"
        + (note is null ? "" : $"<div style=\"font-size:12px;line-height:1.4;color:#64748b\">{EmailLayout.Encode(note)}</div>")
        + (proposal is null ? "" : $"<div style=\"font-size:13px;line-height:1.4;color:#475569;margin-top:4px\">{EmailLayout.Encode(proposal)}</div>")
        + "</td>";

    /// <summary>What stands under a side's number, the same kind on both sides; null when the bill's note is of confirmed persons and this side has too few to say.</summary>
    private string? SideNote(bool ofConfirmed, int? confirmed, int older) =>
        !ofConfirmed ? l.Format("Digest.Older", N(older)) : confirmed is { } persons ? l.Format("Digest.Confirmed", N(persons)) : null;

    private static string InBrackets(string? note) => note is null ? "" : $" ({note})";

    /// <summary>"iš jų 300 palaiko pasiūlymą „…“" (design 8.33.2); null when too few to say.</summary>
    private string? SideProposal(Lt2.SharedKernel.SideProposal? p) => p is null ? null : l.Format("Digest.SideProposal", N(p.Supporters), p.Title);

    /// <summary>The proportion bar (the page's <c>SplitBar</c>): a table whose two cells have the shares of the two sides, a thin gap between them; none when nobody has taken a side.</summary>
    private static string Bar(int forCount, int againstCount)
    {
        if (forCount + againstCount == 0)
        {
            return "";
        }

        var forShare = forCount == 0 ? 0 : againstCount == 0 ? 100 : Math.Clamp((int)Math.Round(forCount * 100.0 / (forCount + againstCount)), 1, 99);
        static string Cell(int share, string colour) => share == 0
            ? ""
            : $"<td width=\"{share}%\" height=\"8\" style=\"width:{share}%;height:8px;background-color:{colour};font-size:0;line-height:0\">&nbsp;</td>";
        return "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;margin:0 0 10px\"><tr>"
            + Cell(forShare, ForBarColour)
            + (forShare is > 0 and < 100 ? "<td width=\"2\" height=\"8\" style=\"width:2px;height:8px;font-size:0;line-height:0\"></td>" : "")
            + Cell(100 - forShare, AgainstBarColour) + "</tr></table>";
    }

    private static string SideHeading(string text, string colour, bool muted) =>
        $"<div style=\"margin:16px 0 8px;padding-left:10px;border-left:4px solid {colour};font-size:15px;line-height:1.4;font-weight:{(muted ? "400" : "600")};color:{(muted ? "#64748b" : "#1e293b")}\">{EmailLayout.Encode(text)}</div>";

    /// <summary>
    /// One argument in the email (design 8.19.3, owner 2026-11-16): its beginning by the same rule as the page
    /// (<see cref="TextExcerpt"/>, about 300 characters) with "…", the "Man svarbu" count, and whether it was cut: then the text
    /// part adds a plain line "Visas argumentas: {link}" and the HTML part the link "Skaityti visą", to it on the summary's public
    /// copy, which shows the snapshot's whole text. The snapshot itself keeps the whole text.
    /// </summary>
    private static (string Body, string Count, bool Cut) Reason(DigestReason reason)
    {
        var excerpt = TextExcerpt.Of(reason.Text, TextExcerpt.ArgumentShown, TextExcerpt.ArgumentMargin);
        return excerpt.Rest is null
            ? (reason.Text, N(reason.Endorsements), false)
            : (excerpt.Shown + "…", N(reason.Endorsements), true);
    }

    /// <summary>The argument on the public copy: at its own place when the run is known, else the copy's page.</summary>
    private string ReasonLink(MpDigestEmail model, string number, string side, int place) => Link(model.RunId is { } run
        ? MpMailPaths.ReasonOnPublicCopy(model.RunDate, run, number, side, place)
        : model.PublicCopyPath);

    /// <summary>The sign-off of a summary and a notice: "Lietuva 2.0", in semibold with room above.</summary>
    private EmailBlock Signature() => new(l[EmailText.Signature], EmailLayout.SignatureHtml(l[EmailText.Signature]));

    /// <summary>
    /// What ends every MP email (design 8.19.3, 8.19.5): what the numbers are and are not and the public copy (summaries only),
    /// then the sign-off "Lietuva 2.0" (not in the introduction letter, whose signer signs it), then below it what the system adds, set apart by a rule: the sentence on taking over the profile (the MP's own address) as a short
    /// lead line and a button, and the preferences link as a quiet link, or a copy's own stop link.
    /// </summary>
    private IEnumerable<EmailBlock> Closing(string? preferencesPath, string? copyStopPath, string? publicCopyPath = null, bool signOff = true)
    {
        if (publicCopyPath is not null)
        {
            var publicCopy = l.Format("Digest.PublicCopy", Link(publicCopyPath));
            yield return new EmailBlock(
                l["Digest.NotAPoll"] + "\n" + publicCopy,
                $"<div style=\"margin:0 0 12px;padding:10px 12px;border:1px solid #cbd5e1;border-radius:6px;background-color:#f8fafc;font-size:14px;line-height:1.5;color:#475569\">{EmailLayout.Encode(l["Digest.NotAPoll"])}</div>"
                + $"<p style=\"{EmailLayout.ParagraphStyle}\">{EmailLayout.ActionAnchor(Link(publicCopyPath), l["Digest.PublicCopyLabel"])}</p>");
        }

        if (signOff)
        {
            yield return Signature();
        }

        if (preferencesPath is not null)
        {
            var preferences = l.Format("Digest.Preferences", Link(preferencesPath));
            yield return new EmailBlock(
                preferences + "\n" + l.Format("Digest.Takeover", Link(MpMailPaths.SignIn)),
                EmailLayout.SystemHtml(l["Digest.TakeoverLead"], l["Digest.TakeoverButton"], Link(MpMailPaths.SignIn), preferences));
        }

        if (copyStopPath is not null)
        {
            var stop = l.Format("Digest.CopyStop", Link(copyStopPath));
            yield return new EmailBlock(stop, EmailLayout.SystemHtml(null, null, null, stop));
        }
    }

    /// <summary>
    /// <c>List-Unsubscribe</c> (design 8.19.3): the MP's one-click stop with <c>List-Unsubscribe-Post</c> (RFC 8058); a copy's
    /// own page without it, since the one-click form is the MP's one stop that needs no same-origin check.
    /// </summary>
    private Dictionary<string, string>? Headers(string? unsubscribePath, string? copyStopPath)
    {
        if (unsubscribePath is not null)
        {
            return new Dictionary<string, string>
            {
                [ListUnsubscribe] = "<" + Link(unsubscribePath) + ">",
                [ListUnsubscribePost] = "List-Unsubscribe=One-Click",
            };
        }

        return copyStopPath is null ? null : new Dictionary<string, string> { [ListUnsubscribe] = "<" + Link(copyStopPath) + ">" };
    }

    /// <summary>The letter's text as plain paragraphs: separated by an empty line, single line breaks kept.</summary>
    private string Link(string path) => SiteLinks.Absolute(site.Value.Address, path);

    private static string Capital(string value) => value.Length == 0 ? value : char.ToUpper(value[0], CultureInfo.GetCultureInfo("lt-LT")) + value[1..];

    private static string N(int value) => value.ToString("#,0", new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = [3] });
}
