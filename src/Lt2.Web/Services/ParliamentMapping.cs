using Lt2.Api.Contracts.Meta;
using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament;

namespace Lt2.Web.Services;

/// <summary>
/// The Parliament module's answers as the API contracts write them: one method per module record, each field named once,
/// so a field added to a page is the module's record, the contract's and one line here. The module and the contracts keep
/// their own records (a module never references the contracts); what the host composes from other modules (readable titles,
/// followers, a planned date) is added by the handlers (<see cref="ParliamentReads"/>), not here.
/// </summary>
internal static class ParliamentMapping
{
    public static TermResponse ToResponse(this TermInfo t) => new(t.Id, t.Name, t.From, t.To);

    public static BodyLink ToResponse(this BodyRef b) => new(b.Slug, b.Name, b.Kind);

    public static MpLink ToResponse(this MpRef m) => new(m.Slug, m.FirstName, m.LastName);

    /// <summary>A proposal with its description and support (design 8.33), which the handler reads (<see cref="ProposalReads"/>).</summary>
    public static BillProposalResponse ToResponse(this ProposalInfo p, SharedKernel.ProposalFacts facts, Lt2.Appeals.ProposalSupportCount support) =>
        new(p.Id, p.RegisteredOn, p.Revision, p.Url, p.Withdrawn, p.Authors.Select(a => new ProposalAuthorResponse(a.Name, a.Mp?.ToResponse())).ToList(), p.Institution)
        {
            Title = facts.Title,
            Text = facts.Text,
            Source = facts.Source,
            Supporters = support.Supporters,
            Against = support.Against,
            Confirmed = support.Confirmed,
            Decisions = facts.Decisions.Select(d => new ProposalDecisionResponse(d.Outcome, d.Part, d.On, d.VoteId, d.AtAdoption)).ToList(),
            Opinion = facts.Opinion is { } o
                ? new ProposalOpinionResponse(o.Parts.Select(p => new ProposalOpinionPartResponse(p.Opinion, p.Part)).ToList(), o.Url) : null,
            ConsideredOn = facts.ConsideredOn,
        };

    /// <summary>The proposal a vote was on (design 8.18).</summary>
    public static VoteProposalResponse ToResponse(this ProposalInfo p, SharedKernel.VotedProposalFact voted) =>
        new(p.Id, voted.Proposal.BillNumber, voted.Part, p.RegisteredOn, p.Url, p.Authors.Select(a => new ProposalAuthorResponse(a.Name, a.Mp?.ToResponse())).ToList(), p.Institution)
        {
            Title = voted.Proposal.Title,
            Text = voted.Proposal.Text,
            Source = voted.Proposal.Source,
        };

    public static SideProposalResponse? ToResponse(this SharedKernel.SideProposal? p) => p is null ? null : new(p.Id, p.Title, p.TitleByAi, p.Supporters);

    /// <summary>Design 8.29.3: a vote's debate as its page and the API give it.</summary>
    public static DebateResponse ToResponse(this DebateInfo d) =>
        new(d.From, d.To, d.StenogramUrl, d.Source, d.WrittenAt, d.Speakers.Select(s => new DebateSpeakerResponse(
            s.Key, s.Mp?.ToResponse(), s.Name, s.Role, s.FactionLabel, s.Column, s.Basis, s.Choice, s.Motive, s.Text, s.Speeches,
            s.Reply is { } r ? new DebateReplyResponse(r.Key, r.Mp?.ToResponse(), r.Name, r.Role, r.FactionLabel, r.Text) : null)).ToList());

    public static MpListItem ToResponse(this MpSummary m) =>
        new(m.Slug, m.FirstName, m.LastName, m.Gender, m.Sitting, m.Faction?.ToResponse(), m.NominatingParty) { OutsideFactions = m.OutsideFactions };

    public static MandateResponse ToResponse(this MandateInfo m) =>
        new(m.From, m.To, m.NominatingParty, m.ElectedHow, m.Constituency, m.TermsServed);

    public static MembershipResponse ToResponse(this MembershipInfo m) => new(m.Body.ToResponse(), m.Role, m.From, m.To, m.Current);

    public static ContactResponse ToResponse(this ContactInfo c) => new(c.Kind, c.Value);

    public static MpStatisticsResponse ToResponse(this MpStatisticsInfo s) =>
        new(s.VotesHeld, s.VotesTakenPart, s.Participation, s.VotesWithFactionPosition, s.VotedWithFaction, s.WithFaction, s.FreeVotes);

    public static BodyListItem ToResponse(this BodySummary b) => new(b.Slug, b.Name, b.Kind, b.Members);

    public static BodyMemberResponse ToResponse(this BodyMember m) => new(m.Mp.ToResponse(), m.Role, m.From, m.To, m.Current);

    public static BillListItem ToResponse(this BillSummary b) => new(b.Number, b.Title, b.LastVoteAt);

    /// <summary>A vote's bill carries no readable title here; the handler adds it (<see cref="ParliamentReads"/>, design 8.13.1).</summary>
    public static VoteLink ToResponse(this VoteRef v) =>
        new(v.Id, v.HeldAt, v.Wording, v.Kind, v.Stage, v.IsConsensus, v.HasResult, v.Bill is { } b ? new BillLink(b.Number, b.Title) : null, v.OtherBills());

    /// <summary>How many bills a vote on a group of items (design 7.2) is on besides the one its row names.</summary>
    public static int OtherBills(this VoteRef v) => v.Bill is null ? 0 : Math.Max(0, v.Bills.Count - 1);

    public static FactionSplitResponse ToResponse(this FactionSplit s) =>
        new(s.Label, s.Faction?.ToResponse(), s.Position, s.For, s.Against, s.Abstain, s.DidNotVote);

    public static FactionVoteResponse ToResponse(this FactionVote v) => new(v.Vote.ToResponse(), v.Split.ToResponse());

    public static MpVoteResponse ToResponse(this MpVote v) => new(v.Vote.ToResponse(), v.Choice, v.Faction?.ToResponse());

    /// <summary>A vote's totals as the API writes them (the agenda's recent stage results use it too).</summary>
    public static VoteTotalsResponse ToResponse(this VoteTotalsInfo t) => new(t.For, t.Against, t.Abstain, t.Voted, t.Seats);

    public static VoteSummaryResponse ToResponse(this VoteSummary v) => new(v.Vote.ToResponse(), v.Totals.ToResponse(), v.OfficialNote) { AdoptedByStatus = v.AdoptedByStatus };

    public static VoteListItem ToResponse(this VoteHistoryItem i) => new(i.Summary.ToResponse(), i.AgendaItemTitle);

    public static BallotResponse ToResponse(this BallotInfo b) => new(b.Mp.ToResponse(), b.FactionLabel, b.Choice);

    public static ImportSourceResponse ToResponse(this ImportsInfo i, string source) => new(source, i.LastSuccessAt, i.LastRunAt, i.LastRunStatus);

    /// <summary>Design 7.2: a vote's classification as the moderators see it.</summary>
    public static VoteClassificationResponse ToResponse(this VoteClassificationState s) =>
        new(s.VoteId, s.Kind, s.Stage, s.RulesKind, s.RulesStage, s.Corrected, s.CorrectedAt, s.Statement, s.ClosesRecord);
}
