using Lt2.Parliament.Import.Agenda;

namespace Lt2.Parliament.ImportTests.Agenda;

/// <summary>Design 8.4: a sitting's date and a stage as the Seimas's agendas write them.</summary>
public sealed class AgendaParserTests
{
    [Theory]
    [InlineData("2026 m. gruodžio 1 d.", 2026, 12, 1)]
    [InlineData("2027 m. sausio 14 d. (ketvirtadienis)", 2027, 1, 14)]
    public void A_sitting_date_is_read_as_lrs_lt_writes_it(string text, int year, int month, int day) =>
        AgendaParser.DateOf(text).ShouldBe(new DateOnly(year, month, day));

    [Theory]
    [InlineData("2026 m. vasario 30 d.")]
    [InlineData("2026 m. lapkritis 17 d.")]
    public void A_date_that_cannot_be_one_is_not(string text) => AgendaParser.DateOf(text).ShouldBeNull();

    [Theory]
    [InlineData("Pateikimas", "presentation")]
    [InlineData("pakartotinis svarstymas", "consideration")]
    [InlineData("Priėmimo stadija", "adoption")]
    [InlineData("Informacija", null)]
    public void The_stage_is_read_from_the_row_in_any_form(string text, string? stage) => AgendaParser.StageOf(text).ShouldBe(stage);

    [Theory]
    [InlineData("XVP-2039 Seimo nutarimo projektas Pateikimas, svarstymas, priėmimas", "adoption")]
    [InlineData("XVP-1405 Įstatymo projektas Svarstymas, priėmimas", "adoption")]
    [InlineData("XVP-1406 Įstatymo projektas Pateikimas, svarstymas", "consideration")]
    [InlineData("XVP-1407 Dėl priėmimo į pilietybę tvarkos Pateikimas", "adoption")]
    public void A_combined_stage_is_its_furthest_and_the_first_stage_named_still_counts(string text, string stage) =>
        AgendaParser.StageOf(text).ShouldBe(stage);
}
