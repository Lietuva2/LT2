using Lt2.Parliament.Domain;
using Lt2.Parliament.Import.Parsing;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.2, "Read by the server": an agenda item as a committee day's line, and which sittings decide the day.</summary>
public sealed class CommitteeAgendaRulesTests
{
    private static readonly DateTimeOffset Morning = new(2026, 11, 18, 8, 0, 0, TimeSpan.Zero);

    private static ParsedCommitteeAgendaItem Item(string? number, bool main = true, string? stage = "svarstymas", string title = "Gyventojų pajamų mokesčio įstatymo pataisa") =>
        new(1, number, title, stage, main, null);

    [Fact]
    public void A_bill_the_committee_leads_is_a_line_with_its_revision_dropped_and_its_stage_lower_cased()
    {
        CommitteeAgendaRules.Line(Item("XVP-0412(2)", stage: "Svarstymas")).ShouldBe("XVP-0412 | svarstymas | Gyventojų pajamų mokesčio įstatymo pataisa");
        CommitteeAgendaRules.Line(Item("XVP-0412", stage: null)).ShouldBe("XVP-0412 |  | Gyventojų pajamų mokesčio įstatymo pataisa");
    }

    [Fact]
    public void A_bar_in_the_title_or_stage_is_read_as_a_slash_and_spaces_are_collapsed()
    {
        CommitteeAgendaRules.Line(Item("XVP-0412", title: "Vietinių  rinkliavų | įstatymo\npataisa")).ShouldBe("XVP-0412 | svarstymas | Vietinių rinkliavų / įstatymo pataisa");
    }

    [Theory]
    [InlineData("XVP-0412", false)]
    [InlineData("GP_XVP-2194", true)]
    [InlineData("ES-2026-146, COM/2026/710", true)]
    [InlineData("221", true)]
    [InlineData("XVP-0412, XVP-0413", true)]
    [InlineData(null, true)]
    public void An_additional_committees_bill_an_eu_document_a_control_question_or_no_number_is_no_line(string? number, bool main) =>
        CommitteeAgendaRules.Line(Item(number, main)).ShouldBeNull();

    [Fact]
    public void The_page_is_the_sittings_lrs_lt_agenda_page() =>
        CommitteeAgendaRules.PageOf(57157).ShouldBe("https://www.lrs.lt/sip/portal.show?p_r=38470&p_event_id=57157");

    private static CommitteeDaySitting Sitting(long id, int hour, int? items, string? lines, bool joint = false, bool cancelled = false, bool gone = false) =>
        new(id, Morning.AddHours(hour), joint, cancelled, gone, items, lines);

    [Fact]
    public void A_day_is_its_sittings_lines_by_start_once_every_agenda_is_drawn_up()
    {
        var day = CommitteeAgendaRules.Day([Sitting(2, 4, 3, "XVP-0533 | svarstymas | B"), Sitting(1, 0, 5, "XVP-0412 | svarstymas | A")]).ShouldNotBeNull();
        day.Lines.ShouldBe("XVP-0412 | svarstymas | A\nXVP-0533 | svarstymas | B");
        day.SourceUrl.ShouldBe(CommitteeAgendaRules.PageOf(1));
    }

    [Fact]
    public void A_day_with_an_agenda_not_read_or_not_drawn_up_is_not_decided()
    {
        CommitteeAgendaRules.Day([Sitting(1, 0, 5, "XVP-0412 | svarstymas | A"), Sitting(2, 4, null, null)]).ShouldBeNull();
        CommitteeAgendaRules.Day([Sitting(1, 0, 5, "XVP-0412 | svarstymas | A"), Sitting(2, 4, 0, "")]).ShouldBeNull();
    }

    [Fact]
    public void An_agenda_with_no_bill_the_committee_leads_makes_an_empty_day()
    {
        CommitteeAgendaRules.Day([Sitting(1, 0, 2, "")]).ShouldNotBeNull().Lines.ShouldBe("");
    }

    [Fact]
    public void A_joint_sittings_bills_are_not_entered_but_its_agenda_counts_as_read()
    {
        CommitteeAgendaRules.Day([Sitting(1, 0, 2, "XVP-0412 | svarstymas | A", joint: true), Sitting(2, 4, 1, "XVP-0533 | svarstymas | B")])
            .ShouldNotBeNull().Lines.ShouldBe("XVP-0533 | svarstymas | B");
    }

    [Fact]
    public void Called_off_and_gone_sittings_do_not_count_and_a_day_of_only_called_off_ones_is_empty()
    {
        CommitteeAgendaRules.Day([Sitting(1, 0, null, null, cancelled: true), Sitting(2, 4, 1, "XVP-0533 | svarstymas | B")])
            .ShouldNotBeNull().Lines.ShouldBe("XVP-0533 | svarstymas | B");
        var off = CommitteeAgendaRules.Day([Sitting(1, 0, 3, "XVP-0412 | svarstymas | A", cancelled: true)]).ShouldNotBeNull();
        off.Lines.ShouldBe("");
        off.SourceUrl.ShouldBe(CommitteeAgendaRules.PageOf(1));
        CommitteeAgendaRules.Day([Sitting(1, 0, 3, "XVP-0412 | svarstymas | A", gone: true)]).ShouldBeNull();
    }
}
