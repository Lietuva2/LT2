namespace Lt2.Web.Client.Parliament;

/// <summary>The mark of an MP's choice or a faction's position (design 8.16.3): for, against, neutral, or the hollow mark for no vote.</summary>
public static class ChoiceMarks
{
    public static string Class(string? code) => code switch
    {
        BallotChoices.For => "choice choice--for",
        BallotChoices.Against => "choice choice--against",
        BallotChoices.DidNotVote or FactionPositions.Free or FactionPositions.NobodyVoted => "choice choice--absent",
        _ => "choice",
    };
}
