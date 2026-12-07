using Lt2.Parliament.Domain;

namespace Lt2.UnitTests;

/// <summary>Design 7.2, 8.12.1: the bills the Seimas considers together, from the agenda's sub-items of one item.</summary>
public sealed class TogetherRulesTests
{
    [Theory]
    [InlineData("1 -  4. 2.", "1 - 4")]
    [InlineData("1 - 4. 2", "1 - 4")]
    [InlineData("1-4.1.", "1-4")]
    [InlineData("7.2", "7")]
    public void A_sub_items_key_is_its_number_less_its_last_sub_number(string number, string key) =>
        TogetherRules.Key(number).ShouldBe(key);

    [Theory]
    [InlineData("241")]
    [InlineData("1 -  5.")]
    [InlineData("r -  2.")]
    [InlineData("r-15")]
    [InlineData(" ")]
    [InlineData(null)]
    public void An_item_with_no_sub_number_shares_nothing(string? number) =>
        TogetherRules.Key(number).ShouldBeNull();

    [Fact]
    public void A_bill_is_together_with_the_other_sub_items_of_its_item_in_the_same_sitting_by_number()
    {
        (long, string?, string)[] items =
        [
            (1, "1 -  4. 1.", "XVP-0414"),
            (1, "1 -  4. 2.", "XVP-0412"),
            (1, "1 -  4. 3.", "XVP-0413"),
            (1, "1 -  5. 1.", "XVP-0415"),
            (1, "2", "XVP-0416"),
            (2, "1 -  4. 2.", "XVP-0417"),
            (2, "3. 1.", "XVP-0412"),
            (2, "3. 2.", "XVP-0413"),
        ];

        TogetherRules.Together("XVP-0412", items).ShouldBe(["XVP-0413", "XVP-0414"]);
    }

    [Fact]
    public void A_bill_alone_under_its_item_is_together_with_nothing() =>
        TogetherRules.Together("XVP-0415", [(1, "1 -  5. 1.", "XVP-0415"), (1, "1 -  4. 1.", "XVP-0414"), (1, "6", "XVP-0416")]).ShouldBeEmpty();
}
