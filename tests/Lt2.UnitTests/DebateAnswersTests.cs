using Lt2.Parliament.Import.Debates;
using Lt2.Vocabulary;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.29.4: the provider's answer for a debate in the prompt's fixed form, a block per speaker with the motive and the
/// summary; anything else is invalid and nothing is saved.
/// </summary>
public sealed class DebateAnswersTests
{
    private const string Two = """
        [1]
        Motyvai: nenurodyta
        Santrauka: Pristatė komiteto išvadą; komitetas pritarė projektui.

        [2]
        Motyvai: už
        Santrauka: Motyvuodama už sakė, kad saugumas kainuoja,
        bet nieko nedarymas kainuotų brangiau.
        """;

    [Fact]
    public void A_block_for_every_speaker_is_read_with_its_motive_and_summary()
    {
        var answer = DebateAnswers.Read(Two, 2);

        answer.Kind.ShouldBe(DebateAnswerKind.Valid);
        answer.Lines.ShouldBe([
            new DebateAnswerLine(null, "Pristatė komiteto išvadą; komitetas pritarė projektui."),
            new DebateAnswerLine(DebateMotives.For, "Motyvuodama už sakė, kad saugumas kainuoja, bet nieko nedarymas kainuotų brangiau."),
        ]);
    }

    [Fact]
    public void Blocks_out_of_order_and_an_empty_summary_are_read_by_their_numbers()
    {
        var answer = DebateAnswers.Read("[2]\nMotyvai: prieš\nSantrauka: Sakė, kad nepritaria.\n\n[1]\nMotyvai: nenurodyta\nSantrauka:", 2);

        answer.Kind.ShouldBe(DebateAnswerKind.Valid);
        answer.Lines.ShouldBe([new DebateAnswerLine(null, ""), new DebateAnswerLine(DebateMotives.Against, "Sakė, kad nepritaria.")]);
    }

    [Fact]
    public void The_not_found_sentence_is_its_own_answer() =>
        DebateAnswers.Read("„Stenogramoje šio klausimo nerasta.“", 3).Kind.ShouldBe(DebateAnswerKind.NotFound);

    [Theory]
    [InlineData(3, "a speaker missing")]
    [InlineData(1, "a speaker too many")]
    public void Another_number_of_blocks_is_invalid(int speakers, string why) =>
        DebateAnswers.Read(Two, speakers).Kind.ShouldBe(DebateAnswerKind.Invalid, why);

    [Fact]
    public void Text_outside_the_blocks_a_repeated_speaker_an_unknown_motive_a_long_or_no_summary_is_invalid()
    {
        DebateAnswers.Read("Štai santraukos:\n\n" + Two, 2).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read("[1]\nMotyvai: už\nSantrauka: A.\n\n[1]\nMotyvai: už\nSantrauka: B.", 2).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read("[1]\nMotyvai: galbūt\nSantrauka: A.", 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read("[1]\nMotyvai: už\nSantrauka: " + new string('a', 601), 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read("[1]\nMotyvai: už\nSantrauka:\n\n[2]\nMotyvai: nenurodyta\nSantrauka:", 2).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read("", 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
    }

    [Fact]
    public void A_try_waits_a_day_seven_after_not_found_and_never_after_a_save()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        DebateSummaryRules.NextAt(DebateAttemptOutcomes.NoPart, now).ShouldBe(now.AddDays(1));
        DebateSummaryRules.NextAt(DebateAttemptOutcomes.Failed, now).ShouldBe(now.AddDays(1));
        DebateSummaryRules.NextAt(DebateAttemptOutcomes.NotFound, now).ShouldBe(now.AddDays(7));
        DebateSummaryRules.NextAt(DebateAttemptOutcomes.Saved, now).ShouldBeNull();
    }
}
