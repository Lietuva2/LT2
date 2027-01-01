using Lt2.Appeals.Domain;
using Lt2.Vocabulary;

namespace Lt2.UnitTests;

/// <summary>The bills' tags (design 8.13.5): what a tag may be, whom the AI tags, its answer, and the authors' keywords it is shown.</summary>
public sealed class TagRuleTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Šeima", "šeima")]
    [InlineData(" #vaikų pinigai ", "vaikų_pinigai")]
    [InlineData("socialinis-būstas", "socialinis_būstas")]
    [InlineData("covid19", "covid19")]
    [InlineData("2026", null)]
    [InlineData("a", null)]
    [InlineData("<b>", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_tag_is_lower_case_letters_and_digits_with_its_words_joined(string? text, string? tag) => TagRules.Normalise(text).ShouldBe(tag);

    [Fact]
    public void A_tag_has_at_most_40_characters()
    {
        TagRules.Normalise(new string('a', 40)).ShouldNotBeNull();
        TagRules.Normalise(new string('a', 41)).ShouldBeNull();
    }

    [Fact]
    public void The_answer_is_read_line_by_line_and_what_is_unclear_is_left_out()
    {
        var read = TagRules.Read("""
            1: šeima, #vaikai, Šeima, seima
            2: a, b, c, d, e
            3: viena1, antra, trečia, ketvirta, penkta, šešta
            4. miškai
            5: pirma
            5: antra
            9: nėra_tokio
            Pastaba: 1
            """, 6);

        read[0].ShouldBe(["šeima", "vaikai"]);
        read.ShouldNotContainKey(1, "no usable tag");
        read[2].Count.ShouldBe(5);
        read[3].ShouldBe(["miškai"]);
        read.Keys.Order().ToList().ShouldBe([0, 2, 3], "named twice, left out or out of range: none");
        TagRules.Read(null, 3).ShouldBeEmpty();
    }

    [Fact]
    public void A_moderators_tags_are_taken_whole_or_not_at_all()
    {
        TagRules.Typed("Šeima, vaikų pinigai; šeima").ShouldBe(["šeima", "vaikų_pinigai"]);
        TagRules.Typed("").ShouldBe([]);
        TagRules.Typed("šeima, a/b").ShouldBeNull();
        TagRules.Typed("aa, bb, cc, dd, ee, ff").ShouldBeNull();
    }

    [Fact]
    public void Renames_hold_and_a_tag_in_use_keeps_its_writing()
    {
        var renamed = new Dictionary<string, string?> { [TagRules.Key("vaikučiai")] = "vaikai", [TagRules.Key("baudos")] = null };
        var inUse = new Dictionary<string, string> { [TagRules.Key("šeima")] = "šeima" };

        TagRules.Settled(["seima", "vaikučiai", "baudos", "vaikai", "miškai"], renamed, inUse).ShouldBe(["šeima", "vaikai", "miškai"]);
    }

    [Fact]
    public void The_AI_tags_a_described_bill_once_and_asks_again_only_after_a_day_without_an_answer()
    {
        TagRules.IsDue(BillRecordStatuses.Open, "Aprašymas", null, null, Now).ShouldBeTrue();
        TagRules.IsDue(BillRecordStatuses.Open, "", null, null, Now).ShouldBeFalse();
        TagRules.IsDue(BillRecordStatuses.Open, "Aprašymas", TagGivers.Ai, null, Now).ShouldBeFalse();
        TagRules.IsDue(BillRecordStatuses.Open, "Aprašymas", TagGivers.Moderator, null, Now).ShouldBeFalse();
        TagRules.IsDue(BillRecordStatuses.Open, "Aprašymas", null, Now.AddHours(-23), Now).ShouldBeFalse();
        TagRules.IsDue(BillRecordStatuses.Open, "Aprašymas", null, Now.AddHours(-24), Now).ShouldBeTrue();
        TagRules.IsDue(BillRecordStatuses.Rejected, "Aprašymas", null, null, Now).ShouldBeFalse();
    }

    [Theory]
    [InlineData("14. Nieko. 15. Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą, įskaitant Europos žodyno „Eurovoc“ terminus, temas bei sritis: „dirbtinis intelektas“, „demokratiniai procesai“ 16. Kiti, iniciatorių nuomone, reikalingi pagrindimai ir paaiškinimai: nėra.",
        "„dirbtinis intelektas“, „demokratiniai procesai“")]
    [InlineData("Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą, įskaitant Europos žodyno „Eurovoc“ terminus, temas bei sritis. Reikšminiai žodžiai: paciento sveikatai padaryta žala. 16. Kiti",
        "paciento sveikatai padaryta žala")]
    [InlineData("Reikšminiai žodžiai, kuriuos reikia įtraukti į kompiuterinę paieškos sistemą, yra vengimas išlaikyti vaiką. Teikia Seimo nariai:",
        "vengimas išlaikyti vaiką")]
    [InlineData("Reikšminiai šio įstatymo projekto žodžiai, kurių reikia projektui įtraukti į kompiuterinę paieškos sistemą: valstybinė pensija; nukentėję asmenys.",
        "valstybinė pensija; nukentėję asmenys")]
    [InlineData("Reikšminiai projekto žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos\n sistemą, – jaunimas, sportas.", "jaunimas, sportas")]
    [InlineData("Žodžiai, kurių reikia įtraukti į kompiuterinę paieškos sistemą, įskaitant reikšminius žodžius pagal Europos žodyną Eurovoc: miškai, kirtimai. 16. Kiti", "miškai, kirtimai")]
    [InlineData("Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą: 16. Kiti", null)]
    [InlineData("Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą. Nėra. 16. Kiti", null)]
    [InlineData("Projekto tikslas – pakeisti tvarką.", null)]
    public void The_authors_keywords_are_read_from_their_section_of_the_note(string note, string? words) => AuthorKeywords.Of(note).ShouldBe(words);
}
