using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 8.4, "Reading the draft agenda": the checks a day read from its document passes before the server saves it.</summary>
public sealed class AgendaDocumentRulesTests
{
    [Fact]
    public void A_day_read_whole_with_nothing_refused_is_saved() =>
        AgendaDocumentRules.Hold(documentCount: 12, refused: 0, bills: 12, kept: 10, removed: 1).ShouldBeNull();

    [Fact]
    public void A_refused_line_holds_the_day() =>
        AgendaDocumentRules.Hold(12, refused: 1, bills: 11, kept: 10, removed: 0).ShouldBe(AgendaDocumentHolds.RefusedLines);

    [Fact]
    public void Fewer_bills_than_the_document_lists_hold_the_day() =>
        AgendaDocumentRules.Hold(12, 0, bills: 11, kept: 10, removed: 0).ShouldBe(AgendaDocumentHolds.CountDiffers);

    [Theory]
    [InlineData(6, 3, null)]
    [InlineData(5, 3, AgendaDocumentHolds.TooManyRemoved)]
    [InlineData(0, 4, AgendaDocumentHolds.TooManyRemoved)]
    public void More_than_a_third_of_the_days_earlier_bills_taken_off_holds_it(int kept, int removed, string? hold) =>
        AgendaDocumentRules.Hold(documentCount: kept + 2, refused: 0, bills: kept + 2, kept: kept, removed: removed).ShouldBe(hold);

    [Fact]
    public void A_day_with_no_earlier_bills_takes_any_list() =>
        AgendaDocumentRules.Hold(documentCount: 30, refused: 0, bills: 30, kept: 0, removed: 0).ShouldBeNull();
}
