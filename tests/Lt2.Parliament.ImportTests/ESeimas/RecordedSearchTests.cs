using System.Text.Json;
using Lt2.Parliament.Import.Agenda;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 8.4, "Reading the draft agenda": the document search against the exchange recorded from e-seimas on 2026-12-21
/// (<c>ESeimas/Recorded</c>): the form read from the page makes the request the browser made, and the answer gives the sitting
/// days' agendas only.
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
}
