using Lt2.Parliament.Domain;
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
    public void An_answer_is_read_with_the_number_of_who_gave_it_or_the_name_of_someone_not_listed()
    {
        var answer = DebateAnswers.Read("""
            [1]
            Motyvai: nenurodyta
            Santrauka: Pristatė pataisą.
            Atsakė:
            Atsakymas:

            [2]
            Motyvai: nenurodyta
            Santrauka: Klausė, kada įsigalios pataisa.
            Atsakė: 1
            Atsakymas: Atsakė, kad planuojama nuo sausio 1 d.,
            todėl prašoma skubos.

            [3]
            Motyvai: už
            Santrauka: Klausė apie tarifą.
            Atsakė: R. Mockutė
            Atsakymas: Atsakė, kad tarifas nesikeičia.
            """, 3);

        answer.Kind.ShouldBe(DebateAnswerKind.Valid);
        answer.Lines.ShouldBe([
            new DebateAnswerLine(null, "Pristatė pataisą."),
            new DebateAnswerLine(null, "Klausė, kada įsigalios pataisa.", new DebateAnswerReply(0, null, "Atsakė, kad planuojama nuo sausio 1 d., todėl prašoma skubos.")),
            new DebateAnswerLine(DebateMotives.For, "Klausė apie tarifą.", new DebateAnswerReply(null, "R. Mockutė", "Atsakė, kad tarifas nesikeičia.")),
        ]);
        string[] keys = ["mp:1", "mp:2", "mp:3"];
        answer.Lines[1].Reply!.KeyIn(keys).ShouldBe("mp:1");
        answer.Lines[2].Reply!.KeyIn(keys).ShouldBe("name:R. Mockutė");
    }

    [Theory]
    [InlineData("Klausė.", "2", "Atsakė.", "by the speaker themselves")]
    [InlineData("Klausė.", "3", "Atsakė.", "by a number not in the list")]
    [InlineData("Klausė.", "", "Atsakė.", "without who gave it")]
    [InlineData("Klausė.", "1", "", "with no text")]
    [InlineData("", "1", "Atsakė.", "to a speaker without a summary")]
    [InlineData("Klausė.", "1 ir 3", "Atsakė.", "by neither a number nor a name")]
    public void An_answer_that_does_not_hold_together_is_invalid(string summary, string by, string reply, string why) =>
        DebateAnswers.Read($"[1]\nMotyvai: nenurodyta\nSantrauka: Pristatė.\n\n[2]\nMotyvai: nenurodyta\nSantrauka: {summary}\nAtsakė: {by}\nAtsakymas: {reply}", 2)
            .Kind.ShouldBe(DebateAnswerKind.Invalid, why);

    [Fact]
    public void An_answer_over_600_characters_or_with_only_one_of_its_lines_is_invalid()
    {
        const string One = "[1]\nMotyvai: nenurodyta\nSantrauka: Klausė.\n";
        DebateAnswers.Read(One + "Atsakė: R. Mockutė\nAtsakymas: " + new string('a', 601), 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read(One + "Atsakė: R. Mockutė", 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
        DebateAnswers.Read(One + "Atsakymas: Atsakė.", 1).Kind.ShouldBe(DebateAnswerKind.Invalid);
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

    [Fact]
    public void Older_summaries_are_written_again_in_at_most_two_tries()
    {
        var first = DebateRules.AnswersSince.AddDays(1);
        DebateSummaryRules.MayRewrite(null, null, first).ShouldBeTrue("a browser agent wrote them: the server never tried");
        DebateSummaryRules.MayRewrite(DebateRules.AnswersSince.AddDays(-1), null, first).ShouldBeTrue("the server's own first summaries");
        DebateSummaryRules.MayRewrite(first, first.AddDays(1), first.AddHours(1)).ShouldBeFalse("it waits");
        DebateSummaryRules.MayRewrite(first, first.AddDays(1), first.AddDays(1)).ShouldBeTrue("the second try");
        DebateSummaryRules.MayRewrite(first.AddDays(1), null, first.AddDays(9)).ShouldBeFalse("no third");
    }
}
