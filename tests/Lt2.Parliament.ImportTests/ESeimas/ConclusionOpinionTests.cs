using Lt2.Parliament.Import.BillTexts;
using Lt2.Parliament.Import.Conclusions;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.33.2: the lines of a main committee's conclusion on the MPs' proposals. The tables are written as e-seimas gave those of
/// XVP-970, XVP-1412 and XVP-2152 on 2026-12-23 (a heading of two rows, "Pastabos" in some, each word in paragraphs and spans);
/// the names and the texts are invented.
/// </summary>
public sealed class ConclusionOpinionTests
{
    private static string Cell(string text, string attributes = "") => $"<td {attributes} style=\"width:5%\">\n<p><b><span lang=\"LT\">{text}</span></b></p>\n</td>";

    private static string Table(bool notes, string opinion, params string[][] rows) =>
        "<table class=\"MsoNormalTable\"><tr>" + Cell("Eil.</span></b></p> <p><b><span>Nr.", "rowspan=\"2\"") + Cell("Pasiūlymo teikėjas,&nbsp;data", "rowspan=2") + Cell("Siūloma keisti", "colspan=\"3\"")
        + (notes ? Cell("Pastabos", "rowspan=\"2\"") : "") + Cell("Pasiūlymo turinys", "rowspan=\"2\"") + Cell(opinion, "rowspan=\"2\"") + Cell("Argumentai, </span></b></p><p><b><span>pagrindžiantys nuomonę", "rowspan=\"2\"")
        + "</tr><tr>" + Cell("str.") + Cell("str. d.") + Cell("p.") + "</tr>"
        + string.Concat(rows.Select(r => "<tr>" + string.Concat(r.Select(c => Cell(c))) + "</tr>")) + "</table>";

    private static List<(string Makers, string On, string? Part, string? Opinion)> Read(string html) =>
        ConclusionOpinionParser.Read("d", "<html><body><p>5. Subjektų, turinčių įstatymų leidybos iniciatyvos teisę, pasiūlymai:</p>" + html + "</body></html>")
            .Select(l => (l.Makers, l.ProposedOn.ToString("yyyy-MM-dd", null), l.Part, l.Opinion)).ToList();

    [Fact]
    public void Each_line_on_an_mps_proposal_gives_its_makers_day_article_and_the_committees_opinion()
    {
        var html = Table(true, "Komiteto nuomonė",
            ["1.", "Seimo narė Ona Jonaitienė,</span></b></p><p><b><span>2026-05-19", "5", "1", "2", "", "Argumentai: … Pritarti būtina. Pasiūlymas: …", "Nepritarti.", "Netikslinga. Pritarti."],
            ["2.1", "Seimo nariai J.Petraitis, O.Jonaitienė ir kt., 2026 m. birželio 16 d. ", "", "", "", "", "Pasiūlymas: …", "Pritarti iš dalies.", ""],
            ["2.2", "Seimo nariai J.Petraitis, O.Jonaitienė ir kt., 2026 m. birželio 16 d. ", "3(N)", "", "", "", "Pasiūlymas: …", "Pritarti.", ""],
            ["3.", "LR Vyriausybės 2026 m. gruodžio 9 d. nutarimas Nr. 971", "1", "", "", "", "Pasiūlymas: …", "Pritarti.", ""]);

        Read(html).ShouldBe(
        [
            ("Seimo narė Ona Jonaitienė", "2026-05-19", "5 straipsnis", "rejected"),
            ("Seimo nariai J.Petraitis, O.Jonaitienė ir kt.", "2026-06-16", null, "partly"),
            ("Seimo nariai J.Petraitis, O.Jonaitienė ir kt.", "2026-06-16", "naujas 3 straipsnis", "accepted"),
        ], "the Government's is not an MP's");
    }

    [Fact]
    public void The_columns_are_found_by_their_headings_and_a_table_without_an_opinion_gives_none()
    {
        string[] row = ["1.", "Seimo narys Jonas Petraitis, 2026 m. gruodžio 18 d.", "4", "1", "", "Pasiūlymas: …", "Nepritarti.", "Balsavimo rezultatai: už – 1, prieš – 0, susilaikė – 9."];

        Read(Table(false, "Komiteto sprendimas", row)).ShouldBe([("Seimo narys Jonas Petraitis", "2026-12-18", (string?)"4 straipsnis", (string?)"rejected")], "an additional conclusion");
        Read(Table(false, "Kita skiltis", row)).ShouldBeEmpty();
        Read("<p>negauta.</p>").ShouldBeEmpty();
    }

    /// <summary>XVP-2151, 2026-12-21: a second table goes on without a heading; one of another width is another table.</summary>
    [Fact]
    public void A_table_that_goes_on_in_another_without_a_heading_keeps_its_columns()
    {
        string[] first = ["1.", "Seimo narys Jonas Petraitis, 2026-12-18", "4", "", "", "Pasiūlymas: …", "Nepritarti.", ""];
        string[] second = ["1.", "Seimo narė Ona Jonaitienė, 2026-12-18", "5", "", "", "Pasiūlymas: …", "Pritarti.", ""];
        string Bare(params string[] row) => "<table><tr>" + string.Concat(row.Select(c => Cell(c))) + "</tr></table>";

        Read(Table(false, "Komiteto sprendimas", first) + Bare(second)).Select(l => (l.Makers, l.Opinion))
            .ShouldBe([("Seimo narys Jonas Petraitis", "rejected"), ("Seimo narė Ona Jonaitienė", "accepted")]);
        Read(Table(false, "Komiteto sprendimas", first) + Bare(second[1..])).Count.ShouldBe(1);
    }

    /// <summary>A proposal's text may hold a table of its own, and a cell may go on over the rows below.</summary>
    [Fact]
    public void A_table_inside_a_cell_and_a_cell_over_several_rows_do_not_move_the_columns()
    {
        var html = Table(true, "Komiteto nuomonė",
            ["1.", "Seimo narys Jonas Petraitis, 2026-12-18", "4", "", "", "", "Lentelė: <table><tr><td>Tarifas</td><td>20 %</td></tr></table> toliau", "Nepritarti.", ""],
            ["2.", "MERGED", "5", "", "", "", "Pasiūlymas: …", "Pritarti.", ""]);
        html = html.Replace(Cell("Seimo narys Jonas Petraitis, 2026-12-18"), Cell("Seimo narys Jonas Petraitis, 2026-12-18", "rowspan=\"2\""), StringComparison.Ordinal).Replace(Cell("MERGED"), "", StringComparison.Ordinal);

        Read(html).Select(l => (l.Part, l.Opinion)).ShouldBe([("4 straipsnis", "rejected"), ("5 straipsnis", "accepted")]);
    }

    [Theory]
    [InlineData("Pritarti", "accepted")]
    [InlineData("Nepritarti.", "rejected")]
    [InlineData("Pritarti iš dalies. Nepritarti 3 - dėl kompensacijos.", "partly")]
    [InlineData("Nepritarti 2 daliai, pritarti 3 daliai.", "partly")]
    [InlineData("Įvertinta.", null)]
    [InlineData("", null)]
    public void An_opinion_is_one_of_three_and_any_other_wording_is_none(string cell, string? opinion) => ConclusionOpinionParser.OpinionOf(cell).ShouldBe(opinion);

    [Fact]
    public void The_recorded_conclusion_has_no_mps_proposals() =>
        ConclusionOpinionParser.Read("d", RecordedAgendaTests.Recorded("conclusion-text.html.gz")).ShouldBeEmpty();

    [Fact]
    public void A_bills_search_lists_its_main_committees_conclusions()
    {
        // The recording is cut after four of its rows; the first is the additional conclusion.
        var cut = RecordedAgendaTests.Recorded("bill-search-XVP-1810.html.gz");

        BillSearch.Conclusions(cut + "</tbody>", "XVP-1810").ShouldBe(["872eac81f7aa11f1960acd8e813c4eb1"]);
        BillSearch.Conclusions(cut + "</tbody>", "XVP-181").ShouldBe([]);
        BillSearch.Conclusions(cut, "XVP-1810").ShouldBeNull("a cut answer is a failed search");
        BillSearch.Conclusions(RecordedAgendaTests.Recorded("bill-search-none.html.gz"), "XVP-9999").ShouldBe([]);
    }
}
