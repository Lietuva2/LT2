// The codes of "Veikla" (design 8.35): what its news and a member's own activity are made of.
namespace Lt2.Vocabulary;

/// <summary>What happened, in "Naujienos" (design 8.35.1).</summary>
public static class NewsKinds
{
    /// <summary>A bill with a followed tag was registered (design 8.11.9).</summary>
    public const string Registered = "registered";

    /// <summary>A followed bill has a planned sitting of the Seimas.</summary>
    public const string Planned = "planned";

    /// <summary>A followed bill is on its main committee's agenda.</summary>
    public const string Committee = "committee";

    /// <summary>The Seimas held a stage vote on a followed bill.</summary>
    public const string Voted = "voted";

    /// <summary>A followed bill ended without a final vote: rejected, withdrawn, or adopted in a secret ballot.</summary>
    public const string Closed = "closed";

    /// <summary>Proposals to change a followed bill were registered.</summary>
    public const string Proposals = "proposals";

    /// <summary>Something became of a proposal the member supports.</summary>
    public const string Proposal = "proposal";

    /// <summary>An MP answered on a followed bill, or a followed MP on any.</summary>
    public const string Response = "response";

    /// <summary>A followed organisation published its position.</summary>
    public const string Statement = "statement";

    /// <summary>A followed member published an argument.</summary>
    public const string Argument = "argument";

    /// <summary>A followed member published a comment.</summary>
    public const string Comment = "comment";

    /// <summary>Someone commented under the member's own argument.</summary>
    public const string Commented = "commented";

    /// <summary>Someone commented under the answer of the MP the member speaks for.</summary>
    public const string AnswerCommented = "answer-commented";

    /// <summary>Something became of a proposal made by the MP the member speaks for.</summary>
    public const string OwnProposal = "own-proposal";

    /// <summary>An argument or a comment names a proposal made by the MP the member speaks for.</summary>
    public const string ProposalNamed = "proposal-named";

    /// <summary>An argument or a comment mentions the MP the member speaks for (design 8.36).</summary>
    public const string MpMentioned = "mp-mentioned";

    /// <summary>An argument or a comment mentions the member themselves, who has a public profile (design 8.36).</summary>
    public const string Mentioned = "mentioned";
}

/// <summary>
/// What a piece of news is about (design 8.35.1): the one thing on the site it stands for, so that whatever can be done with
/// that thing can be offered beside the news.
/// </summary>
public static class NewsTargets
{
    /// <summary>A bill; id: its number.</summary>
    public const string Bill = "bill";

    /// <summary>A vote of the Seimas; id: the vote's.</summary>
    public const string Vote = "vote";

    /// <summary>A proposal to change a bill.</summary>
    public const string Proposal = "proposal";

    /// <summary>A member's argument (as <see cref="CommentKinds.Reason"/>, what a comment stands under).</summary>
    public const string Reason = CommentKinds.Reason;

    /// <summary>An organisation's statement.</summary>
    public const string Statement = CommentKinds.Statement;

    /// <summary>An MP's response.</summary>
    public const string Response = CommentKinds.Response;

    /// <summary>A comment.</summary>
    public const string Comment = "comment";
}

/// <summary>What a member did, in "Mano veikla" (design 8.35.2).</summary>
public static class OwnActivityKinds
{
    /// <summary>The side the member asks for on a bill now.</summary>
    public const string Side = "side";

    public const string Argument = "argument";

    public const string Comment = "comment";

    /// <summary>A proposal the member supports.</summary>
    public const string Proposal = "proposal";
}
