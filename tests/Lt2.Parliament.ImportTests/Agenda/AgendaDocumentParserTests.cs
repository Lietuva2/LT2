using Lt2.Parliament.Import.Agenda;

namespace Lt2.Parliament.ImportTests.Agenda;

/// <summary>
/// Design 8.4, "Reading the draft agenda": a sitting day's draft agenda document as e-seimas gives its text, read as the browser
/// skill reads it. The document here is invented in the layout the skill reads (a table, a row per item: time, the number alone in
/// a cell, the title with its presenter, the stage); bills XVP-0412 and XVP-0533 and invented XVP-92xx.
/// </summary>
public sealed class AgendaDocumentParserTests
{
    internal static string Document(string date, params string[] rows) =>
        "<html><head><title>SPDD-218</title><style>td { color: black }</style></head><body>"
        + "<p>LIETUVOS RESPUBLIKOS SEIMAS</p>"
        + $"<p>Lietuvos Respublikos Seimo {date} (antradienio) posėdžių darbotvarkė</p>"
        + "<table><tr><th>Laikas</th><th>Nr.</th><th>Klausimas</th><th>Stadija</th></tr>"
        + "<tr><td>10.00</td><td></td><td>Darbotvarkės tvirtinimas</td><td></td></tr>"
        + string.Concat(rows)
        + "<tr><td>12.55</td><td></td><td>Balsavimo laikas</td><td></td></tr></table></body></html>";

    internal static string Row(string time, string number, string title, string stage) =>
        $"<tr><td>{time}</td><td><p>{number}</p></td><td>{title} <br/>teikėjas – Jonas Petraitis</td><td>{stage}</td></tr>";

    [Fact]
    public void Each_bill_row_becomes_a_line_with_its_stage_and_title_and_the_day_comes_from_the_heading()
    {
        var parse = AgendaDocumentParser.Parse(Document("2026 m. gruodžio 22 d.",
            Row("10.05", "XVP-0412(2)", "Gyventojų pajamų mokesčio įstatymo pataisa", "Antrasis svarstymas"),
            Row("10.20", "XVP-0533", "Įstatymo projektas | su brūkšniu", "Pateikimas, svarstymas, priėmimas"),
            Row("10.40", "XVP-9201", "Išgalvoto nutarimo projektas", "Informacija")));

        parse.Succeeded.ShouldBeTrue();
        parse.Day.ShouldBe(new DateOnly(2026, 12, 22));
        parse.Count.ShouldBe(3);
        parse.Lines.ShouldBe(
            "XVP-0412(2) | antrasis svarstymas | Gyventojų pajamų mokesčio įstatymo pataisa\n"
            + "XVP-0533 | pateikimas, svarstymas, priėmimas | Įstatymo projektas / su brūkšniu\n"
            + "XVP-9201 |  | Išgalvoto nutarimo projektas");
    }

    [Fact]
    public void A_number_listed_twice_keeps_its_first_row()
    {
        var parse = AgendaDocumentParser.Parse(Document("2026 m. gruodžio 22 d.",
            Row("10.05", "XVP-0412", "Pirmas", "Pateikimas"),
            Row("15.00", "XVP-0412", "Antras", "Priėmimas")));

        parse.Count.ShouldBe(1);
        parse.Lines.ShouldBe("XVP-0412 | pateikimas | Pirmas");
    }

    [Fact]
    public void A_number_inside_a_sentence_is_not_a_bill_row()
    {
        var parse = AgendaDocumentParser.Parse(Document("2026 m. gruodžio 22 d.",
            "<tr><td>11.00</td><td>Informacija apie XVP-0412 svarstymą komitete</td><td></td></tr>"));

        parse.Succeeded.ShouldBeTrue();
        parse.Count.ShouldBe(0);
    }

    [Fact]
    public void A_text_without_the_agenda_heading_is_refused()
    {
        var parse = AgendaDocumentParser.Parse("<html><body><p>Seimo posėdžio stenograma</p><table><tr><td>XVP-0412</td></tr></table></body></html>");

        parse.Succeeded.ShouldBeFalse();
        parse.Day.ShouldBeNull();
    }

    [Fact]
    public void A_text_without_table_rows_is_refused_as_not_loaded()
    {
        var parse = AgendaDocumentParser.Parse("<html><body><p>Lietuvos Respublikos Seimo 2026 m. gruodžio 22 d. (antradienio) posėdžių darbotvarkė</p></body></html>");

        parse.Succeeded.ShouldBeFalse();
        parse.Day.ShouldBe(new DateOnly(2026, 12, 22));
    }

    [Theory]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/89BD6DC1aaaa11f1aaaa000000000218", "89bd6dc1aaaa11f1aaaa000000000218")]
    [InlineData("https://e-seimas.lrs.lt/rs/legalact/TAK/89bd6dc1aaaa11f1aaaa000000000218/", "89bd6dc1aaaa11f1aaaa000000000218")]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/89bd6dc1aaaa11f1aaaa000000000218?jfwid=x", "89bd6dc1aaaa11f1aaaa000000000218")]
    [InlineData("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/89bd6dc1aaaa11f1aaaa000000000218", null)]
    [InlineData("https://www.lrs.lt/sip/portal.show?p_r=35727", null)]
    [InlineData("http://e-seimas.lrs.lt/portal/legalAct/lt/TAK/89bd6dc1aaaa11f1aaaa000000000218", null)]
    public void Only_an_e_seimas_TAK_document_is_read(string address, string? id) => AgendaDocumentReader.DocumentId(address).ShouldBe(id);
}
