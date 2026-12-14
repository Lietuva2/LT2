using System.Text;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>Design 7.2 (owner, 2026-12-14): how a row of data.gov.lt's proposals to draft acts is read.</summary>
public sealed class ProposalRulesTests
{
    [Theory]
    [InlineData("PASIŪLYMAS dėl Ligos ir motinystės socialinio draudimo įstatymo Nr. IX-110 3 straipsnio pakeitimo įstatymo projekto")]
    [InlineData("PASIŪLYMAI Tautinių mažumų įstatymo pakeitimo įstatymo projektui")]
    [InlineData("Pasiūlymas dėl „Reprodukcinės sveikatos įstatymo projektas“")]
    [InlineData("  pasiūlymas dėl projekto")]
    public void A_proposals_title_starts_with_pasiulymas_or_pasiulymai(string title) =>
        ProposalRules.IsProposal(title).ShouldBeTrue();

    [Theory]
    [InlineData("IŠVADA dėl Motorinių transporto priemonių prabangos mokesčio įstatymo projekto")]
    [InlineData("SAVIVALDYBIŲ SOCIALINIŲ GLOBOS ĮSTAIGŲ VADOVŲ ASOCIACIJOS PASTABĖJIMAI TEISĖS AKTŲ PROJEKTAMS")]
    [InlineData("")]
    [InlineData(null)]
    public void Another_document_is_not_a_proposal(string? title) =>
        ProposalRules.IsProposal(title).ShouldBeFalse();

    [Theory]
    [InlineData("PASIŪLYMAS dėl … įstatymo projekto (atsiimtas)", true)]
    [InlineData("PASIŪLYMAS dėl … įstatymo projekto ( atsiimti )", true)]
    [InlineData("PASIŪLYMAS dėl … įstatymo projekto", false)]
    public void A_withdrawn_proposal_says_so_in_its_title(string title, bool withdrawn) =>
        ProposalRules.IsWithdrawn(title).ShouldBe(withdrawn);

    [Fact]
    public void The_authors_are_the_mps_names_without_seimo_narys_or_nare_in_the_sources_order() =>
        ProposalRules.Authors("Seimo narys Eimantas Kirkutis,Seimo narė Jūratė Zailskienė, Seimo  narys  Eugenijus   Sabutis")
            .ShouldBe(["Eimantas Kirkutis", "Jūratė Zailskienė", "Eugenijus Sabutis"]);

    [Theory]
    [InlineData("CENZŪRUOTA")]
    [InlineData("")]
    [InlineData(null)]
    public void A_censored_or_missing_name_gives_no_author(string? mps) =>
        ProposalRules.Authors(mps).ShouldBeEmpty();

    [Theory]
    [InlineData("Lietuvos medžiotojų draugija", "Lietuvos medžiotojų draugija")]
    [InlineData("Lietuvos Respublikos Prezidentas", "Lietuvos Respublikos Prezidentas")]
    [InlineData("Lietuvos Respublikos Seimas", null)]
    [InlineData(null, null)]
    public void A_proposal_without_mps_is_its_institutions_unless_that_is_the_seimas(string? institution, string? expected) =>
        ProposalRules.Institution(institution, []).ShouldBe(expected);

    [Fact]
    public void A_proposal_with_mps_names_no_institution() =>
        ProposalRules.Institution("Lietuvos medžiotojų draugija", ["Jonas Petraitis"]).ShouldBeNull();

    [Theory]
    [InlineData("XVP-2111", "XVP-2111")]
    [InlineData("XVP-2111(3)", "XVP-2111")]
    [InlineData("XIVP-4009GR(2)", "XIVP-4009GR")]
    [InlineData("26-15273", null)]
    [InlineData("26-9678(2)", null)]
    [InlineData(null, null)]
    public void A_proposals_bill_is_its_number_without_the_revision(string? revision, string? bill) =>
        ProposalRules.Bill(revision).ShouldBe(bill);

    [Fact]
    public void A_name_is_matched_in_lower_case_with_single_spaces() =>
        ProposalRules.NameKey(" Ona   Jonaitienė ").ShouldBe("ona jonaitienė");

    [Fact]
    public void The_parser_keeps_proposals_to_seimas_bills_with_a_date_and_an_https_link()
    {
        var body = Encoding.UTF8.GetBytes("""
            {"_data": [
              {"_id": "7bd67d84-3c9a-4c1e-9e84-b39be03eb9a5", "reg_data": "2026-12-08", "reg_nr": "XVP-2111(3)",
               "pavadinimas": "PASIŪLYMAS dėl Ligos ir motinystės socialinio draudimo įstatymo projekto",
               "nuoroda": "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/d65e8451f31411f19c7ded9c3cba75ff",
               "parengusi_inst": null, "seimo_narys": "Seimo narys Eimantas Kirkutis,Seimo narė Jūratė Zailskienė"},
              {"_id": "f812f9d0-5fc8-4fad-a481-6ee51643c217", "reg_data": "2025-12-01", "reg_nr": "XVP-590",
               "pavadinimas": "PASIŪLYMAS dėl … įstatymo projekto (atsiimtas)",
               "nuoroda": "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/840f5c81cebf11f0a842b0e89767e3dc",
               "parengusi_inst": "Lietuvos Respublikos Seimas", "seimo_narys": "Seimo narys Linas Kukuraitis"},
              {"_id": "f59ebe5c-32e3-4ef6-baeb-e143fb24d570", "reg_data": "2026-09-10", "reg_nr": "XVP-286",
               "pavadinimas": "Pasiūlymas dėl „Reprodukcinės sveikatos įstatymo projektas“",
               "nuoroda": "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/d7b7ed00acfb11f1adf6868e940b23a5",
               "parengusi_inst": "Lietuvos medžiotojų draugija", "seimo_narys": "CENZŪRUOTA"},
              {"_id": "6fcdf7bf-a374-4a2c-94be-d5368c0afa76", "reg_data": "2025-12-19", "reg_nr": "XVP-898(2)",
               "pavadinimas": "IŠVADA dėl Motorinių transporto priemonių prabangos mokesčio įstatymo projekto",
               "nuoroda": "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/f0a8e570dcb411f0948bfb5fa1e0c51b",
               "parengusi_inst": "Lietuvos Respublikos teisingumo ministerija", "seimo_narys": "CENZŪRUOTA"},
              {"_id": "8d3a27e1-5f5c-4c38-9d62-1e43c9b1f9a0", "reg_data": "2026-12-11", "reg_nr": "26-15273",
               "pavadinimas": "Pasiūlymas dėl ministro įsakymo projekto",
               "nuoroda": "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/aaaa", "parengusi_inst": "Asociacija", "seimo_narys": "CENZŪRUOTA"},
              {"_id": "3c0a6a0b-7a51-4c5e-8d1e-0d6f1c2b9e11", "reg_data": "2026-12-11", "reg_nr": "XVP-0412",
               "pavadinimas": "PASIŪLYMAS dėl projekto", "nuoroda": "http://e-seimas.lrs.lt/x", "parengusi_inst": null, "seimo_narys": null}
            ]}
            """);

        var parsed = ProposalParser.Parse(body);

        parsed.Select(p => (p.BillNumber, p.Revision, p.RegisteredOn, p.Withdrawn, string.Join("; ", p.Authors), p.Institution)).ShouldBe(
        [
            ("XVP-2111", "XVP-2111(3)", new DateOnly(2026, 12, 8), false, "Eimantas Kirkutis; Jūratė Zailskienė", (string?)null),
            ("XVP-590", "XVP-590", new DateOnly(2025, 12, 1), true, "Linas Kukuraitis", null),
            ("XVP-286", "XVP-286", new DateOnly(2026, 9, 10), false, "", "Lietuvos medžiotojų draugija"),
        ]);
        parsed[0].Id.ShouldBe(Guid.Parse("7bd67d84-3c9a-4c1e-9e84-b39be03eb9a5"));
    }

    [Theory]
    [InlineData("<html>Web Page Blocked</html>")]
    [InlineData("{\"rows\": []}")]
    [InlineData("{\"_data\": [], \"_page\": {\"next\": \"WyIwMDYy\"}}")]
    [InlineData("{\"_data\": [{\"reg_nr\": \"XVP-1\"}]}")]
    public void An_answer_that_is_not_one_page_of_rows_is_a_format_error(string body) =>
        Should.Throw<SeimasFormatException>(() => ProposalParser.Parse(Encoding.UTF8.GetBytes(body)));
}
