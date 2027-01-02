using System.Text.Json;
using Lt2.Parliament.Import.BillTexts;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.13, "Reading the official texts": a bill's documents against the exchange recorded from e-seimas on 2026-12-21
/// (<c>ESeimas/Recorded</c>): the portal page's form makes the request that opened the related-documents tab, the tab's
/// answer gives the explanatory note, and a document's Word-exported HTML reads as plain paragraphs.
/// </summary>
public sealed class RecordedBillTextTests
{
    [Fact]
    public void The_portal_page_s_form_makes_the_recorded_related_documents_request()
    {
        var form = BillTextPages.Form(RecordedAgendaTests.Recorded("related-docs-1-portal.html.gz"));

        form.ShouldNotBeNull();
        form.Action.ShouldBe("/portal/legalAct/lt?documentId=105522302f2b11f1aa25f92450b16e7d&category=TAP&buildNumber=5eb641823b4ec73b4262b2c7c35b44d009b35fbe");
        form.ViewState.Length.ShouldBe(6444);
        var path = Path.Combine(Lt2.Tests.Repository.RootPath, "tests", "Lt2.Parliament.ImportTests", "ESeimas", "Recorded", "related-docs-2-request.json");
        using var recorded = JsonDocument.Parse(File.ReadAllText(path));
        recorded.RootElement.GetProperty("url").GetString()
            .ShouldBe("https://e-seimas.lrs.lt" + form.Action, "the request goes where the form posts");
        var expected = recorded.RootElement.GetProperty("form").EnumerateArray()
            .Select(f => $"{f.GetProperty("name").GetString()}={f.GetProperty("value").GetString()}")
            .Where(f => !f.StartsWith("jakarta.faces.ViewState=", StringComparison.Ordinal))
            .ToList();
        var request = BillTextPages.RelatedRequest(form);
        request.Single(f => f.Key == "jakarta.faces.ViewState").Value.ShouldBe(form.ViewState);
        request.Where(f => f.Key != "jakarta.faces.ViewState").Select(f => $"{f.Key}={f.Value}").ToList().ShouldBe(expected);
    }

    [Fact]
    public void The_portal_page_gives_the_bill_s_registration_number_and_day()
    {
        BillTextPages.Registration(RecordedAgendaTests.Recorded("related-docs-1-portal.html.gz")).ShouldBe(("XVP-1375", new DateOnly(2026, 4, 3)));
        BillTextPages.Registration("<html><body>Just a moment...</body></html>").ShouldBe((null, null));
    }

    [Fact]
    public void The_related_documents_tab_lists_each_document_and_gives_the_explanatory_note()
    {
        var related = BillTextPages.Related(RecordedAgendaTests.Recorded("related-docs-2-response.xml.gz"));

        related.ShouldNotBeNull();
        related.Select(d => $"{d.Kind} | {d.Id} | {d.Category} | {d.Day:yyyy-MM-dd}").ToList().ShouldBe([
            "Įstatymas IX-2327 2004-07-08 | TAIS.238254 | TAD | 2004-07-08",
            "Įstatymo projektas | 354304e0df4811f181e8d535060c517b | TAP | ",
            "Nutarimas 211 2026-04-01 | 25f075112e6b11f18390fc7af895c2ec | TAD | 2026-04-01",
            "Įstatymo projektas | 38b7d6622f2a11f1aa25f92450b16e7d | TAP | ",
            "Teisės departamento išvada XVP-1375 2026-04-16 | 910bcd42395111f1806d92b9b35aed3b | TAK | 2026-04-16",
            "Aiškinamasis raštas XVP-1375 2026-04-03 | 7609d0d02f2b11f1aa25f92450b16e7d | TAK | 2026-04-03",
            "Lyginamasis variantas XVP-1375 2026-04-03 | 3eb1b9902f2b11f1aa25f92450b16e7d | TAK | 2026-04-03",
        ]);
        BillTextPages.ExplanatoryNote(related).ShouldNotBeNull().Id.ShouldBe("7609d0d02f2b11f1aa25f92450b16e7d");
        BillTextPages.Comparison(related).ShouldNotBeNull().Id.ShouldBe("3eb1b9902f2b11f1aa25f92450b16e7d");
        BillTextPages.Comparison(related.Take(6)).ShouldBeNull();
    }

    [Fact]
    public void The_version_before_is_known_by_its_heading_and_another_bill_on_the_same_matter_is_not_it()
    {
        var recorded = RecordedAgendaTests.Recorded("related-docs-2-response.xml.gz");
        var related = BillTextPages.Related(recorded).ShouldNotBeNull();
        related.ShouldContain(d => d.Group.StartsWith("Kitas projekto variantas", StringComparison.Ordinal) && d.Category == "TAP");
        related[^1].Group.ShouldStartWith("Projektą lydintis dokumentas");
        BillTextPages.EarlierVersion(related).ShouldBeNull("a first version");

        // The heading as e-seimas writes it on a second version's page (XVP-1221(2), 2027-01-02).
        var second = BillTextPages.Related(recorded.Replace("Kitas projekto variantas", "Ankstesnis projekto variantas", StringComparison.Ordinal)).ShouldNotBeNull();
        BillTextPages.EarlierVersion(second).ShouldBe(related.First(d => d.Group.StartsWith("Kitas projekto variantas", StringComparison.Ordinal)).Id);
    }

    /// <summary>An answer that ends early may lack the latest document: it is no list, wherever it was cut.</summary>
    [Fact]
    public void A_related_documents_answer_cut_before_its_end_gives_no_list()
    {
        var whole = RecordedAgendaTests.Recorded("related-docs-2-response.xml.gz");
        foreach (var last in new[] { "Teisės departamento išvada XVP-1375", "Lyginamasis variantas XVP-1375", "<update id=\"j_id__v_0:jakarta.faces.ViewState:1\">", "</changes>" })
        {
            BillTextPages.Related(whole[..(whole.IndexOf(last, StringComparison.Ordinal) + last.Length)]).ShouldBeNull(last);
        }
    }

    [Fact]
    public void A_comparison_version_keeps_what_the_bill_strikes_out_and_what_it_sets_in_bold()
    {
        var car = MarkedText.Of(RecordedAgendaTests.Recorded("comparison-XVP-1412.html.gz"));
        car.ShouldContain("skirtą vežti ne daugiau kaip 8 [-žmones-] [+žmonėms+] (neskaičiuojant vairuotojo)");
        car.ShouldContain("netaikomi M1 klasės[+ grynųjų elektromobilių vertės daliai, neviršijančiai+] 50 000 eurų (įskaitant PVM)");
        car.Split('\n').ShouldContain("[+ 1 straipsnis. 62 straipsnio pakeitimas +]", "a heading is bold too");

        MarkedText.Of(RecordedAgendaTests.Recorded("comparison-XVP-641.html.gz")).Split('\n').ShouldContain(
            "[- 8 . Licencijos išduodamos ir registruojamos Sveikatos priežiūros ir farmacijos specialistų praktikos licencijų registre. -]");

        // The whole article is restated; the one word it puts in, twice, is all the bill changes.
        var tax = MarkedText.Of(RecordedAgendaTests.Recorded("comparison-XVP-2204.html.gz"));
        tax.ShouldContain("pakuočių atliekų [+surinkimo,+] naudojimo ir (ar) perdirbimo užduoties daliai");
        tax.ShouldNotContain("[-");
        tax.Split('\n').Where(l => l.Contains("[+", StringComparison.Ordinal) && !l.StartsWith("[+", StringComparison.Ordinal)).ShouldHaveSingleItem().Split("[+").Length.ShouldBe(3);
        tax.ShouldNotContain("_csrf_");
    }

    [Fact]
    public void Of_several_explanatory_notes_the_latest_is_read_and_none_gives_nothing()
    {
        RelatedDocument[] related =
        [
            new("Aiškinamasis raštas XVP-0412 2026-04-03", "00000000aaaa11f1aaaa000000000001", "TAK", new DateOnly(2026, 4, 3)),
            new("Aiškinamasis raštas XVP-0412(2) 2026-05-10", "00000000aaaa11f1aaaa000000000002", "TAK", new DateOnly(2026, 5, 10)),
            new("Aiškinamasis raštas XVP-0412 2026-06-01", "TAIS.1", "TAK", new DateOnly(2026, 6, 1)),
            new("Teisės departamento išvada XVP-0412 2026-06-02", "00000000aaaa11f1aaaa000000000003", "TAK", new DateOnly(2026, 6, 2)),
        ];

        BillTextPages.ExplanatoryNote(related).ShouldNotBeNull().Id.ShouldBe("00000000aaaa11f1aaaa000000000002", "the latest one whose text can be read");
        BillTextPages.ExplanatoryNote(related[3..]).ShouldBeNull();
    }

    [Fact]
    public void A_document_reads_as_plain_paragraphs_without_its_styles()
    {
        var text = BillTextPages.PlainText(RecordedAgendaTests.Recorded("conclusion-text.html.gz"));

        text.ShouldNotContain("font-family");
        text.ShouldNotContain("<p", Case.Insensitive);
        text.ShouldContain("„Šis terminas nustatomas <...> ir skaičiuojamas nuo <...> šio straipsnio", Case.Sensitive, "a paragraph's wrapped lines are one line");
        text.ShouldContain("PAGRINDINIO KOMITETO IŠVADA");
        text.Split('\n').ShouldContain(l => l.StartsWith("2026-11-11 Nr.", StringComparison.Ordinal), "the date line is its own paragraph");
        text.Split('\n').ShouldAllBe(l => l.Length > 0 && l == l.Trim());
    }

    [Fact]
    public void Plain_text_keeps_paragraphs_and_table_cells_apart_and_decodes_entities()
    {
        BillTextPages.PlainText("<html><head><title>x</title><style>p{}</style></head><body><!-- c --><p>Pirmas&nbsp; straipsnis</p>"
                + "<p>&bdquo;Tekstas&ldquo;\r\n eina<br>toliau</p><table><tr><td>1.</td><td>Eilutė</td></tr></table><script>alert(1)</script></body></html>")
            .ShouldBe("Pirmas straipsnis\n„Tekstas“ eina\ntoliau\n1. Eilutė");
        BillTextPages.PlainText("<html><body> </body></html>").ShouldBe("");
    }

    [Theory]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/e9b6d2c0efe811f19c7ded9c3cba75ff", "e9b6d2c0efe811f19c7ded9c3cba75ff")]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/E9B6D2C0EFE811F19C7DED9C3CBA75FF?jfwid=x", "e9b6d2c0efe811f19c7ded9c3cba75ff")]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/TAIS.123456", null)]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/e9b6d2c0efe811f19c7ded9c3cba75ff", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_bill_s_text_is_named_by_its_e_seimas_address(string? address, string? id) =>
        BillTextPages.BillDocumentId(address).ShouldBe(id);

    [Fact]
    public void A_page_without_the_form_or_an_answer_that_is_not_the_tab_gives_nothing()
    {
        BillTextPages.Form("<html><body><form id=\"other\" action=\"/x\"></form></body></html>").ShouldBeNull();
        BillTextPages.Form("<html><body><form id=\"mainForm\" action=\"/x\"></form></body></html>").ShouldBeNull("no view state");
        BillTextPages.Related("<html><body>Just a moment...</body></html>").ShouldBeNull();
        BillTextPages.Related("<?xml version=\"1.0\"?><partial-response><changes><update id=\"mainForm:accordionRight\"><![CDATA[<div></div>]]></update></changes></partial-response>")
            .ShouldNotBeNull().ShouldBeEmpty();
    }
}
