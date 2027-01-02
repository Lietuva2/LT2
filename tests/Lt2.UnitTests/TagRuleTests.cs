using Lt2.Appeals.Application;
using Lt2.Appeals.Domain;
using Lt2.SharedKernel;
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
    [InlineData("gyventojų pajamų mokestis", "gyventojų_pajamų_mokestis")]
    [InlineData("gyventojų_pajamų_mokesčio_lengvata", null)]
    [InlineData("gyventojų pajamų mokesčio lengvata", null)]
    [InlineData("gyventojų-pajamų-mokesčio-lengvata", null)]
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
            6: viena_dvi_trys_keturios, miškai, vaikų pinigų mokėjimo tvarka, šeima
            Pastaba: 1
            """, 6);

        read[0].ShouldBe(["šeima", "vaikai"]);
        read.ShouldNotContainKey(1, "no usable tag");
        read[2].Count.ShouldBe(5);
        read[3].ShouldBe(["miškai"]);
        read[5].ShouldBe(["miškai", "šeima"], "a tag has at most three words, and those beside a longer one stand");
        read.Keys.Order().ToList().ShouldBe([0, 2, 3, 5], "named twice, left out or out of range: none");
        TagRules.Read(null, 3).ShouldBeEmpty();
    }

    [Fact]
    public void A_moderators_tags_are_taken_whole_or_not_at_all()
    {
        TagRules.Typed("Šeima, vaikų pinigai; šeima").ShouldBe(["šeima", "vaikų_pinigai"]);
        TagRules.Typed("").ShouldBe([]);
        TagRules.Typed("šeima, a/b").ShouldBeNull();
        TagRules.Typed("šeima, vaikų pinigų mokėjimo tvarka").ShouldBeNull("four words");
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
    public void Each_tag_has_the_writing_most_bills_give_it()
    {
        var writings = TagRules.Writings(["seima", "šeima", "vaikai", "šeima", "baudos", "bąudos"]);

        writings[TagRules.Key("Seima")].ShouldBe("šeima");
        writings[TagRules.Key("vaikai")].ShouldBe("vaikai");
        writings[TagRules.Key("baudos")].ShouldBe("baudos", "of two as common the same one every time");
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

    /// <summary>Design 8.13.5: the provider gets no name, address or telephone of who wrote the note; without a sure end of the keywords it gets none of them.</summary>
    [Theory]
    [InlineData("šeima, vaikai\nParengė: Vardenė Pavardenė, autorius@pavyzdys.test", "šeima, vaikai")]
    [InlineData("šeima, vaikai. Parengė Vardenė Pavardenė, tel. 8 600 00000", "šeima, vaikai")]
    [InlineData("šeima,\nvaikai;\nbūstas\n\nVardenė Pavardenė\nautorius@pavyzdys.test", "šeima, vaikai; būstas")]
    [InlineData("šeima, vaikai\nSeimo narys\tVardenis Pavardenis", "šeima, vaikai")]
    [InlineData("Lietuvos Respublikos biudžetas, Europos Sąjungos parama", "Lietuvos Respublikos biudžetas, Europos Sąjungos parama")]
    [InlineData("\nParengė: Vardenė Pavardenė, autorius@pavyzdys.test", null)]
    [InlineData("\nVardenė Pavardenė", null)]
    [InlineData("šeima, vaikai Vardenė Pavardenė", null)]
    [InlineData("šeima, vaikai, V. Pavardenė", null)]
    [InlineData("šeima, vaikai, autorius@pavyzdys.test", null)]
    [InlineData("šeima, vaikai, tel. 8 600 00000", null)]
    [InlineData("šeima, vaikai (+370 600 00000)", null)]
    public void Who_wrote_the_note_is_never_among_the_keywords(string section, string? words) =>
        AuthorKeywords.Of("15. Reikšminiai žodžiai, kurių reikia šiam projektui įtraukti į kompiuterinę paieškos sistemą: " + section).ShouldBe(words);

    private static TaggedBillSet Bills(params (string Number, string[] Tags, bool Open)[] bills)
    {
        var all = bills.Select(b => new TaggedBill(b.Number, b.Tags, false, [], null, null)).ToDictionary(b => b.Number, StringComparer.Ordinal);
        return new TaggedBillSet(all, bills.Where(b => b.Open).Select(b => all[b.Number]).ToList(), SimilarBillRules.Weights(all.Values.ToList()));
    }

    /// <summary>Design 8.11.9.</summary>
    [Fact]
    public void Each_tag_is_counted_once_in_its_most_used_writing_on_the_open_bills_alone() =>
        TagRules.Facts(Bills(("A", ["šeima"], true), ("B", ["šeima", "miškai"], false), ("C", ["seima"], true))).ShouldBe(
            [new TagFacts("seima", "šeima", 2), new TagFacts("miskai", "miškai", 0)], ignoreOrder: true);

    /// <summary>Design 8.11.9: the more of the person's bills have a tag the sooner, never one followed or with no open bill; the most used ones to who has none.</summary>
    [Fact]
    public void Tags_are_suggested_from_the_persons_own_bills_or_else_the_most_used()
    {
        var bills = Bills(
            ("A", ["šeima", "mokesčiai"], true), ("B", ["šeima", "vaikai"], true), ("C", ["mokesčiai"], true), ("D", ["mokesčiai", "senas"], false), ("E", ["mokesčiai", "miškai"], true));
        string[] Suggested(string[] own, params string[] except) =>
            [.. TagRules.Suggested(own.Select(n => bills.ByNumber[n]).ToList(), bills, except.ToHashSet(StringComparer.Ordinal), 2).Select(t => t.Tag)];

        Suggested(["A", "B"])[0].ShouldBe("šeima");
        Suggested(["A", "B"], "seima").ShouldNotContain("šeima");
        Suggested(["D"]).ShouldBe(["mokesčiai"], "no open bill has the other");
        Suggested([]).ShouldBe(["mokesčiai", "šeima"]);
        Suggested(["D"], "mokesciai").ShouldBe(["šeima", "miškai"], "nothing is left of their own");
    }
}
