using Lt2.Web.Client.Components;

namespace Lt2.UnitTests;

/// <summary>What an island opened in place goes into the page's address without taking out what another one put there (design 8.29.5).</summary>
public sealed class PageAddressTests
{
    [Theory]
    [InlineData("https://lt2.test/seimas/XVP-0412", "/seimas/XVP-0412?kalbos=visos")]
    [InlineData("https://lt2.test/seimas/XVP-0412#debates", "/seimas/XVP-0412?kalbos=visos")]
    [InlineData("https://lt2.test/seimas/XVP-0412?pasiulymai=25#proposals-list", "/seimas/XVP-0412?pasiulymai=25&kalbos=visos")]
    [InlineData("https://lt2.test/seimas/XVP-0412?kalbos=x&pasiulymai=25", "/seimas/XVP-0412?pasiulymai=25&kalbos=visos")]
    [InlineData("https://lt2.test/seimas/XVP-0412?q=%C5%A1eima", "/seimas/XVP-0412?q=%C5%A1eima&kalbos=visos")]
    public void The_parameter_is_set_once_and_the_others_stay(string address, string expected) =>
        PageAddress.With(address, "kalbos", "visos").ShouldBe(expected);

    [Theory]
    [InlineData("https://lt2.test/seimas/XVP-0412?pasiulymai=25#debates", true)]
    [InlineData("https://lt2.test/seimas/xvp-0412", true)]
    [InlineData("https://lt2.test/seimas/XVP-0412%282%29", false)]
    [InlineData("https://lt2.test/seimas/XVP-04120", false)]
    [InlineData("https://lt2.test/projektai?q=/seimas/XVP-0412", false)]
    public void An_address_belongs_to_a_page_by_its_path_alone(string address, bool own) =>
        PageAddress.IsOf(address, "/seimas/XVP-0412").ShouldBe(own);

    [Fact]
    public void A_path_is_compared_however_its_characters_are_written() =>
        PageAddress.IsOf("https://lt2.test/seimas/XVP-0412%282%29", "/seimas/XVP-0412(2)").ShouldBeTrue();
}
