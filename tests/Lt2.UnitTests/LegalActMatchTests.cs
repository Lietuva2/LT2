using System.Text;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>
/// Design 7.2 (owner, 2026-12-16): which act in the Register of Legal Acts the Seimas adopted from a bill, by the adoption
/// day and the title, and how the register's answer is read. The titles are shaped as the Seimas and TAR write them.
/// </summary>
public sealed class LegalActMatchTests
{
    [Theory]
    [InlineData(
        "Gyventojų pajamų mokesčio įstatymo Nr. IX-1007 6 straipsnio pakeitimo įstatymo projektas",
        "Lietuvos Respublikos gyventojų pajamų mokesčio įstatymo Nr. IX-1007 6 straipsnio pakeitimo įstatymas")]
    [InlineData(
        "Pakuočių ir pakuočių atliekų tvarkymo įstatymo Nr. IX-517 pakeitimo įstatymo projektas (nauja redakcija)",
        "Lietuvos Respublikos pakuočių ir pakuočių atliekų tvarkymo įstatymo Nr. IX-517 pakeitimo įstatymas")]
    [InlineData(
        "Seimo nutarimo „Dėl Lietuvos Respublikos Seimo 2024 m. gruodžio 3 d. nutarimo Nr. XV-25 „Dėl Lietuvos Respublikos Seimo komisijų sudarymo“ pakeitimo“ projektas",
        "Dėl Lietuvos Respublikos Seimo 2024 m. gruodžio 3 d. nutarimo Nr. XV-25 „Dėl Lietuvos Respublikos Seimo komisijų sudarymo“ pakeitimo")]
    [InlineData(
        "Įstatymo „Dėl Europos Sąjungos Dirbtinio intelekto akto įgyvendinimo“ projektas",
        "Lietuvos Respublikos įstatymas dėl Europos Sąjungos Dirbtinio intelekto akto įgyvendinimo")]
    [InlineData(
        "Referendumo konstitucinio įstatymo Nr. XIV-1163 12 straipsnio ir priedo pakeitimo konstitucinio įstatymo projektas",
        "Lietuvos Respublikos referendumo konstitucinio įstatymo Nr. XIV-1163 12 straipsnio ir priedo pakeitimo konstitucinis įstatymas")]
    [InlineData(
        "Gėlo požeminio vandens gavybos gręžinių įteisinimo laikinojo įstatymo projektas",
        "Lietuvos Respublikos gėlo požeminio vandens gavybos gręžinių įteisinimo laikinasis įstatymas")]
    [InlineData(
        "Seimo apdovanojimo- Aleksandro Stulginskio žvaigždės įstatymo Nr. XIV-117 2 straipsnio pakeitimo įstatymo projektas",
        "Lietuvos Respublikos Seimo apdovanojimo – Aleksandro Stulginskio žvaigždės įstatymo Nr. XIV-117 2 straipsnio pakeitimo įstatymas")]
    [InlineData(
        "Miškų įstatymo Nr. I- 671 7 straipsnio pakeitimo įstatymo projektas",
        "Lietuvos Respublikos miškų įstatymo Nr. I-671 7 straipsnio pakeitimo įstatymas")]
    public void A_bills_title_and_its_acts_title_have_the_same_key(string bill, string act) =>
        LegalActMatch.Key(bill).ShouldBe(LegalActMatch.Key(act));

    [Theory]
    [InlineData("Švietimo įstatymo Nr. I-1489 7, 8 ir 9 straipsnių pakeitimo įstatymo projektas", "švietimo įstatymo nr i - 1489")]
    [InlineData("Lietuvos Respublikos kelių transporto kodekso 1, 8-2 straipsnių pakeitimo įstatymas", "kelių transporto kodekso")]
    [InlineData("Dėl 2028 metais minimų Lietuvai svarbių įvykių ir asmenybių sukakčių", null)]
    public void The_act_a_title_amends_is_its_name_up_to_its_number_or_a_codes_name(string title, string? amended) =>
        LegalActMatch.Amends(title).ShouldBe(amended);

    private static readonly (string, string)[] Day =
    [
        ("XVP-0412", "Gyventojų pajamų mokesčio įstatymo Nr. IX-1007 6 straipsnio pakeitimo įstatymo projektas"),
        ("XVP-0533", "Švietimo įstatymo Nr. I-1489 7, 8 ir 9 straipsnių pakeitimo įstatymo projektas"),
        ("XVP-0618", "Seimo nutarimo „Dėl pavyzdinės komisijos sudarymo“ projektas"),
    ];

    private static readonly (string, string)[] Acts =
    [
        ("a1", "Lietuvos Respublikos gyventojų pajamų mokesčio įstatymo Nr. IX-1007 6 straipsnio pakeitimo įstatymas"),
        ("a2", "Lietuvos Respublikos švietimo įstatymo Nr. I-1489 7, 8, 9 ir 12 straipsnių pakeitimo įstatymas"),
        ("a3", "Dėl pavyzdinės komisijos sudarymo"),
        ("a4", "Lietuvos Respublikos kelių įstatymo Nr. I-891 17-1 straipsnio pakeitimo įstatymas"),
    ];

    [Fact]
    public void A_bill_is_matched_to_the_one_act_of_its_adoption_day_with_the_same_title() =>
        LegalActMatch.Match("XVP-0412", Day, Acts).ShouldBe("a1");

    [Fact]
    public void A_draft_resolution_is_matched_to_the_resolution_titled_by_its_quoted_title() =>
        LegalActMatch.Match("XVP-0618", Day, Acts).ShouldBe("a3");

    [Fact]
    public void A_bill_whose_articles_changed_on_the_way_is_matched_by_the_act_it_amends_when_no_other_of_the_day_amends_it() =>
        LegalActMatch.Match("XVP-0533", Day, Acts).ShouldBe("a2");

    [Fact]
    public void An_act_the_bill_amends_with_another_bill_of_the_day_is_no_match()
    {
        (string, string)[] day = [.. Day, ("XVP-0534", "Švietimo įstatymo Nr. I-1489 20 straipsnio pakeitimo įstatymo projektas")];

        LegalActMatch.Match("XVP-0533", day, Acts).ShouldBeNull();
    }

    [Fact]
    public void Two_bills_of_one_day_with_the_same_title_get_no_act()
    {
        (string, string)[] day = [.. Day, ("XVP-0619", "Seimo nutarimo „Dėl pavyzdinės komisijos sudarymo“ projektas")];
        (string, string)[] acts = [.. Acts, ("a5", "Dėl pavyzdinės komisijos sudarymo")];

        LegalActMatch.Match("XVP-0618", day, acts).ShouldBeNull();
        LegalActMatch.Match("XVP-0618", day, Acts).ShouldBeNull("one act for two bills is not sure either");
    }

    [Fact]
    public void A_bill_with_no_act_of_its_title_or_amended_act_that_day_gets_none()
    {
        (string, string)[] day = [("XVP-0700", "Seimo nutarimo „Dėl Laisvės premijos paskyrimo Petrui Pavyzdžiui“ projektas")];

        LegalActMatch.Match("XVP-0700", day, [("a6", "Dėl Laisvės premijos paskyrimo Jonui Pavyzdžiui")]).ShouldBeNull();
        LegalActMatch.Match("XVP-0700", day, []).ShouldBeNull();
        LegalActMatch.Match("XVP-0701", day, Acts).ShouldBeNull("a bill not among the day's bills");
    }

    private static byte[] Answer(string rows, int total) => Encoding.UTF8.GetBytes($$"""{"data": [{{rows}}], "total": {{total}}}""");

    private const string Row = """
        {"dokumento_id": "abc", "atv_dok_nr": " XV-1 ", "rusis": "Įstatymas", "pavadinimas": "Pavyzdinio įstatymo pakeitimo įstatymas",
         "priimtas": "2026-12-03", "paskelbta_tar": "2026-12-11", "tar_kodas": "2026-1", "isigalioja": "2027-01-01",
         "isigal_sal": "2 straipsnis įsigalioja 2026-12-12.", "negalioja": null, "nuoroda": "https://e-tar.lt/portal/lt/legalAct/abc"}
        """;

    [Fact]
    public void A_registers_row_is_read_with_its_dates_and_note()
    {
        var act = LegalActParser.Parse(Answer(Row, 1)).ShouldHaveSingleItem();

        act.ShouldBe(new ParsedLegalAct(
            "abc", "XV-1", "Įstatymas", "Pavyzdinio įstatymo pakeitimo įstatymas", new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 11), "2026-1",
            new DateOnly(2027, 1, 1), "2 straipsnis įsigalioja 2026-12-12.", null, "https://e-tar.lt/portal/lt/legalAct/abc"));
    }

    [Theory]
    [InlineData("\"priimtas\": \"2026-12-03\"", "\"priimtas\": null")]
    [InlineData("https://e-tar.lt/", "http://e-tar.lt/")]
    [InlineData("https://e-tar.lt/", "https://pavyzdys.test/")]
    [InlineData("\" XV-1 \"", "null")]
    public void A_row_without_an_adoption_day_a_number_or_an_https_e_tar_link_is_dropped(string field, string replaced) =>
        LegalActParser.Parse(Answer(Row.Replace(field, replaced, StringComparison.Ordinal), 1)).ShouldBeEmpty();

    [Fact]
    public void An_answer_with_fewer_rows_than_its_total_is_a_format_error() =>
        Should.Throw<SeimasFormatException>(() => LegalActParser.Parse(Answer(Row, 2)));

    [Fact]
    public void An_answer_without_a_data_array_is_a_format_error() =>
        Should.Throw<SeimasFormatException>(() => LegalActParser.Parse("""{"success": false}"""u8.ToArray()));
}
