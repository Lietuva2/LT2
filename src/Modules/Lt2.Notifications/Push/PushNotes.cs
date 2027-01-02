using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lt2.Notifications.Follows;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;

namespace Lt2.Notifications.Push;

/// <summary>What a phone shows (design 8.34): a title, a line or more under it, and the page a press opens.</summary>
/// <param name="Path">A path on the site.</param>
internal sealed record PushNote(string Title, string Body, string Path)
{
    // Lithuanian letters as they are: escaped ones would take six bytes each of the little a message holds.
    private static readonly JsonSerializerOptions Written = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The message as sent: the form Safari shows by itself ("Declarative Web Push": the mark 8030 and a notification with the
    /// full address to open), which <c>push-worker.js</c> reads in the other browsers. <paramref name="tag"/>: a message that
    /// comes twice replaces itself.
    /// </summary>
    public string Json(string site, string tag) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["web_push"] = 8030,
        ["notification"] = new Dictionary<string, string>
        {
            ["title"] = Title,
            ["body"] = Body,
            ["navigate"] = SiteLinks.Absolute(site, Path),
            ["lang"] = "lt",
            ["dir"] = "ltr",
            ["tag"] = tag,
        },
    }, Written);
}

/// <summary>
/// The notifications' words (design 8.34), written from what the email about the same thing would hold, so a phone is never told
/// more than an email is: never the person's side, a bill's counts, a comment's words, or that the person supports a proposal.
/// </summary>
internal sealed class PushNotes(IStringLocalizer<EmailTemplates> l)
{
    /// <summary>A bill's title is cut to about this many characters: a phone shows two or three lines.</summary>
    private const int TitleShown = 160;

    /// <summary>At most this many lines when several things come in one notification.</summary>
    private const int LinesShown = 4;

    /// <summary>Said once, when notifications are turned on: it also shows that they arrive.</summary>
    public PushNote Welcome() => new(l["Push.Welcome.Title"], l["Push.Welcome.Body"], AccountScreens.PhoneNotices);

    /// <summary>One thing alone, or several of a run gathered: they open their bill's page, or the front page when they are of several bills.</summary>
    public PushNote Of(IReadOnlyList<OutboxMessage> things)
    {
        ArgumentNullException.ThrowIfNull(things);
        var notes = things.Select(One).ToList();
        if (notes.Count == 1)
        {
            return notes[0].Note;
        }

        var lines = notes.Take(LinesShown).Select(n => n.Number + ": " + n.Note.Title).ToList();
        if (notes.Count > LinesShown)
        {
            lines.Add("…");
        }

        return new PushNote(Format("Push.Many.Title", notes.Count), string.Join("\n", lines), notes.Select(n => n.Number).Distinct(StringComparer.Ordinal).Count() == 1 ? FollowEvents.BillPath(notes[0].Number) : "/");
    }

    private (string Number, PushNote Note) One(OutboxMessage thing) => thing.Kind switch
    {
        MessageKinds.FollowPlannedEmail => Planned(Read<FollowPlannedEmail>(thing)),
        MessageKinds.FollowVotedEmail => Voted(Read<FollowVotedEmail>(thing)),
        MessageKinds.FollowClosedEmail => Closed(Read<FollowClosedEmail>(thing)),
        MessageKinds.FollowResponsesEmail => Responses(Read<FollowResponsesEmail>(thing)),
        MessageKinds.FollowProposalsEmail => NewProposals(Read<FollowProposalsEmail>(thing)),
        MessageKinds.FollowTagBillEmail => TagBill(Read<FollowTagBillEmail>(thing)),
        MessageKinds.FollowCommitteeEmail => Committee(Read<FollowCommitteeEmail>(thing)),
        MessageKinds.FollowStatementEmail => Statement(Read<FollowStatementEmail>(thing)),
        MessageKinds.FollowMemberEmail => Member(Read<FollowMemberEmail>(thing)),
        MessageKinds.CommentNoticeEmail => Comments(Read<CommentNoticeEmail>(thing).Arguments[0]),
        MessageKinds.ProposalNewsEmail => Proposal(Read<ProposalNewsEmail>(thing)),
        _ => throw new InvalidOperationException($"No notification is written for the kind '{thing.Kind}'."),
    };

    private (string, PushNote) Planned(FollowPlannedEmail m)
    {
        var title = Format(m.MovedFrom is null ? "Push.Planned.Title" : "Push.Planned.Title.Moved", Day(m.Date)) + (m.Stage is { } stage ? ", " + l["Stage." + stage] : "");
        var bill = Bill(m.BillNumber, m.BillTitle);
        return (m.BillNumber, new PushNote(title, m.MovedFrom is { } before ? bill + "\n" + Format("Push.Planned.Before", Day(before)) : bill, m.BillPath));
    }

    private (string, PushNote) Voted(FollowVotedEmail m)
    {
        var title = m.IsConsensus ? l["Push.Voted.Consensus"]
            : m.For is null ? l["Push.Voted.NoResult"]
            : Format("Push.Voted.Title", m.For, m.Against ?? 0, m.Abstain ?? 0);
        var body = Bill(m.BillNumber, m.BillTitle) + (m.Stage is { } stage ? "\n" + Format("Follow.Stage", l["Stage." + stage]) : "");
        return (m.BillNumber, new PushNote(title, string.IsNullOrWhiteSpace(m.OfficialNote) ? body : body + "\n" + Format("Follow.Voted.Note", Cut(m.OfficialNote)), m.VotePath));
    }

    private (string, PushNote) Closed(FollowClosedEmail m) =>
        (m.BillNumber, new PushNote(l["Push.Closed." + FollowTemplates.ClosedReason(m.Reason)], Bill(m.BillNumber, m.BillTitle), m.BillPath));

    private (string, PushNote) Responses(FollowResponsesEmail m)
    {
        var title = m.Responses is [var only]
            ? Format("Push.Responses.One", only.Name, l["Follow.Responses.Stance." + only.Stance])
            : Format("Push.Responses.Many", m.Responses.Count);
        return (m.BillNumber, new PushNote(title, Bill(m.BillNumber, m.BillTitle), m.BillPath));
    }

    private (string, PushNote) NewProposals(FollowProposalsEmail m) =>
        (m.BillNumber, new PushNote(Format("Push.Proposals." + LithuanianCounts.Pick(m.Count, "One", "Few", "Many"), m.Count), Bill(m.BillNumber, m.BillTitle), m.ProposalsPath));

    private (string, PushNote) TagBill(FollowTagBillEmail m) =>
        (m.BillNumber, new PushNote(Format("Push.TagBill", FollowTemplates.Tags(m.Tags)), Bill(m.BillNumber, m.BillTitle), m.BillPath));

    private (string, PushNote) Committee(FollowCommitteeEmail m) =>
        (m.BillNumber, new PushNote(Format("Push.Committee", Day(m.Day)), Bill(m.BillNumber, m.BillTitle) + "\n" + m.CommitteeName, m.BillPath));

    private (string, PushNote) Statement(FollowStatementEmail m) =>
        (m.BillNumber, new PushNote(Format("Push.Statement", Cut(m.OrganisationName), l["Follow.Stance." + m.Stance]), Bill(m.BillNumber, m.BillTitle), m.BillPath));

    private (string, PushNote) Member(FollowMemberEmail m) =>
        (m.BillNumber, new PushNote(Format("Push.Member." + m.What, m.MemberName), Bill(m.BillNumber, m.BillTitle), m.TextPath));

    /// <summary>The job makes one notice an argument, so there is one line.</summary>
    private (string, PushNote) Comments(CommentedArgumentLine a) =>
        (a.BillNumber, new PushNote(l["Push.Comments"], Bill(a.BillNumber, a.BillTitle), a.Path));

    /// <summary>
    /// What became of a supported proposal: the last thing known of it. Not the proposal's own title: a locked screen then says no
    /// more than that the person has news of the bill (design 8.34.1).
    /// </summary>
    private (string, PushNote) Proposal(ProposalNewsEmail m)
    {
        var last = m.Lines[^1];
        var title = last.Kind switch
        {
            ProposalNewsKinds.Opinion => l["Push.Proposal.Opinion"],
            ProposalNewsKinds.Withdrawn => l["Push.Proposal.Withdrawn"],
            ProposalNewsKinds.FinalVote => l["Push.Proposal.FinalVote"],
            ProposalNewsKinds.BillRejected => l["Push.Closed.rejected"],
            ProposalNewsKinds.BillWithdrawn => l["Push.Closed.withdrawn"],
            _ => l[last.Part is null ? "Push.Proposal.Decided." + last.Outcome : "Push.Proposal.Part"],
        };
        return (m.BillNumber, new PushNote(title, Bill(m.BillNumber, m.BillTitle), m.ProposalPath));
    }

    private static T Read<T>(OutboxMessage thing) =>
        thing.Payload.Deserialize<T>(JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"Empty payload of kind '{thing.Kind}'.");

    private static string Bill(string number, string title) => number + " · " + Cut(title);

    private static string Cut(string text) => TextExcerpt.Of(text, TitleShown, 20) is { Rest: not null } cut ? cut.Shown + "…" : text;

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private string Format(string key, params object?[] values) => l.Format(key, values);
}
