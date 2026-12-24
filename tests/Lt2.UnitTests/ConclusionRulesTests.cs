using Lt2.Parliament;
using Lt2.Parliament.Import.Conclusions;

namespace Lt2.UnitTests;

/// <summary>Design 8.32.3, "Reading the conclusions": a conclusion's committee is the current committee of that name, any case and spacing.</summary>
public sealed class ConclusionRulesTests
{
    private static readonly CommitteeRef[] Committees =
        [
        new("biudzeto-ir-finansu-komitetas", "Biudžeto ir finansų komitetas"), new("kulturos-komitetas", "Kultūros komitetas"),
        new("ekonomikos-ir-inovaciju-komitetas", "Ekonomikos ir inovacijų komitetas"), new("teises-ir-teisetvarkos-komitetas", "Teisės ir teisėtvarkos komitetas"),
    ];

    [Theory]
    [InlineData("biudžeto ir finansų komitetas", "biudzeto-ir-finansu-komitetas")]
    [InlineData("KULTŪROS  KOMITETAS", "kulturos-komitetas")]
    public void A_committee_is_found_by_its_name_in_any_case_and_spacing(string written, string slug) =>
        ConclusionRules.Committee(written, Committees)!.Slug.ShouldBe(slug);

    /// <summary>The committee was renamed during the term (its conclusions of 2025-11 and 2026-04 have the old name).</summary>
    [Fact]
    public void A_committee_is_found_by_its_former_name() =>
        ConclusionRules.Committee("EKONOMIKOS KOMITETAS", Committees)!.Slug.ShouldBe("ekonomikos-ir-inovaciju-komitetas");

    [Theory]
    [InlineData("TEISĖS IR TEiSĖTVARKO KOMItETAS")]
    [InlineData("Teisės ir teisėtvarkoss komitetas")]
    [InlineData("Teisės ir teisetvarkos komitetas")]
    [InlineData("Teisės ir teisėtvarkos komitetass")]
    public void A_name_one_letter_off_is_the_committee(string written) =>
        ConclusionRules.Committee(written, Committees)!.Slug.ShouldBe("teises-ir-teisetvarkos-komitetas");

    [Theory]
    [InlineData("Ateities komitetas")]
    [InlineData("Teisės ir tesėtvarko komitetas")]
    [InlineData("")]
    public void A_name_no_current_committee_has_finds_none(string written) =>
        ConclusionRules.Committee(written, Committees).ShouldBeNull();

    [Fact]
    public void A_name_one_letter_off_two_committees_finds_none() =>
        ConclusionRules.Committee("Kultūras komitetas", [new("a", "Kultūros komitetas"), new("b", "Kultūrus komitetas")]).ShouldBeNull();
}
