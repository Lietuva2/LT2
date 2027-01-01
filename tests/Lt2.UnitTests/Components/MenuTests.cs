using Bunit;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Lt2.UnitTests.Components;

/// <summary>
/// Design 8.21: the menu has one level, "Projektai", "Balsavimai", "Seimo nariai", "Suvestinės" and "Statistika"; each is current on
/// its own pages and on everything under them.
/// </summary>
public sealed class MenuTests : BunitContext
{
    public MenuTests()
    {
        Services.AddLocalization();
    }

    [Theory]
    [InlineData("/darbotvarke", "projects", "page")]
    [InlineData("projektai?rikiuoti=data", "projects", "true")]
    [InlineData("/projektai/uzdaryti/?q=x", "projects", "true")]
    [InlineData("/projektai/pasiulymai", "projects", "true")]
    [InlineData("/seimas/XVP-0412", "projects", "true")]
    [InlineData("/seimas/XVP-0412/istorija", "projects", "true")]
    [InlineData("/seimas/balsavimai?kas=visi#votes", "votes", "page")]
    [InlineData("/seimas/balsavimai/9001", "votes", "true")]
    [InlineData("/seimo-nariai?q=jonas", "mps", "page")]
    [InlineData("/p/jonas-petraitis", "mps", "true")]
    [InlineData("/p/jonas-petraitis/balsavimai", "mps", "true")]
    [InlineData("/frakcijos/reformu-partija", "mps", "true")]
    [InlineData("/komitetai/biudzeto", "mps", "true")]
    [InlineData("/suvestines/", "digests", "page")]
    [InlineData("/suvestines/2026-11-16", "digests", "true")]
    [InlineData("/suvestines/pristatymas", "digests", "true")]
    [InlineData("/statistika/?metai=2026", "statistics", "page")]
    public void A_menu_item_is_current_on_its_pages_and_everything_under_them(string path, string slug, string mark)
    {
        MenuSections.SectionOf(path).ShouldBe(slug);
        MenuSections.Items.Where(i => MenuSections.CurrentMark(i, path) is not null).ShouldHaveSingleItem().Slug.ShouldBe(slug);
        MenuSections.CurrentMark(MenuSections.Items.Single(i => i.Slug == slug), path).ShouldBe(mark);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/metodika")]
    [InlineData("/organizacijos")]
    [InlineData("/paskyra")]
    [InlineData("/prisijungti")]
    [InlineData("/suvestines/nustatymai/abcdefghijklmnopqrstuvwxyz")]
    [InlineData("/suvestines/kopijos/abcdefghijklmnopqrstuvwxyz")]
    [InlineData("/seimasx")]
    public void No_menu_item_is_current_elsewhere(string path) =>
        MenuSections.SectionOf(path).ShouldBeNull();

    /// <summary>Design 8.28.2: an item cannot be added or renamed without the line that says what its page is.</summary>
    [Fact]
    public void Every_item_of_the_menu_and_the_footer_has_a_name_and_a_line()
    {
        var texts = Services.GetRequiredService<IStringLocalizer<UiText>>();

        MenuSections.Items.ShouldNotBeEmpty();
        foreach (var item in MenuSections.Items)
        {
            texts[item.NameKey].ResourceNotFound.ShouldBeFalse(item.NameKey);
            texts[item.LineKey].ResourceNotFound.ShouldBeFalse(item.LineKey);
            texts[item.NameKey].Value.ShouldNotBeNullOrWhiteSpace(item.NameKey);
            texts[item.LineKey].Value.ShouldNotBeNullOrWhiteSpace(item.LineKey);
        }

        MenuSections.Items.Select(i => i.Slug).ShouldBeUnique();
        MenuSections.Items.Select(i => i.Path).ShouldBeUnique();
    }

    /// <summary>Design 8.21, 8.28.2: where each item stands, in the order every place shows them.</summary>
    [Fact]
    public void The_one_list_holds_the_menu_and_the_footer_in_their_order()
    {
        var texts = Services.GetRequiredService<IStringLocalizer<UiText>>();
        string[] Names(IEnumerable<MenuItem> items) => [.. items.Select(i => texts[i.NameKey].Value)];

        Names(MenuSections.In(MenuPlace.Bar)).ShouldBe(["Projektai", "Balsavimai", "Seimo nariai"], "the phone's bar, before \"Daugiau\"");
        Names(MenuSections.In(MenuPlace.Menu)).ShouldBe(["Suvestinės", "Statistika"], "under \"Daugiau\" on a phone");
        Names(MenuSections.In(MenuPlace.Account)).ShouldBe(["Paskyra"]);
        Names(MenuSections.In(MenuPlace.Member)).ShouldBe(["Veikla"], "before the others, for a signed-in member");
        Names(MenuSections.Browse).ShouldBe(["Projektai", "Balsavimai", "Seimo nariai", "Suvestinės", "Statistika"]);
        Names(MenuSections.In(MenuPlace.FooterAbout)).ShouldBe(["Metodika", "Seimo duomenys", "Moderavimo taisyklės", "Naudojimo taisyklės", "Privatumas", "Kontaktai"]);
        Names(MenuSections.In(MenuPlace.FooterTakePart)).ShouldBe(["Organizacijos", "Atsiliepimai", "Paremkite"]);
    }

    [Fact]
    public void Projektai_leads_to_what_is_coming() =>
        MenuSections.Items.Single(i => i.Slug == "projects").Path.ShouldBe("/darbotvarke");
}
