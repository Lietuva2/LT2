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
