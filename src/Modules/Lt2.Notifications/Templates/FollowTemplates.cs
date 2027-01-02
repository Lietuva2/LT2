using System.Globalization;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace Lt2.Notifications.Templates;

/// <summary>
/// The follow emails of design 8.11.2 (planned, voted); one that came by a tag (design 8.11.9) names the person's tags and not a followed bill. Each is about the bill and the Seimas only: never the person's
/// side, a bill's counts or anyone else. No tracking; links are the site's own pages, with the full address when
/// <c>Site:Address</c> is configured.
/// </summary>
internal sealed class FollowTemplates(IStringLocalizer<EmailTemplates> l, IOptions<SiteOptions> site)
{
    public EmailMessage Planned(FollowPlannedEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var day = Day(model.Date);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format((model.MovedFrom is null ? "Follow.Planned.Body" : "Follow.Planned.Body.Moved") + ByTag(model.Tags), $"{model.BillNumber} · {model.BillTitle}"),
        };
        if (model.Stage is { } stage)
        {
            paragraphs.Add(Format("Follow.Stage", l["Stage." + stage]));
        }

        paragraphs.Add(model.MovedFrom is { } before ? Format("Follow.Planned.DateMoved", day, Day(before)) : Format("Follow.Planned.Date", day));
        paragraphs.Add(l["Follow.Planned.Moves"]);
        paragraphs.AddRange(TagsLine(model.Tags));
        paragraphs.Add(Format("Follow.BillLink", Link(model.BillPath)));
        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.Planned.Subject", model.BillNumber, day), paragraphs, l["Follow.Reason" + ByTag(model.Tags)], model.AccountPath, model.StopToken);
    }

    /// <summary>A followed bill's day on its main committee's agenda (design 8.32.6).</summary>
    public EmailMessage Committee(FollowCommitteeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Committee.Body" + ByTag(model.Tags), $"{model.BillNumber} · {model.BillTitle}", model.CommitteeName),
        };
        if (model.Stage is { } stage)
        {
            paragraphs.Add(Format("Follow.Stage", l["Stage." + stage]));
        }

        paragraphs.Add(Format("Follow.Planned.Date", CommitteeWhen(model)));
        paragraphs.Add(l["Follow.Committee.Moves"]);
        paragraphs.AddRange(TagsLine(model.Tags));
        paragraphs.Add(Format("Follow.BillLink", Link(model.BillPath)));
        paragraphs.Add(Format("Follow.Committee.Link", Link("/komitetai/" + Uri.EscapeDataString(model.Committee))));
        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.Committee.Subject", model.BillNumber, Day(model.Day)), paragraphs, l["Follow.Reason" + ByTag(model.Tags)], model.AccountPath, model.StopToken);
    }

    /// <summary>The "committee" part of a gathered email (design 8.32.6): a line per bill with its committee, day and stage.</summary>
    public string CommitteePart(IReadOnlyList<FollowCommitteeEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format(
            "Gathered.Committee.Line",
            $"{m.BillNumber} · {m.BillTitle}",
            m.Stage is { } stage ? Format("Gathered.Planned.DateStage", CommitteeWhen(m), l["Stage." + stage]) : CommitteeWhen(m),
            m.CommitteeName) + Of(m.Tags) + BillLinkLine(m.BillPath));
        return l["Gathered.Committee.Title"] + "\n" + string.Join("\n", lines) + "\n\n" + l["Follow.Committee.Moves"];
    }

    /// <summary>A committee day with the sitting's start in Vilnius when known: "2026-12-09 10:00".</summary>
    private static string CommitteeWhen(FollowCommitteeEmail m) =>
        m.StartsAt is { } starts ? Day(m.Day) + " " + TimeZoneInfo.ConvertTime(starts, VilniusTime.Zone).ToString("HH:mm", CultureInfo.InvariantCulture) : Day(m.Day);

    public EmailMessage Voted(FollowVotedEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Voted.Body" + ByTag(model.Tags), $"{model.BillNumber} · {model.BillTitle}", Day(model.Day)),
        };
        if (model.Stage is { } stage)
        {
            paragraphs.Add(Format("Follow.Stage", l["Stage." + stage]));
        }

        paragraphs.Add(model.IsConsensus
            ? l["Follow.Voted.Consensus"]
            : Format("Follow.Voted.Result", Number(model.For), Number(model.Against), Number(model.Abstain)));
        if (!string.IsNullOrWhiteSpace(model.OfficialNote))
        {
            paragraphs.Add(Format("Follow.Voted.Note", model.OfficialNote));
        }

        if (model.Mps.Count > 0)
        {
            paragraphs.Add(l["Follow.Voted.Mps"] + "\n" + string.Join("\n", model.Mps.Select(m => Format("Follow.Voted.Mp", m.Name, l["Choice." + (m.Choice ?? "none")]))));
        }

        paragraphs.AddRange(TagsLine(model.Tags));
        paragraphs.Add(Format("Follow.VoteLink", Link(model.VotePath)));
        if (model is { Stage: BillStages.Adoption, Tags: null })
        {
            // Design 8.11.2: the final vote finishes the bill; its followers are shown where to stop following finished bills.
            paragraphs.Add(FinishedLine());
        }

        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.Voted.Subject", model.BillNumber), paragraphs, l["Follow.Reason" + ByTag(model.Tags)], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// A followed bill was rejected by the Seimas, withdrawn by its initiators, or adopted in a vote the open data does not have
    /// (design 8.1 step 6, 8.6): the voted email's counterpart where there is no vote. The bill, what happened and on which day, that taking part has
    /// closed, the source on lrs.lt and the bill's page. Never the counts, the person's side or anyone else.
    /// </summary>
    public EmailMessage Closed(FollowClosedEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var reason = ClosedReason(model.Reason);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Closed.Body." + reason + ByTag(model.Tags), $"{model.BillNumber} · {model.BillTitle}", Day(model.Day)),
            l["Follow.Closed.Ended"],
            Format("Follow.Closed.Source", model.SourceUrl),
        };
        paragraphs.AddRange(TagsLine(model.Tags));
        paragraphs.Add(Format("Follow.BillLink", Link(model.BillPath)));
        if (model.Tags is null)
        {
            paragraphs.Add(FinishedLine());
        }

        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.Closed.Subject." + reason, model.BillNumber), paragraphs, l["Follow.Reason" + ByTag(model.Tags)], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// Proposals to change a followed bill were registered (design 8.33.9): how many, the day of the latest, and the link to the
    /// bill's proposals. Never whether the person supports any, a side or a count of people.
    /// </summary>
    public EmailMessage NewProposals(FollowProposalsEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var form = LithuanianCounts.Pick(model.Count, "One", "Few", "Many");
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Proposals.Body." + form, model.Count, $"{model.BillNumber} · {model.BillTitle}"),
            Format(model.Count == 1 ? "Follow.Proposals.On" : "Follow.Proposals.LatestOn", Day(model.LatestOn)),
            Format("Follow.Proposals.Link", Link(model.ProposalsPath)),
            l[EmailText.Signature],
        };
        return Message(model.To, Format("Follow.Proposals.Subject." + form, model.Count, model.BillNumber), paragraphs, l["Follow.Reason"], model.AccountPath, model.StopToken);
    }

    /// <summary>The new proposals' part of a gathered email (design 8.33.9): a line per bill with how many, the day of the latest and the link.</summary>
    public string NewProposalsPart(IReadOnlyList<FollowProposalsEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format(
            m.Count == 1 ? "Gathered.NewProposals.Line.On" : "Gathered.NewProposals.Line.LatestOn",
            $"{m.BillNumber} · {m.BillTitle}",
            Format("Follow.Proposals.Count." + LithuanianCounts.Pick(m.Count, "One", "Few", "Many"), m.Count),
            Day(m.LatestOn)) + "\n  " + Format("Follow.Proposals.Link", Link(m.ProposalsPath)));
        return l["Gathered.NewProposals.Title"] + "\n" + string.Join("\n", lines);
    }

    /// <summary>A bill with a tag the person follows was registered (design 8.11.9): the bill, the day and the tags.</summary>
    public EmailMessage TagBill(FollowTagBillEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.TagBill.Body", $"{model.BillNumber} · {model.BillTitle}", Day(model.RegisteredOn)),
        };
        paragraphs.AddRange(TagsLine(model.Tags));
        paragraphs.Add(Format("Follow.BillLink", Link(model.BillPath)));
        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.TagBill.Subject", model.BillNumber, Tags(model.Tags)), paragraphs, l["Follow.Reason.Tag"], model.AccountPath, model.StopToken);
    }

    /// <summary>The registered bills' part of a gathered email (design 8.11.9): a line per bill with its day and the person's tags it has.</summary>
    public string TagBillsPart(IReadOnlyList<FollowTagBillEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return l["Gathered.TagBills.Title"] + "\n" + string.Join("\n", items.Select(m =>
            Format("Gathered.TagBills.Line", $"{m.BillNumber} · {m.BillTitle}", Day(m.RegisteredOn)) + Of(m.Tags) + BillLinkLine(m.BillPath)));
    }

    /// <summary>"#šeima, #vaikai".</summary>
    internal static string Tags(IReadOnlyList<string> tags) => string.Join(", ", tags.Select(t => "#" + t));

    /// <summary>The ending of the keys whose text does not call the bill a followed one.</summary>
    private static string ByTag(IReadOnlyList<string>? tags) => tags is null ? "" : ".Tag";

    private IEnumerable<string> TagsLine(IReadOnlyList<string>? tags) => tags is null ? [] : [Format("Follow.Tags", Tags(tags))];

    /// <summary>The same under a line of a gathered email.</summary>
    private string Of(IReadOnlyList<string>? tags) => string.Concat(TagsLine(tags).Select(t => "\n  " + t));

    /// <summary>
    /// An organisation the person follows made its statement on a bill public (design 8.14.14, stage B): the organisation
    /// with its label, the bill, the stance and a link to the bill's page. Never the statement's text, a side or a count.
    /// </summary>
    public EmailMessage Statement(FollowStatementEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var label = Label(model.ConfirmedBy, model.ConfirmedDomain);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Statement.Body", model.OrganisationName, $"{model.BillNumber} · {model.BillTitle}", label),
            Format("Follow.Statement.Stance", l["Follow.Stance." + model.Stance]),
        };
        if (model.Day is { } published)
        {
            paragraphs.Add(Format("Follow.PublishedOn", Day(published)));
        }

        paragraphs.AddRange(
        [
            Format("Follow.Statement.Read", Link(model.BillPath)),
            l[EmailText.Signature],
        ]);
        return Message(model.To, Format("Follow.Statement.Subject", model.OrganisationName, model.BillNumber), paragraphs, l["Follow.Statement.Reason"], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// MPs answered on a bill the person follows (design 8.20.1): in the person's rhythm (design 8.24), one part per bill
    /// with every answer not told yet (at once, the morning from Follows:ResponsesAt, or Monday). Each MP's
    /// name (nominative), faction and stance, and the link to the bill's part "Seimo narių atsakymai". Never an explanation's
    /// text, the person's side, a count or anyone else.
    /// </summary>
    public EmailMessage Responses(FollowResponsesEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var lines = model.Responses.Select(MpLine);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Responses.Body", $"{model.BillNumber} · {model.BillTitle}", Day(model.Day)) + "\n" + string.Join("\n", lines),
            Format("Follow.Responses.Read", Link(model.BillPath)),
            l[EmailText.Signature],
        };
        return Message(model.To, Format("Follow.Responses.Subject", model.BillNumber), paragraphs, l["Follow.Reason"], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// A member the person follows published an argument (design 8.25.5): the member's display name, the bill and the link to
    /// the argument and to the member's page. Never the argument's text, its side, the person's side or any count.
    /// </summary>
    public EmailMessage Member(FollowMemberEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Member.Body." + What(model.What), model.MemberName, $"{model.BillNumber} · {model.BillTitle}"),
        };
        if (model.Day is { } published)
        {
            paragraphs.Add(Format("Follow.PublishedOn", Day(published)));
        }

        paragraphs.AddRange(
        [
            Format("Follow.Member.Read." + What(model.What), Link(model.TextPath)),
            Format("Follow.Member.Profile", Link(model.ProfilePath)),
            l[EmailText.Signature],
        ]);
        return Message(model.To, Format("Follow.Member.Subject." + What(model.What), model.MemberName, model.BillNumber), paragraphs, l["Follow.Member.Reason"], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// The "planned" part of a gathered email (design 8.24): what happened on the Seimas agenda, bills put on it and bills whose
    /// date moved, each a line with the date current when the email was made, its stage, and the date before for a move.
    /// </summary>
    public string PlannedPart(IReadOnlyList<FollowPlannedEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var groups = new List<string>();
        var added = items.Where(m => m.MovedFrom is null).ToList();
        if (added.Count > 0)
        {
            groups.Add(l["Gathered.Planned.Title"] + "\n" + string.Join("\n", added.Select(m => Format("Gathered.Planned.Line", $"{m.BillNumber} · {m.BillTitle}", PlannedWhen(m)) + Of(m.Tags) + BillLinkLine(m.BillPath))));
        }

        var moved = items.Where(m => m.MovedFrom is not null).ToList();
        if (moved.Count > 0)
        {
            groups.Add(l["Gathered.Planned.MovedTitle"] + "\n" + string.Join("\n", moved.Select(m => Format("Gathered.Planned.MovedLine", $"{m.BillNumber} · {m.BillTitle}", PlannedWhen(m), Day(m.MovedFrom!.Value)) + Of(m.Tags) + BillLinkLine(m.BillPath))));
        }

        groups.Add(l["Follow.Planned.Moves"]);
        return string.Join("\n\n", groups);
    }

    /// <summary>A planned line's date and, where known, its stage: "2026-12-01, etapas: svarstymas".</summary>
    private string PlannedWhen(FollowPlannedEmail m) => m.Stage is { } stage ? Format("Gathered.Planned.DateStage", Day(m.Date), l["Stage." + stage]) : Day(m.Date);

    /// <summary>The "voted" part: a line per vote with its day, the result, the official note and how the followed MPs voted.</summary>
    public string VotedPart(IReadOnlyList<FollowVotedEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m =>
        {
            var result = m.IsConsensus ? (string)l["Follow.Voted.Consensus"] : Format("Follow.Voted.Result", Number(m.For), Number(m.Against), Number(m.Abstain));
            var line = Format(
                "Gathered.Voted.Line",
                Day(m.Day),
                $"{m.BillNumber} · {m.BillTitle}" + (m.Stage is { } stage ? " (" + l["Stage." + stage] + ")" : ""),
                result)
                + Of(m.Tags) + "\n  " + Format("Follow.VoteLink", Link(m.VotePath));
            if (!string.IsNullOrWhiteSpace(m.OfficialNote))
            {
                line += "\n  " + Format("Follow.Voted.Note", m.OfficialNote);
            }

            return m.Mps.Count == 0
                ? line
                : line + "\n  " + l["Follow.Voted.Mps"] + "\n" + string.Join("\n", m.Mps.Select(c => "  " + Format("Follow.Voted.Mp", c.Name, l["Choice." + (c.Choice ?? "none")])));
        });
        var part = l["Gathered.Voted.Title"] + "\n" + string.Join("\n", lines);
        return items.Any(m => m is { Stage: BillStages.Adoption, Tags: null }) ? part + "\n" + FinishedLine("Gathered.Finished") : part;
    }

    /// <summary>
    /// The part of bills the Seimas no longer considers (design 8.1 step 6): a line per bill with the day, what happened and the
    /// bill's page, and the source under it. Right after the votes, under the same switch.
    /// </summary>
    public string ClosedPart(IReadOnlyList<FollowClosedEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format("Gathered.Closed.Line." + ClosedReason(m.Reason), Day(m.Day), $"{m.BillNumber} · {m.BillTitle}")
            + Of(m.Tags) + BillLinkLine(m.BillPath) + "\n  " + Format("Follow.Closed.Source", m.SourceUrl));
        var part = l["Gathered.Closed.Title"] + "\n" + string.Join("\n", lines);
        return items.Any(m => m.Tags is null) ? part + "\n" + FinishedLine("Gathered.Finished") : part;
    }

    /// <summary>The statements' part: a line per statement with the day it became public, the organisation and its label, and the stance.</summary>
    public string StatementPart(IReadOnlyList<FollowStatementEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format(
            "Gathered.Statement.Line",
            m.Day is { } day ? Day(day) : "",
            m.OrganisationName,
            Label(m.ConfirmedBy, m.ConfirmedDomain),
            $"{m.BillNumber} · {m.BillTitle}",
            l["Follow.Stance." + m.Stance]).TrimStart()
            + BillLinkLine(m.BillPath));
        return l["Gathered.Statement.Title"] + "\n" + string.Join("\n", lines);
    }

    /// <summary>The answers' part: per bill, the day and the link, then each MP with faction and stance; never an explanation.</summary>
    public string ResponsesPart(IReadOnlyList<FollowResponsesEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format("Gathered.Responses.Line", Day(m.Day), $"{m.BillNumber} · {m.BillTitle}", Link(m.BillPath)) + "\n"
            + string.Join("\n", m.Responses.Select(r => "  " + MpLine(r))));
        return l["Gathered.Responses.Title"] + "\n" + string.Join("\n", lines);
    }

    /// <summary>The followed members' part (design 8.25.5): per argument the member's name, the bill and the link; never the text or its side.</summary>
    public string MemberPart(IReadOnlyList<FollowMemberEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format("Gathered.Member.Line." + What(m.What), m.MemberName, $"{m.BillNumber} · {m.BillTitle}", m.Day is { } day ? Day(day) : "").Replace("–  ", "– ", StringComparison.Ordinal)
            + BillLinkLine(m.TextPath));
        return l["Gathered.Member.Title"] + "\n" + string.Join("\n", lines);
    }

    /// <summary>
    /// The comments' part (design 8.23.9, 8.24): a line per argument of the person's that got comments, the bill and the link.
    /// Never a comment's text, its writer, how many, or anything about "Sutinku".
    /// </summary>
    public string CommentsPart(IReadOnlyList<CommentNoticeEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        // One line per argument (design 8.23.9), with the latest day if two things in one email name it.
        var lines = items.SelectMany(m => m.Arguments)
            .GroupBy(a => a.Path, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(a => a.Day).First())
            .Select(a => "– " + CommentLine(a));
        return l["Gathered.Comments.Title"] + "\n" + string.Join("\n", lines);
    }

    /// <summary>Why a record closed without a final vote: one of <see cref="ClosingReasons.WithoutVote"/>, <c>rejected</c> for anything unknown.</summary>
    internal static string ClosedReason(string? reason) => reason is not null && ClosingReasons.WithoutVote.Contains(reason) ? reason : ClosingReasons.Rejected;

    /// <summary>A followed member's text: a comment, or an argument (also for anything unknown).</summary>
    private static string What(string? what) => what == MemberTextKinds.Comment ? MemberTextKinds.Comment : MemberTextKinds.Argument;

    /// <summary>An organisation's label (design 8.14.14), alone and in the gathered email alike.</summary>
    private string Label(string? confirmedBy, string? domain) => confirmedBy switch
    {
        ConfirmationKinds.Domain => Format("Follow.OrgLabel.domain", domain ?? ""),
        ConfirmationKinds.Moderator => l["Follow.OrgLabel.moderator"],
        _ => l["Follow.OrgLabel.none"],
    };

    /// <summary>One MP's answer (design 8.20.1): the name, the faction where known, and the stance; alone and in the gathered email alike.</summary>
    private string MpLine(FollowedResponse r) => r.Faction is { Length: > 0 } faction
        ? Format("Follow.Responses.MpWithFaction", r.Name, faction, l["Follow.Responses.Stance." + r.Stance])
        : Format("Follow.Responses.Mp", r.Name, l["Follow.Responses.Stance." + r.Stance]);

    /// <summary>
    /// New comments under the person's own arguments (design 8.23.9): one line per argument (the bill and the link to the
    /// argument). Never a comment's text, its writer, how many, or anything about "Sutinku".
    /// </summary>
    public EmailMessage Comments(CommentNoticeEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var lines = model.Arguments.Select(CommentLine);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            l[model.Arguments.Count == 1 ? "Comments.Notice.Body.One" : "Comments.Notice.Body.Many"] + "\n" + string.Join("\n", lines),
            l[EmailText.Signature],
        };
        return Message(model.To, l["Comments.Notice.Subject"], paragraphs, l[model.Arguments.Count == 1 ? "Comments.Notice.Reason.One" : "Comments.Notice.Reason.Many"], model.AccountPath, model.StopToken);
    }

    /// <summary>
    /// What became of a proposal the person supports (design 8.33.8): the proposal, its bill and a line for each thing known. Nothing
    /// in it says that the person supports it, which is a political opinion: the footer names only their settings.
    /// </summary>
    public EmailMessage Proposal(ProposalNewsEmail model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var paragraphs = new List<string>
        {
            l[EmailText.Greeting],
            Format("Follow.Proposal.Body", model.Title, $"{model.BillNumber} · {model.BillTitle}") + "\n" + string.Join("\n", ProposalLines(model).Select(line => "– " + line)),
            Format("Follow.Proposal.Link", Link(model.ProposalPath)),
        };
        if (model.TitleByAi)
        {
            paragraphs.Add(l["Follow.Proposal.Ai"]);
        }

        paragraphs.Add(l[EmailText.Signature]);
        return Message(model.To, Format("Follow.Proposal.Subject", model.BillNumber), paragraphs, l["Gathered.Reason"], model.AccountPath, model.StopToken);
    }

    /// <summary>The proposals' part of a gathered email (design 8.33.8): each proposal with its bill, what became of it and its link.</summary>
    public string ProposalsPart(IReadOnlyList<ProposalNewsEmail> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var lines = items.Select(m => Format("Gathered.Proposals.Line", m.Title, $"{m.BillNumber} · {m.BillTitle}")
            + string.Concat(ProposalLines(m).Select(line => "\n  " + line)) + "\n  " + Format("Follow.Proposal.Link", Link(m.ProposalPath)));
        var part = l["Gathered.Proposals.Title"] + "\n" + string.Join("\n", lines);
        return items.Any(m => m.TitleByAi) ? part + "\n\n" + l["Digest.Proposals.Ai"] : part;
    }

    private IEnumerable<string> ProposalLines(ProposalNewsEmail model)
    {
        var ended = model.Lines.Any(n => n.Kind is ProposalNewsKinds.FinalVote or ProposalNewsKinds.BillRejected or ProposalNewsKinds.BillWithdrawn);
        var lines = model.Lines.Select(n => ProposalLine(n, ended));
        return model.NotKnown ? lines.Append(l["Follow.Proposal.NotKnown"]) : lines;
    }

    private string ProposalLine(ProposalNewsLine line, bool ended)
    {
        var day = line.On is { } on ? Day(on) : "";
        switch (line.Kind)
        {
            case ProposalNewsKinds.Opinion:
                var opinion = Format("Follow.Proposal.Opinion", Opinions(line.Opinions ?? []));
                return ended ? opinion : opinion + " " + l["Follow.Proposal.OpinionNext"];
            case ProposalNewsKinds.Withdrawn:
                return l["Follow.Proposal.Withdrawn"];
            case ProposalNewsKinds.BillRejected:
                return Format("Follow.Proposal.BillRejected", day);
            case ProposalNewsKinds.BillWithdrawn:
                return Format("Follow.Proposal.BillWithdrawn", day);
            case ProposalNewsKinds.FinalVote:
                var vote = Format("Follow.Proposal.FinalVote", day);
                return line.IsConsensus ? vote + " " + l["Follow.Voted.Consensus"]
                    : line.For is null ? vote
                    : vote + " " + Format("Follow.Voted.Result", Number(line.For), Number(line.Against), Number(line.Abstain));
            default:
                var decided = line.Part is { } part
                    ? Format("Follow.Proposal.Part." + line.Outcome, day, part)
                    : Format("Follow.Proposal.Decided." + line.Outcome + (line is { Outcome: ProposalOutcomes.Rejected, AtAdoption: true } ? ".adoption" : ""), day);
                return line.MayReturn ? decided + " " + l["Follow.Proposal.MayReturn"] : decided;
        }
    }

    /// <summary>"nepritarti", or "pritarti (3 straipsnis), nepritarti (5 straipsnis, kita dalis)", as on the bill's page.</summary>
    private string Opinions(IReadOnlyList<ProposalOpinionPart> opinions) =>
        string.Join(", ", opinions.GroupBy(o => o.Opinion).Select(g =>
        {
            var parts = g.Where(o => o.Part is not null).Select(o => o.Part == ProposalParts.Other ? l["Follow.Proposal.Opinion.other"].Value : o.Part!).ToList();
            var said = l["Follow.Proposal.Opinion." + g.Key].Value;
            return parts.Count == 0 ? said : $"{said} ({string.Join(", ", parts)})";
        }));

    private string CommentLine(CommentedArgumentLine a) =>
        Format("Comments.Notice.Line", $"{a.BillNumber} · {a.BillTitle}", Link(a.Path), a.Day is { } day ? Day(day) : "").TrimStart();

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "–";

    /// <summary>
    /// A part's line leads somewhere on its own indented line, "Projektas: https://…" (design 8.24): the HTML part then shows
    /// the label as the link, as every other email does, and no long address is printed after a sentence.
    /// </summary>
    private string BillLinkLine(string path) => "\n  " + Format("Follow.BillLink", Link(path));

    /// <summary>
    /// Design 8.11.2: where the person stops following the bills the Seimas has finished, at once ("Nebesekti visų baigtų" on the
    /// account screen); a plain link, which needs the person signed in, never a token.
    /// </summary>
    private string FinishedLine(string key = "Follow.Finished") => Format(key, Link(AccountScreens.FinishedFollows));

    private string Link(string path) => SiteLinks.Absolute(site.Value.Address, path);

    private string Format(string key, params object?[] values) => l.Format(key, values);

    /// <summary>
    /// An email of the rhythm (design 8.24.1, owner 2026-11-17): the footer says <paramref name="reason"/>, links "Keisti
    /// periodiškumą" to <paramref name="accountPath"/> and "atsisakyti laiškų" to the stop page, and the headers carry the stop.
    /// </summary>
    private EmailMessage Message(string to, string subject, IReadOnlyList<string> paragraphs, string reason, string accountPath, string? stopToken) =>
        EmailLayout.BuildNotice(l, site.Value.Address, to, subject, paragraphs, reason, accountPath, stopToken);
}