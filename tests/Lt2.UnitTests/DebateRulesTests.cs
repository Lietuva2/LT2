using Lt2.Api.Contracts.Appeals;
using Lt2.Api.Contracts.Parliament;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.29: who spoke in a debate (one card per person, in the order of their first speech), where each card stands (the
/// motive the chair announced, then an MP's ballot, a presenter first, otherwise "Kiti kalbėtojai"), the summaries' source and the
/// stenogram's address.
/// </summary>
public sealed class DebateRulesTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private static SpeechLine Line(long id, long? mp, string name, int minute, string? role = null) =>
        new(mp, name, role, At.AddMinutes(minute), id);

    [Fact]
    public void An_mp_is_keyed_by_the_seimas_id_and_anyone_else_by_the_name_with_single_spaces()
    {
        DebateRules.SpeakerKey(99000001, "Jonas Petraitis").ShouldBe("mp:99000001");
        DebateRules.SpeakerKey(null, "  Rūta   Mockutė ").ShouldBe("name:Rūta Mockutė");
    }

    [Fact]
    public void A_speaker_is_one_card_for_all_their_speeches_in_the_order_of_their_first()
    {
        var speakers = DebateRules.Speakers(
        [
            Line(3, 99000001, "Jonas Petraitis", 20),
            Line(1, null, "Rūta Mockutė", 0, "Finansų viceministrė"),
            Line(2, 99000002, "Ona Jonaitienė", 10),
            Line(4, null, "Rūta  Mockutė", 30, "Viceministrė"),
        ]);

        speakers.Select(s => s.Key).ShouldBe(["name:Rūta Mockutė", "mp:99000002", "mp:99000001"]);
        var expert = speakers[0];
        expert.Speeches.ShouldBe(2);
        expert.Role.ShouldBe("Viceministrė", "the post of the latest speech that gives one");
        expert.FirstAt.ShouldBe(At);
        expert.LastAt.ShouldBe(At.AddMinutes(30));
    }

    [Fact]
    public void A_speech_without_a_start_comes_after_those_with_one_in_the_order_of_its_id()
    {
        var speakers = DebateRules.Speakers(
        [
            new SpeechLine(99000001, "Jonas Petraitis", null, null, 5),
            new SpeechLine(99000002, "Ona Jonaitienė", null, null, 4),
            Line(9, null, "Rūta Mockutė", 0),
        ]);

        speakers.Select(s => s.Key).ShouldBe(["name:Rūta Mockutė", "mp:99000002", "mp:99000001"]);
    }

    [Theory]
    [InlineData("for", true, "against", "for", "motive", null)]
    [InlineData("against", false, null, "against", "motive", null)]
    [InlineData(null, true, "for", "for", "ballot", "for")]
    [InlineData(null, true, "against", "against", "ballot", "against")]
    [InlineData(null, true, "abstain", "other", "ballot", "abstain")]
    [InlineData(null, true, "did-not-vote", "other", "ballot", "did-not-vote")]
    [InlineData(null, true, null, "other", "none", null)]
    [InlineData(null, false, null, "presenter", "role", null)]
    public void The_announced_motive_decides_the_column_then_an_mps_ballot_and_presenters_stand_apart(
        string? motive, bool isMp, string? ballot, string column, string basis, string? choice)
    {
        DebateRules.Place(motive, isMp, ballot).ShouldBe(new DebatePlace(column, basis, choice));
    }

    [Theory]
    [InlineData(null, true, "ai")]
    [InlineData("moderator", true, "ai")]
    [InlineData("ai", false, "ai-draft")]
    [InlineData("ai-draft", false, "ai-draft")]
    [InlineData("moderator", false, "moderator")]
    [InlineData(null, false, "moderator")]
    public void An_agents_save_is_ai_a_persons_save_over_ai_text_is_ai_draft_otherwise_moderator(string? before, bool writtenByAi, string after)
    {
        DebateRules.SourceAfterSave(before, writtenByAi).ShouldBe(after);
    }

    [Theory]
    [InlineData("ai", -1, "Klausė, ar tarifas keisis.", null, true)]
    [InlineData("ai", -1, "Sakė, kad pritaria, ir paklausė, kada tai įsigalios.", null, true)]
    [InlineData("ai", -1, "Teiravosi dėl lėšų.", null, true)]
    [InlineData("ai", -1, "Sakė, kad klausimas svarbus.", null, false)]
    [InlineData("ai", -1, "Klausė, ar tarifas keisis.", "Atsakė, kad ne.", false)]
    [InlineData("ai", 0, "Klausė, ar tarifas keisis.", null, false)]
    [InlineData("ai-draft", -1, "Klausė, ar tarifas keisis.", null, false)]
    [InlineData("moderator", -1, "Klausė, ar tarifas keisis.", null, false)]
    public void Only_an_ais_older_summaries_with_a_question_and_no_answer_are_written_again(
        string source, int minutes, string text, string? reply, bool expected)
    {
        DebateRules.IsRewritten(source, DebateRules.AnswersSince.AddMinutes(minutes), [("Pristatė pataisą.", null), (text, reply)]).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(OfficialTextAddressTests.Addresses), MemberType = typeof(OfficialTextAddressTests))]
    public void The_stenograms_address_follows_the_rule_of_the_descriptions_official_text(string? address, bool accepted)
    {
        DebateRules.IsStenogramUrl(address).ShouldBe(accepted);
        OfficialTextAddress.IsAcceptable(address).ShouldBe(accepted);
    }

    [Fact]
    public void A_debate_stands_on_the_stages_result_otherwise_on_the_items_latest_vote()
    {
        static (VoteKind Kind, DateTimeOffset HeldAt, long Id) At(long id, VoteKind kind, int minute) => (kind, DateTimeOffset.UnixEpoch.AddMinutes(minute), id);

        DebateRules.VoteOf([At(1, VoteKind.Amendment, 1), At(2, VoteKind.StageResult, 2), At(3, VoteKind.Amendment, 3)], v => v).Id.ShouldBe(2, "not the date set after it");
        DebateRules.VoteOf([At(3, VoteKind.StageResult, 5), At(2, VoteKind.StageResult, 2)], v => v).Id.ShouldBe(3, "the latest of two results");
        DebateRules.VoteOf([At(1, VoteKind.Other, 1), At(2, VoteKind.Other, 2)], v => v).Id.ShouldBe(2, "an adoption voted on again");
        DebateRules.VoteOf([At(4, VoteKind.Other, 1), At(7, VoteKind.Other, 1)], v => v).Id.ShouldBe(7, "held at the same time");
    }

    [Fact]
    public void A_ballot_on_an_amendment_or_a_date_is_no_side_on_the_item()
    {
        DebateRules.BallotIsSide(VoteKind.Amendment).ShouldBeFalse();
        DebateRules.BallotIsSide(VoteKind.StageResult).ShouldBeTrue();
        DebateRules.BallotIsSide(VoteKind.Other).ShouldBeTrue();
        DebateRules.BallotIsSide(VoteKind.Procedural).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Finansų viceministrė", false, null, "Finansų viceministrė")]
    [InlineData("Kancleris, Lietuvos Respublikos Seimas", false, null, "Kancleris, Lietuvos Respublikos Seimas")]
    [InlineData("Komiteto pirmininkas, Audito komitetas, Lietuvos Respublikos Seimas", true, null, "Komiteto pirmininkas, Audito komitetas")]
    [InlineData("Komiteto pirmininkas, Audito komitetas", true, "Seimo Pirmininko pavaduotojas", "Komiteto pirmininkas, Audito komitetas")]
    [InlineData(", , Lietuvos Respublikos Seimas", true, "Seimo Pirmininko pavaduotoja", "Seimo Pirmininko pavaduotoja")]
    [InlineData(null, true, "Seimo Pirmininko pavaduotoja", "Seimo Pirmininko pavaduotoja")]
    [InlineData(null, true, null, null)]
    [InlineData(" ", false, null, null)]
    public void A_presenters_post_is_the_one_given_otherwise_an_mps_post_in_the_seimas_leadership(string? given, bool isMp, string? leadership, string? post)
    {
        DebateRules.Post(given, isMp, leadership).ShouldBe(post);
    }

    [Fact]
    public void The_limits_of_the_form_and_the_module_are_the_same()
    {
        DebateLimits.TextMaxLength.ShouldBe(DebateRules.TextMaxLength);
        DebateRules.StenogramUrlMaxLength.ShouldBe(AppealLimits.DescriptionUrlMaxLength);
        var prefix = "https://e-seimas.lrs.lt/";
        DebateRules.IsStenogramUrl(prefix + new string('a', 500 - prefix.Length)).ShouldBeTrue();
        DebateRules.IsStenogramUrl(prefix + new string('a', 501 - prefix.Length)).ShouldBeFalse();
        DebateRules.NormaliseUrl("  ").ShouldBeNull();
        DebateRules.NormaliseUrl(" https://lrs.lt/a ").ShouldBe("https://lrs.lt/a");
    }

    [Theory]
    [InlineData("Klausė.", null, null, true, "nobody answered")]
    [InlineData("Klausė.", "Atsakė.", "name:Laura Žukienė", true, "another speaker of the debate")]
    [InlineData("Klausė.", "Atsakė.", "name:R. Mockutė", true, "someone the open data does not list, by name")]
    [InlineData("Klausė.", "Atsakė.", "mp:9", false, "an MP who did not speak")]
    [InlineData("Klausė.", "Atsakė.", "name:", false, "a name left empty")]
    [InlineData("Klausė.", "Atsakė.", "mp:1", false, "the one who asked")]
    [InlineData("Klausė.", "Atsakė.", null, false, "no one named")]
    [InlineData("Klausė.", null, "name:Laura Žukienė", false, "no answer written")]
    [InlineData(" ", "Atsakė.", "name:Laura Žukienė", false, "nothing it answers")]
    public void An_answer_is_given_by_someone_else_under_a_summarised_question(string text, string? reply, string? repliedBy, bool valid, string why) =>
        DebateRules.IsReply("mp:1", text, reply, repliedBy, new HashSet<string>(StringComparer.Ordinal) { "mp:1", "name:Laura Žukienė" }).ShouldBe(valid, why);
}
