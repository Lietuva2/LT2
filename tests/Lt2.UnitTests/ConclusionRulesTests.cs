using Lt2.Parliament;
using Lt2.Parliament.Import.Conclusions;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.3, "Reading the conclusions": a conclusion's committee is the current committee of that name, any case and spacing.</summary>
public sealed class ConclusionRulesTests
{
    private static readonly CommitteeRef[] Committees =
        [new("biudzeto-ir-finansu-komitetas", "Biudžeto ir finansų komitetas"), new("kulturos-komitetas", "Kultūros komitetas")];

    [Theory]
    [InlineData("biudžeto ir finansų komitetas", "biudzeto-ir-finansu-komitetas")]
    [InlineData("KULTŪROS  KOMITETAS", "kulturos-komitetas")]
    public void A_committee_is_found_by_its_name_in_any_case_and_spacing(string written, string slug) =>
        ConclusionRules.Committee(written, Committees)!.Slug.ShouldBe(slug);

    [Fact]
    public void A_name_no_current_committee_has_finds_none() =>
        ConclusionRules.Committee("Ekonomikos komitetas", Committees).ShouldBeNull();
}
