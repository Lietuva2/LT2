using Lt2.Api.Contracts.Parliament;
using Lt2.Web.Client.Parliament;

namespace Lt2.UnitTests;

/// <summary>Design 7.3: the list of MPs by the first letter of the last name.</summary>
public sealed class MpLetterRulesTests
{
    private static MpListItem Mp(string lastName) => new(lastName, "Ona", lastName, "female", true, null, null);

    [Theory]
    [InlineData("Petraitis", "P")]
    [InlineData("Ąžuolas", "A")]
    [InlineData("Ėglė", "E")]
    [InlineData("Ylienė", "I")]
    [InlineData("Ūsas", "U")]
    [InlineData("Čepas", "Č")]
    [InlineData("Šilas", "Š")]
    [InlineData("žukas", "Ž")]
    public void A_long_or_nasal_vowel_stands_with_its_plain_one_and_a_letter_with_a_caron_is_its_own(string lastName, string letter) =>
        MpLetterRules.Letter(lastName).ShouldBe(letter);

    [Fact]
    public void Only_letters_that_have_mps_are_there_in_the_lists_order_each_with_its_own_plain_id()
    {
        var groups = MpLetterRules.Groups([Mp("Adomaitis"), Mp("Ąžuolas"), Mp("Balsys"), Mp("Sabas"), Mp("Šilas")]);

        groups.Select(g => $"{g.Letter} {g.Id} {g.Mps.Count}").ShouldBe(["A letter-a 2", "B letter-b 1", "S letter-s 1", "Š letter-s-caron 1"]);
    }
}
