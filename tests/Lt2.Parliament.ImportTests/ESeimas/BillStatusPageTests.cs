using System.Text;
using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Outcomes;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.Parliament.ImportTests.ESeimas;

/// <summary>
/// Design 7.2, "How a bill ended": the status on a bill's e-seimas page, read from the page recorded for its related documents
/// (<c>ESeimas/Recorded</c>, an old revision) and invented ones in the layout seen on adopted and rejected bills' pages on
/// 2026-12-22; and the same status in the recorded open-data answer.
/// </summary>
public sealed class BillStatusPageTests
{
    internal static string Page(string status, params (string Day, string Event, string? Note)[] lines) =>
        "<html><body><table role=\"grid\"><tr><td role=\"gridcell\" class=\"ui-panelgrid-cell\">Būsena:</td><td role=\"gridcell\" class=\"ui-panelgrid-cell\">"
        + status + "<img id=\"mainForm:chronologyOverlayLink\" src=\"/list_16.png\" alt=\"\" />"
        + "<div id=\"mainForm:chronologyOverlay\" class=\"ui-overlaypanel\"><div class=\"ui-overlaypanel-content\"><div id=\"mainForm:j_id_35_10\" class=\"ui-outputpanel\">"
        + string.Concat(lines.Select(l => l.Day + "<span style=\"margin-left: 5px\">" + l.Event + "</span>"
            + (l.Note is null ? "" : "<span style=\"margin-left: 5px\">(" + l.Note + ")</span>") + "<br />"))
        + "</div></div></div></td></tr></table></body></html>";

    private static readonly (string, string, string?) Registered = ("2026-09-04", "Projektas užregistruotas registre", "XVP-0412");

    private static readonly DateOnly RegisteredDay = new(2026, 9, 4);

    [Fact]
    public void The_recorded_page_of_an_old_revision_has_a_status_and_no_outcome() =>
        BillStatusPage.Parse(RecordedAgendaTests.Recorded("related-docs-1-portal.html.gz"))
            .ShouldBe(new BillStatusRead("Senas variantas (kai užregistruotas kitas variantas)", null, null) { RegisteredOn = new DateOnly(2026, 4, 3), IsOlderText = true });

    [Fact]
    public void An_adopted_a_rejected_and_a_withdrawn_bills_page_give_the_day_and_the_acts_number()
    {
        BillStatusPage.Parse(Page("Priimtas teisės aktas", Registered, ("2026-11-12", "Projektas užregistruotas registre", "XVP-0412(2)"), ("2026-12-17", "Priimtas teisės aktas", "XV-1379")))
            .ShouldBe(new BillStatusRead("Priimtas teisės aktas", new StatedOutcome("adopted", new DateOnly(2026, 12, 17), "XV-1379"), null) { RegisteredOn = RegisteredDay });
        BillStatusPage.Parse(Page("Atmestas", Registered, ("2026-12-10", "Projektas atmestas", "XVP-0412")))
            .ShouldBe(new BillStatusRead("Atmestas", new StatedOutcome("rejected", new DateOnly(2026, 12, 10), null), null) { RegisteredOn = RegisteredDay });
        BillStatusPage.Parse(Page("Atsiimtas", Registered, ("2026-12-11", "Projektas atsiimtas", "XVP-0412")))
            .ShouldBe(new BillStatusRead("Atsiimtas", new StatedOutcome("withdrawn", new DateOnly(2026, 12, 11), null), null) { RegisteredOn = RegisteredDay });
    }

    [Fact]
    public void A_registered_bill_has_no_outcome_and_no_problem() =>
        BillStatusPage.Parse(Page("Registruotas", Registered)).ShouldBe(new BillStatusRead("Registruotas", null, null) { RegisteredOn = RegisteredDay });

    [Fact]
    public void A_page_without_a_status_or_an_ended_bill_without_its_day_is_a_problem()
    {
        BillStatusPage.Parse("<html><body>Paslauga laikinai neveikia</body></html>").ShouldBe(new BillStatusRead(null, null, "no-status"));
        BillStatusPage.Parse(Page("Atmestas")).ShouldBe(new BillStatusRead("Atmestas", null, "no-status"));
        BillStatusPage.Parse(Page("Atmestas", ("2026-12-10", "Priimtas teisės aktas", "XV-1379"))).ShouldBe(new BillStatusRead("Atmestas", null, "no-status"));
    }

    [Fact]
    public void The_recorded_open_data_answer_names_the_acts_adopted_from_its_two_bills() =>
        SeimasParsers.Projects(Encoding.UTF8.GetBytes(RecordedAgendaTests.Recorded("tais-docs-conclusions.xml.gz")))
            .Select(p => (p.BillNumber, p.RegisteredOn, p.Outcome)).ShouldBe(
            [
                ("XVP-1810", new DateOnly(2026, 9, 4), new StatedOutcome("adopted", new DateOnly(2026, 12, 17), "XV-1374")),
                ("XVP-1812", new DateOnly(2026, 9, 4), new StatedOutcome("adopted", new DateOnly(2026, 12, 17), "XV-1376")),
            ], ignoreOrder: true);
}

/// <summary>Design 7.2, "Who initiated a bill": the MPs among "Parengė:" of its page.</summary>
public sealed class BillInitiatorRuleTests
{
    private static readonly Guid Petraitis = Guid.NewGuid();
    private static readonly Guid Jonaitiene = Guid.NewGuid();

    private static readonly Dictionary<string, Guid> Mps = new() { ["jonas petraitis"] = Petraitis, ["ona jonaitienė"] = Jonaitiene };

    [Fact]
    public void The_recorded_page_of_a_government_bill_names_who_prepared_it_and_no_MP()
    {
        var prepared = BillStatusPage.PreparedBy(RecordedAgendaTests.Recorded("related-docs-1-portal.html.gz"));
        ProposalRules.Authors(prepared).ShouldBe(["Lietuvos Respublikos teisingumo ministerija", "Lietuvos Respublikos Vyriausybė"]);
        BillInitiatorRules.Of(prepared, Mps).ShouldBeEmpty();
    }

    [Fact]
    public void The_MPs_are_found_by_name_in_the_pages_order_whatever_stands_beside_them()
    {
        const string page = "<td class=\"ui-panelgrid-cell\">Parengė:</td><td class=\"ui-panelgrid-cell\">\n Lietuvos Respublikos Seimas,\n <span>Seimo narė Ona  Jonaitienė</span>, Jonas Petraitis, Seimo narys Jonas Petraitis, Vardenis Pavardenis</td>";
        BillInitiatorRules.Of(BillStatusPage.PreparedBy(page), Mps).ShouldBe([Jonaitiene, Petraitis]);
        BillStatusPage.PreparedBy("<html><body>Paslauga laikinai neveikia</body></html>").ShouldBeNull();
        BillInitiatorRules.Of(null, Mps).ShouldBeEmpty();
    }

    [Fact]
    public void The_open_data_names_who_prepared_a_first_text_and_says_nothing_of_a_later_one()
    {
        static string Document(string number, string names) =>
            $"<Document title=\"Išgalvotas\" projectRegistrationNo=\"{number}\" itemType=\"TAP\" url=\"https://e-seimas.lrs.lt/x\"><preparedBy>{names}</preparedBy></Document>";
        var body = "<TAISProjEvents><Documents>"
            + Document("XVP-9411", "<name>Seimo narys Jonas Petraitis</name><name>Seimo narė Ona Jonaitienė</name>")
            + Document("XVP-9412(2)", "<name>Aplinkos apsaugos komitetas</name>") + Document("XVP-9413", "") + "</Documents></TAISProjEvents>";
        SeimasParsers.Projects(Encoding.UTF8.GetBytes(body)).Select(p => p.PreparedBy).ShouldBe(["Seimo narys Jonas Petraitis, Seimo narė Ona Jonaitienė", null, null]);
    }
}
