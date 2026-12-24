using Lt2.Vocabulary;
using Lt2.Parliament.Import.Conclusions;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.32.3, "Reading the conclusions": a main committee's conclusion as e-seimas gives its text, read as the browser skill
/// reads it, against the conclusion recorded from e-seimas on 2026-12-21 and invented ones in its layout; and the conclusions
/// TAIS links to bills, against a trimmed open-data answer of the same day (<c>ESeimas/Recorded</c>).
/// </summary>
public sealed class RecordedConclusionTests
{
    [Fact]
    public void The_recorded_conclusion_gives_its_committee_bill_date_decision_and_vote()
    {
        var parse = ConclusionParser.Parse(RecordedAgendaTests.Recorded("conclusion-text.html.gz"));

        parse.Succeeded.ShouldBeTrue();
        (parse.Committee, parse.BillNumber, parse.Day, parse.Decision, parse.Consensus, parse.For, parse.Against, parse.Abstain)
            .ShouldBe(("aplinkos apsaugos komitetas", (string?)"XVP-1810", (DateOnly?)new DateOnly(2026, 11, 11), (string?)CommitteeDecisions.Approve, false,
                (int?)7, (int?)0, (int?)0));
    }

    [Fact]
    public void The_recorded_open_data_answer_links_two_conclusions_to_each_of_its_two_bills()
    {
        var links = SeimasParsers.ConclusionLinks(System.Text.Encoding.UTF8.GetBytes(RecordedAgendaTests.Recorded("tais-docs-conclusions.xml.gz")));

        links.Select(l => $"{l.BillNumber} {l.DocumentId}").Order(StringComparer.Ordinal).ShouldBe(
        [
            "XVP-1810 872eac81f7aa11f1960acd8e813c4eb1",
            "XVP-1810 afe5e421e1c211f181e8d535060c517b",
            "XVP-1812 1f804c31e8c111f18a0ab0d2c1c44fcb",
            "XVP-1812 4f5445e1f7aa11f1960acd8e813c4eb1",
        ]);
    }

    internal static string Conclusion(string committee, string number, string decision, string vote, string kind = "PAGRINDINIO KOMITETO IŠVADA") =>
        $"<html><body><p>LIETUVOS RESPUBLIKOS SEIMO</p><p>{committee}</p><p><b>{kind}</b></p>"
        + $"<p>DĖL IŠGALVOTO ĮSTATYMO PROJEKTO NR. {number}</p><p>2026-12-09 Nr. 108-P-12</p><p>Vilnius</p>"
        + "<p>2. Pasiūlymai:</p><table><tr><td>1.</td><td>Seimo kanceliarijos Teisės departamentas</td><td>Pritarti</td></tr></table>"
        + $"<p>7. Komiteto pasiūlymai ir sprendimas:</p><p>7.1. Pasiūlymai: nėra.</p><p>7.2. Sprendimas: {decision}</p>"
        + $"<p>8. Balsavimo rezultatai: {vote}</p><p>9. Komiteto paskirti pranešėjai: Jonas Petraitis.</p></body></html>";

    [Theory]
    [InlineData("pritarti iniciatorių pateiktam įstatymo projektui", "bendru sutarimu", CommitteeDecisions.Approve, true)]
    [InlineData("grąžinti iniciatoriams tobulinti", "už – 5, prieš – 3, susilaikė – 1", CommitteeDecisions.Return, false)]
    [InlineData("siūlyti Seimui projektą atmesti", "už - 6, prieš - 2, susilaikė - 0", CommitteeDecisions.Reject, false)]
    public void The_decision_is_the_first_of_its_three_words_after_the_last_sprendimas_and_the_vote_is_consensus_or_numbers(
        string decision, string vote, string expected, bool consensus)
    {
        var parse = ConclusionParser.Parse(Conclusion("Biudžeto ir finansų komitetas", "XVP-0412(2)", decision, vote));

        parse.Succeeded.ShouldBeTrue();
        (parse.Committee, parse.BillNumber, parse.Day, parse.Decision, parse.Consensus)
            .ShouldBe(("Biudžeto ir finansų komitetas", (string?)"XVP-0412", (DateOnly?)new DateOnly(2026, 12, 9), (string?)expected, consensus));
    }

    /// <summary>As the conclusions on XVP-1607 and XVP-2152 were written, which were not read at first (2026-12-22).</summary>
    [Fact]
    public void The_number_may_be_in_small_letters_and_consensus_after_pritarta() =>
        ConclusionParser.Parse(Conclusion("Biudžeto ir finansų komitetas", "xvp-0412", "pritarti", "pritarta bendru sutarimu (balsavo 10 iš 12 komiteto narių)"))
            .ShouldSatisfyAllConditions(p => p.Succeeded.ShouldBeTrue(), p => p.BillNumber.ShouldBe("XVP-0412"), p => p.Consensus.ShouldBeTrue());

    /// <summary>
    /// How the eleven conclusions not read on 2026-12-23 were written, with invented names: no dash before "0", no colon after "7.2. Sprendimas",
    /// "SEIMO" missing from the heading, "Nr." before the bill's number too, and a date that Word split in its middle.
    /// </summary>
    [Theory]
    [InlineData("susilaikė – 0.", "susilaikė 0.")]
    [InlineData("7.2. Sprendimas:", "7.2. Sprendimas")]
    [InlineData("RESPUBLIKOS SEIMO", "RESPUBLIKOS")]
    [InlineData("PROJEKTO NR. XVP", "PROJEKTO XVP")]
    [InlineData("<p>2026-12-09 Nr.", "<p><a name=T1><span lang=LT>202</span></a><span>6</span><span>-12-<a>09</a> Nr.")]
    [InlineData("2026-12-09 Nr.", "2026<span lang=\"LT\">-12-09 Nr.")]
    [InlineData("2026-12-09 Nr.", "2026-<span lang=EN-US>12</span>-09&nbsp; Nr.")]
    [InlineData("XVP-0412(2)", "XVP-<span>0412</span>")]
    [InlineData("XVP-0412(2)", "XVP</span></b><b>-0412")]
    [InlineData("7.2. Sprendimas:", "7.2.Sprendimas:")]
    public void What_a_committee_wrote_a_little_differently_is_read_the_same(string usual, string written)
    {
        var html = Conclusion("Ekonomikos ir inovacijų komitetas", "XVP-0412(2)", "pritarti komiteto patobulintam projektui", "už – 8 , prieš – 1, susilaikė – 0.");
        html.ShouldContain(usual);

        ConclusionParser.Parse(html.Replace(usual, written, StringComparison.Ordinal)).ShouldBe(ConclusionParser.Parse(html));
        ConclusionParser.Parse(html).ShouldSatisfyAllConditions(
            p => p.Succeeded.ShouldBeTrue(), p => p.Committee.ShouldBe("Ekonomikos ir inovacijų komitetas"), p => p.Day.ShouldBe(new DateOnly(2026, 12, 9)),
            p => (p.For, p.Against, p.Abstain).ShouldBe((8, 1, 0)));
    }

    /// <summary>
    /// How the older conclusions not read on 2026-12-24 were written, with invented names: the committee in the genitive, a date with a
    /// space or underscores, the decision without its own "Sprendimas:", the votes in another order, before their words, or after "pritarti".
    /// </summary>
    [Theory]
    [InlineData("inovacijų komitetas", "inovacijų komiteto")]
    [InlineData("2026-12-09 Nr.", "2026-12 –09 Nr.")]
    [InlineData("2026-12-09 Nr. 108-P-12", "2026-12-09_ Nr. 108-P-12__")]
    [InlineData("7. Komiteto pasiūlymai ir sprendimas:</p><p>7.1. Pasiūlymai: nėra.</p><p>7.2. Sprendimas:", "7. Komiteto sprendimas ir pasiūlymai:")]
    [InlineData("7. Komiteto pasiūlymai ir sprendimas:</p><p>7.1. Pasiūlymai: nėra.</p><p>7.2. Sprendimas:", "7. Komiteto sprendimas:")]
    [InlineData("7.2. Sprendimas:", "7.2. Sprendimas (pagal Seimo statuto 150 straipsnį, pateikiami šio sprendimo argumentai):")]
    [InlineData("už – 8, prieš – 1, susilaikė – 0.", "už – 8, susilaikė – 0, prieš – 1, pritarta balsų dauguma.")]
    [InlineData("už – 8, prieš – 1, susilaikė – 0.", "8 už; 1 prieš; 0 susilaikė.")]
    [InlineData("už – 8, prieš – 1, susilaikė – 0.", "už – 8, prieš – 1, susilaikė – 0 (balsavimo rezultatą lėmė komiteto pirmininko balsas).")]
    [InlineData("PROJEKTO NR. XVP-0412(2)", "ĮSTATYMO NR. XV-1051 PAKEITIMO PROJEKTO NR. xv-0412")]
    public void What_an_older_conclusion_wrote_differently_is_read_the_same(string usual, string written)
    {
        var html = Conclusion("Ekonomikos ir inovacijų komitetas", "XVP-0412(2)", "pritarti komiteto patobulintam projektui XVP-0412(2)", "už – 8, prieš – 1, susilaikė – 0.");
        html.ShouldContain(usual);

        ConclusionParser.Parse(html.Replace(usual, written, StringComparison.Ordinal)).ShouldBe(ConclusionParser.Parse(html));
        ConclusionParser.Parse(html).ShouldSatisfyAllConditions(
            p => p.Succeeded.ShouldBeTrue(), p => p.BillNumber.ShouldBe("XVP-0412"), p => (p.For, p.Against, p.Abstain).ShouldBe((8, 1, 0)));
    }

    /// <summary>
    /// A heading with its number mistyped ("XV-2132" for XVP-2132, 2026-12): the decision's bill with the same digits is the conclusion's,
    /// wherever another is referred to; when none or no single one has them, no bill is read and a person says which.
    /// </summary>
    [Theory]
    [InlineData("XV-0412", "pritarti komiteto patobulintam projektui XVP-0412(2)", "XVP-0412")]
    [InlineData("XV-0412", "sujungus su projektu Nr. XVP-0999, pritarti komiteto patobulintam projektui XVP-0412(2)", "XVP-0412")]
    [InlineData("XV-0412", "pritarti komiteto patobulintam projektui XVP-0412(2), sujungtam su projektu Nr. XVP-0999", "XVP-0412")]
    [InlineData("XV-0412", "projektams XVP-0412 ir XIVP-0412 pritarti", null)]
    [InlineData("XV-0412", "pritarti komiteto patobulintam projektui XVP-0999", null)]
    [InlineData("XV-0412", "pritarti komiteto patobulintam projektui", null)]
    [InlineData("", "pritarti komiteto patobulintam projektui XVP-0412(2)", "XVP-0412")]
    [InlineData("", "sujungus su projektu Nr. XVP-0999, pritarti komiteto patobulintam projektui XVP-0412(2)", null)]
    public void The_bill_of_a_conclusion_with_its_number_mistyped_is_the_decisions_with_the_same_digits(string heading, string decision, string? bill) =>
        ConclusionParser.Parse(Conclusion("Ekonomikos ir inovacijų komitetas", heading, decision, "už – 8, prieš – 1, susilaikė – 0.")).BillNumber.ShouldBe(bill);

    [Theory]
    [InlineData("pritarti bendru sutarimu (už – 11, prieš – 0, susilaikė – 0)", CommitteeDecisions.Approve, "pritarti komiteto patobulintam projektui")]
    [InlineData("bendru sutarimu", CommitteeDecisions.Reject, "įstatymo projektą atmesti, atsižvelgiant į tai, kad pritarti kitam projektui nesiūloma")]
    [InlineData("bendru sutarimu", CommitteeDecisions.Return, "grąžinti projektą iniciatoriams tobulinti")]
    public void The_decision_right_after_komiteto_sprendimas_ir_pasiulymai_is_read(string vote, string expected, string decision)
    {
        var html = Conclusion("Žmogaus teisių komiteto", "XVP-0412", decision, vote)
            .Replace("7. Komiteto pasiūlymai ir sprendimas:</p><p>7.1. Pasiūlymai: nėra.</p><p>7.2. Sprendimas:", "7. Komiteto sprendimas ir pasiūlymai:", StringComparison.Ordinal);

        ConclusionParser.Parse(html).ShouldSatisfyAllConditions(
            p => p.Committee.ShouldBe("Žmogaus teisių komitetas"), p => p.Decision.ShouldBe(expected), p => p.Consensus.ShouldBeTrue());
    }

    /// <summary>XVP-1374, XVP-1445 and others of 2026-12: also with the committee in the genitive it decides nothing on the bill.</summary>
    [Fact]
    public void An_additional_conclusion_with_the_committee_in_the_genitive_is_one_too() =>
        ConclusionParser.Parse(
                "<p>LIETUVOS RESPUBLIKOS SEIMO</p><p>teisės ir teisėtvarkos komiteto</p><p>PAGRINDINio KOMITETO PAPILDOMA IŠVADA (*)</p><p>DĖL PROJEKTO NR. XVP-0412(2)</p><p>2026-12-21 Nr. 102-P-64</p>"
                + "<table><tr><td>Pasiūlymo teikėjas, data</td><td>Komiteto sprendimas</td></tr><tr><td>Seimo kanceliarijos Teisės departamentas</td><td>Pritarti<p>Balsavimo rezultatai:</p><p>už – 9, prieš – 0, susilaikė – 0.</p></td></tr></table>")
            .ShouldSatisfyAllConditions(
                p => p.Additional.ShouldBeTrue(), p => p.Committee.ShouldBe("teisės ir teisėtvarkos komitetas"), p => p.Failure.ShouldBe(ReadingProblems.NoResult));

    /// <summary>A committee may vote on a proposal in its table too; the bill's vote is the one after the last "Sprendimas:".</summary>
    [Fact]
    public void A_vote_on_a_proposal_in_the_table_is_not_the_bills()
    {
        var html = Conclusion("Kultūros komitetas", "XVP-0412", "atmesti", "už – 7, prieš – 1, susilaikė – 2")
            .Replace("<td>Pritarti</td>", "<td>Pritarti</td><td>Balsavimo rezultatai: už – 1, prieš – 0, susilaikė – 9.</td>", StringComparison.Ordinal);

        ConclusionParser.Parse(html).ShouldSatisfyAllConditions(p => p.Decision.ShouldBe(CommitteeDecisions.Reject), p => p.For.ShouldBe(7));
    }

    /// <summary>XVP-2198, XVP-2151 and others of 2026-12-21: only the proposals made since are decided on, each in the table.</summary>
    [Theory]
    [InlineData("Komiteto sprendimas", "Balsavimo rezultatai: už – 10, prieš – 0, susilaikė – 0.")]
    [InlineData("Komiteto sprendimas", "")]
    [InlineData("Komiteto sprendimas:", "Balsavimo rezultatai: už 10, prieš 0, susilaikė 0")]
    [InlineData("Komiteto nuomonė", "7.2. Sprendimas: pritarti. Balsavimo rezultatai: bendru sutarimu")]
    public void An_additional_conclusion_may_decide_only_on_each_proposal(string heading, string vote)
    {
        // The table goes on in another without a heading of its own (XVP-2151).
        var html = "<p>LIETUVOS RESPUBLIKOS SEIMO KULTŪROS KOMITETAS</p><p>PAGRINDINIO KOMITETO PAPILDOMA IŠVADA (2)</p><p>DĖL GAUTŲ NAUJŲ PASIŪLYMŲ DĖL PROJEKTO Nr. XVP-0412(3)</p>"
            + $"<p>2026-12-21 Nr. 109-P-56</p><table><tr><td>{heading}</td><td>Argumentai</td></tr><tr><td>Pritarti</td><td>{vote}</td></tr></table>"
            + $"<table><tr><td>Sprendimas: pritarti</td><td>{vote}</td></tr></table>";

        var parse = ConclusionParser.Parse(html);
        (parse.Additional, parse.Failure, parse.BillNumber).ShouldBe((true, (string?)ReadingProblems.NoResult, (string?)"XVP-0412"));

        ConclusionParser.Parse(html + "<p>7.2. Sprendimas atmesti projektą.</p><p>8. Balsavimo rezultatai: už 6, prieš 3, susilaikė 1</p>").ShouldSatisfyAllConditions(
            p => p.Succeeded.ShouldBeTrue(), p => p.Decision.ShouldBe(CommitteeDecisions.Reject), p => (p.For, p.Against, p.Abstain).ShouldBe((6, 3, 1)));
    }

    [Fact]
    public void An_additional_conclusion_is_read_the_same_way() =>
        ConclusionParser.Parse(Conclusion("Teisės ir teisėtvarkos komitetas", "XVP-0412", "pritarti", "bendru sutarimu", "PAGRINDINIO KOMITETO PAPILDOMA IŠVADA"))
            .Committee.ShouldBe("Teisės ir teisėtvarkos komitetas");

    [Theory]
    [InlineData("<html><body><p>AIŠKINAMASIS RAŠTAS</p></body></html>", ReadingProblems.NoHeading)]
    [InlineData("vote", ReadingProblems.NoResult)]
    [InlineData("decision", ReadingProblems.NoDecision)]
    [InlineData("date", ReadingProblems.NoDate)]
    public void A_conclusion_without_its_heading_date_decision_or_vote_is_not_read(string what, string problem)
    {
        var html = what switch
        {
            "vote" => Conclusion("Kultūros komitetas", "XVP-0412", "pritarti", "balsuota"),
            "decision" => Conclusion("Kultūros komitetas", "XVP-0412", "svarstyti vėliau", "bendru sutarimu"),
            "date" => Conclusion("Kultūros komitetas", "XVP-0412", "pritarti", "bendru sutarimu").Replace("2026-12-09 Nr.", "Nr.", StringComparison.Ordinal),
            _ => what,
        };

        ConclusionParser.Parse(html).Failure.ShouldBe(problem);
    }
}
