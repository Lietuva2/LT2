using System.Text.Json;
using Lt2.Parliament.Import.Agenda;
using Lt2.Parliament.Import.BillTexts;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.4, "Reading the draft agenda": the document search against the exchange recorded from e-seimas on 2026-12-21
/// (<c>ESeimas/Recorded</c>): the form read from the page makes the request the browser made, and the answer gives the sitting
/// days' agendas only. And design 8.13: a bill found by its registration number, against the results recorded on 2026-12-23.
/// </summary>
public sealed class RecordedSearchTests
{
    [Fact]
    public void The_form_read_from_the_page_makes_the_recorded_request()
    {
        var form = AgendaSearch.Form(RecordedAgendaTests.Recorded("agenda-search-1-page.html.gz"));

        form.ShouldNotBeNull();
        form.Action.ShouldBe("/portal/documentSearch/lt?buildNumber=5eb641823b4ec73b4262b2c7c35b44d009b35fbe");
        var path = Path.Combine(Lt2.Tests.Repository.RootPath, "tests", "Lt2.Parliament.ImportTests", "ESeimas", "Recorded", "agenda-search-2-request.json");
        using var recorded = JsonDocument.Parse(File.ReadAllText(path));
        var expected = recorded.RootElement.GetProperty("form").EnumerateArray()
            .Select(f => $"{f.GetProperty("name").GetString()}={f.GetProperty("value").GetString()}")
            .Where(f => !f.StartsWith("jakarta.faces.ViewState=", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        var request = AgendaSearch.Request(form);
        request.Count(f => f.Key == "jakarta.faces.ViewState").ShouldBe(1);
        request.Single(f => f.Key == "jakarta.faces.ViewState").Value.Length.ShouldBe(11032);
        request.Where(f => f.Key != "jakarta.faces.ViewState").Select(f => $"{f.Key}={f.Value}").Order(StringComparer.Ordinal).ToList()
            .ShouldBe(expected);
    }

    [Fact]
    public void The_answer_gives_each_sitting_day_s_agenda_and_leaves_out_the_elders_and_municipal_ones()
    {
        var hits = AgendaSearch.Hits(RecordedAgendaTests.Recorded("agenda-search-2-response.xml.gz"));

        hits.ShouldNotBeNull();
        hits.ShouldBe([
            new AgendaSearchHit("89bd6dc1f95711f1960acd8e813c4eb1", new DateOnly(2026, 12, 22)),
            new AgendaSearchHit("856847aff47911f19c7ded9c3cba75ff", new DateOnly(2026, 12, 17)),
            new AgendaSearchHit("d2d485d1f46a11f19c7ded9c3cba75ff", new DateOnly(2026, 12, 15)),
            new AgendaSearchHit("c7bdeed0ee6f11f198cfcb0c1049ce85", new DateOnly(2026, 12, 10)),
        ]);
    }

    [Fact]
    public void An_answer_without_the_results_table_gives_nothing_and_a_page_without_the_form_gives_no_form()
    {
        AgendaSearch.Hits("<partial-response><changes></changes></partial-response>").ShouldBeNull();
        AgendaSearch.Form("<html><body><form id=\"other\"></form></body></html>").ShouldBeNull();
    }

    [Fact]
    public void A_bill_s_search_fills_only_the_registration_number_and_a_form_without_that_field_makes_none()
    {
        var form = AgendaSearch.Form(RecordedAgendaTests.Recorded("agenda-search-1-page.html.gz")).ShouldNotBeNull();

        var request = BillSearch.Request(form, "XVP-2200").ShouldNotBeNull();
        request.Take(form.Fields.Count).Except(form.Fields).ShouldHaveSingleItem()
            .ShouldBe(new("searchCompositeComponent:contentForm:searchParamPane:j_id_2z:paramAdoptionNo", "XVP-2200"));
        request.ShouldContain(new KeyValuePair<string, string>("jakarta.faces.source", form.Button));

        var without = form with { Fields = form.Fields.Where(f => !f.Key.EndsWith(":paramAdoptionNo", StringComparison.Ordinal)).ToList() };
        BillSearch.Request(without, "XVP-2200").ShouldBeNull();
    }

    [Theory]
    [InlineData("bill-search-XVP-2200.html.gz", "XVP-2200", "68c67840f4a311f19c7ded9c3cba75ff")]
    [InlineData("bill-search-XVP-2200.html.gz", "XVP-22", null)]
    [InlineData("bill-search-none.html.gz", "XVP-9999", null)]
    public void A_bill_s_search_gives_the_bill_s_own_text_not_its_note_or_conclusions(string recorded, string number, string? id) =>
        BillSearch.Document(RecordedAgendaTests.Recorded(recorded), number).ShouldBe((true, id));

    [Fact]
    public void A_cut_answer_is_a_failed_search_even_when_it_lists_the_bill_s_text()
    {
        // The recording ends after the fourth of eleven rows, so nothing says whether a later revision followed.
        var cut = RecordedAgendaTests.Recorded("bill-search-XVP-1810.html.gz");

        BillSearch.Document(cut, "XVP-1810").ShouldBe((false, null));
        BillSearch.Document(cut + "</tbody>", "XVP-1810").ShouldBe((true, "4427a570e1c211f181e8d535060c517b"), "were these all the rows");
    }

    [Fact]
    public void Of_a_bill_s_several_texts_the_latest_revision_s_is_taken_whatever_the_order()
    {
        const string First = "6bca2b20a81f11f18b9f9d8d7019912a";
        const string Second = "4427a570e1c211f181e8d535060c517b";
        var answer = "<tbody id=\"searchCompositeComponent:contentForm:resultsTable_data\">" + Row(First, "XVP-1810") + Row(Second, "XVP-1810(2)") + "</tbody>";

        BillSearch.Document(answer, "XVP-1810").ShouldBe((true, Second));
        BillSearch.Document("<partial-response></partial-response>", "XVP-1810").ShouldBe((false, null));
        BillSearch.Document(answer, "XVP-1811").ShouldBe((true, null), "a whole table without the number is an ordinary miss");

        // Cut after the first revision's row, inside the second's, and right before the table's end: a failed search, not the older text.
        foreach (var end in new[] { answer.IndexOf("</tr>", StringComparison.Ordinal) + 5, answer.IndexOf("XVP-1810(2)", StringComparison.Ordinal), answer.IndexOf("</tbody>", StringComparison.Ordinal) })
        {
            BillSearch.Document(answer[..end], "XVP-1810").ShouldBe((false, null));
        }

        static string Row(string id, string number) =>
            $"<tr data-ri=\"0\" data-rk=\"{id}\"><td>1</td><td>Įstatymo projektas</td><td><a href=\"/portal/legalAct/lt?documentId={id}&amp;category=TAP\">Projektas</a></td><td>\n {number}\n </td></tr>";
    }
}
