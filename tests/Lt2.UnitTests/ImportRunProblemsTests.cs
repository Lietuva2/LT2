using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>
/// Design 7.2, "What each run brought": why a failed run failed, as <c>/seimo-duomenys</c> shows it, read from the error the run
/// stored; a fault of the server itself is named without its text.
/// </summary>
public sealed class ImportRunProblemsTests
{
    [Fact]
    public void An_unavailable_open_data_answer_names_the_request_and_what_came_back() =>
        ImportRunProblems.Of(ImportStatuses.Failed, "Seimas open data unavailable for p2b.ad_sp_balsavimai?posedzio_id=-501234: HTTP 503")
            .ShouldBe((ImportProblems.Unavailable, (string?)"p2b.ad_sp_balsavimai?posedzio_id=-501234: HTTP 503"));

    [Fact]
    public void An_unreadable_answer_gives_the_parsers_note() =>
        ImportRunProblems.Of(ImportStatuses.Failed, "Seimas answer could not be read: SeimasNarys has no asmens_id")
            .ShouldBe((ImportProblems.Unreadable, (string?)"SeimasNarys has no asmens_id"));

    [Fact]
    public void Some_unreadable_answers_name_only_their_requests() =>
        ImportRunProblems.Of(ImportStatuses.Failed, ImportRunProblems.SomeUnreadableError(
                ["p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=-60865: Object reference not set to an instance of an object.", "p2b.ad_seimo_posedziai?x=1: bad date"]))
            .ShouldBe((ImportProblems.SomeUnreadable, (string?)"2: p2b.ad_sp_balsavimo_rezultatai?balsavimo_id=-60865; p2b.ad_seimo_posedziai?x=1"));

    [Theory]
    [InlineData("NpgsqlException")]
    [InlineData("Connection refused to lt2-db-1 port 5432")]
    public void Any_other_error_is_an_internal_fault_without_its_text(string error) =>
        ImportRunProblems.Of(ImportStatuses.Failed, error).ShouldBe((ImportProblems.Internal, (string?)null));

    [Theory]
    [InlineData(ImportStatuses.Failed, "abandoned")]
    [InlineData(ImportStatuses.Failed, null)]
    [InlineData(ImportStatuses.Succeeded, "Seimas open data unavailable for p2b.ad_seimo_nariai: HTTP 503")]
    [InlineData(ImportStatuses.Running, null)]
    public void An_interrupted_running_or_succeeded_run_has_no_problem(string status, string? error) =>
        ImportRunProblems.Of(status, error).ShouldBeNull();

    [Fact]
    public void A_long_detail_is_cut()
    {
        var detail = ImportRunProblems.Of(ImportStatuses.Failed, "Seimas answer could not be read: " + new string('x', 1000))!.Value.Detail!;
        detail.Length.ShouldBe(ImportRunProblems.DetailMaxLength);
        detail.ShouldEndWith("…");
    }
}
