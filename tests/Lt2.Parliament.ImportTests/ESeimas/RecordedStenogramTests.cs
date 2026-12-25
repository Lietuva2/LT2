using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Debates;
using Lt2.Vocabulary;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.29.4, "Summaries from the stenogram": the stenogram recorded from e-seimas on 2026-12-21 (<c>ESeimas/Recorded</c>,
/// the evening sitting of 2026-12-17) split into its items' parts, and an item found by its bill's number and stage.
/// </summary>
public sealed class RecordedStenogramTests
{
    private static IReadOnlyList<StenogramPart> Parts() =>
        StenogramParts.Split(BillTextPages.PlainText(RecordedAgendaTests.Recorded("stenogram-text.html.gz")));

    [Fact]
    public void The_stenogram_splits_at_each_time_heading_with_the_item_s_title_after_it()
    {
        var parts = Parts();

        parts.Count.ShouldBe(44);
        parts[0].At.ShouldBe("14.00");
        parts[0].Title.ShouldStartWith("Seimo nutarimo „Dėl pritarimo atleisti Viktorą Kažį");
        parts[1].Title.ShouldBe("Aplinkos apsaugos įstatymo Nr. I-2223 pakeitimo įstatymo projektas Nr. XVP-1810(2) ( priėmimas )");
        parts.ShouldAllBe(p => p.Text.StartsWith(p.At + " val.\n" + p.Title, StringComparison.Ordinal));
        string.Join("\n", parts.Select(p => p.Text)).ShouldNotContain("STENOGRAMA", Case.Sensitive, "what comes before the first heading is left out");
    }

    [Fact]
    public void An_item_is_found_by_its_bill_s_number_and_stage()
    {
        var parts = Parts();

        var consideration = StenogramParts.Find(parts, "XVP-2132", BillStages.Consideration).ShouldNotBeNull();
        consideration.ShouldStartWith("14.37 val.\nMedicinos praktikos įstatymo");
        consideration.ShouldContain("A. BUSILA ( LSDPF ). Laba diena");
        consideration.ShouldNotContain("14.39 val.");

        StenogramParts.Find(parts, "XVP-2132", BillStages.Adoption).ShouldBeNull("its part names another stage");
        StenogramParts.Find(parts, "XVP-2165", BillStages.Presentation).ShouldNotBeNull("one of several bills in the title");
        StenogramParts.Find(parts, "XVP-2200", BillStages.Adoption).ShouldNotBeNull("( pateikimas, svarstymas ir priėmimas )");
        StenogramParts.Find(parts, "XVP-2023", BillStages.Adoption).ShouldNotBeNull("(priėmimo tęsinys)");
        StenogramParts.Find(parts, "XVP-0412", null).ShouldBeNull();
    }

    [Theory]
    [InlineData("… projektas Nr. XVP-2132(2) ( svarstymas )", "consideration")]
    [InlineData("… projektas Nr. XVP-2023(2) (priėmimo tęsinys)", "adoption")]
    [InlineData("… projektas Nr. XVP-2200 ( pateikimas, svarstymas ir priėmimas )", "presentation consideration adoption")]
    [InlineData("Seimo nutarimo „Dėl …“ (Nr. XVP-1) projektas ( pateikimas )", "presentation")]
    [InlineData("Dienos darbotvarkės tvirtinimas", "")]
    public void A_title_names_its_stages_in_its_brackets(string title, string stages) =>
        string.Join(' ', StenogramParts.StagesOf(title)).ShouldBe(stages);

    [Fact]
    public void A_part_without_a_stage_counts_only_when_none_names_the_stage()
    {
        StenogramPart[] parts =
        [
            new("10.00", "Projektas Nr. XVP-0412", "10.00 val.\nProjektas Nr. XVP-0412\nA."),
            new("11.00", "Projektas Nr. XVP-0412(2) ( svarstymas )", "11.00 val.\nProjektas Nr. XVP-0412(2) ( svarstymas )\nB."),
            new("12.00", "Projektas Nr. XVP-0412(2) (svarstymo tęsinys)", "12.00 val.\nProjektas Nr. XVP-0412(2) (svarstymo tęsinys)\nC."),
        ];

        StenogramParts.Find(parts, "XVP-0412", BillStages.Consideration).ShouldBe(parts[1].Text + "\n\n" + parts[2].Text);
        StenogramParts.Find(parts, "XVP-0412", BillStages.Adoption).ShouldBe(parts[0].Text);
    }

    /// <summary>The open data lists S. Čaplinskas on XVP-1951, but the chair says he is not there and the committee's chair speaks.</summary>
    [Fact]
    public void Someone_listed_but_absent_did_not_speak()
    {
        var part = StenogramParts.Find(Parts(), "XVP-1951", BillStages.Consideration).ShouldNotBeNull();

        StenogramParts.AnyoneSpoke(part, ["Saulius Čaplinskas"]).ShouldBeFalse();
        StenogramParts.AnyoneSpoke(part, ["Saulius Čaplinskas", "Artūras Busila"]).ShouldBeTrue("one of them spoke");
    }

    [Fact]
    public void Withdrawing_a_proposal_in_four_words_is_a_speech()
    {
        var part = StenogramParts.Find(Parts(), "XVP-1918", BillStages.Consideration).ShouldNotBeNull();

        StenogramParts.AnyoneSpoke(part, ["Simonas Gentvilas"]).ShouldBeTrue();
    }

    [Theory]
    [InlineData("J. PETRAITIS (RPF). Persigalvojau.", false)]
    [InlineData("J. PETRAITIS (RPF). Atsisakau, ačiū.", false)]
    [InlineData("PIRMININKĖ. Kviečiu J. Petraitį. Jo nėra salėje, tad balsuojame.", false)]
    [InlineData("J. PETRAITIS ( RPF ). Pritariu šiam projektui.", true)]
    [InlineData("J. PETRAITIS (RPF).\nPritariu šiam projektui.", true)]
    [InlineData("J. PETRAITIS. Taip.\nPIRMININKĖ. Prašom.\nJ. PETRAITIS. Pritariu projektui.", true)]
    [InlineData("PIRMININKAS (J. PETRAITIS, RPF). Tęsiame posėdį, kolegos.", true)]
    [InlineData("J. PETRAITIS (RPF). Ačiū.\n10.45 val.\nKitas projektas ir jo ilgas pavadinimas", false)]
    public void Giving_up_the_floor_is_not_a_speech(string lines, bool spoke) =>
        StenogramParts.AnyoneSpoke("10.30 val.\nProjektas Nr. XVP-0412 (svarstymas)\n" + lines, ["Jonas Petraitis"]).ShouldBe(spoke);

    [Theory]
    [InlineData("R. MOCKUTĖ-JONAITIENĖ (PS). Pritariu šiam projektui.")]
    [InlineData("R. MOCKUTĖ (PS). Pritariu šiam projektui.")]
    public void Any_part_of_a_double_surname_is_the_speaker(string line) =>
        StenogramParts.AnyoneSpoke(line, ["Rūta Mockutė-Jonaitienė"]).ShouldBeTrue();

    [Theory]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/53504b40fae211f18945f85c0859be65", "53504b40fae211f18945f85c0859be65")]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/53504b40fae211f18945f85c0859be65", null)]
    [InlineData(null, null)]
    public void The_stenogram_is_named_by_its_e_seimas_address(string? address, string? id) =>
        StenogramParts.DocumentId(address).ShouldBe(id);
}
