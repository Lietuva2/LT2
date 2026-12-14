using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>Design 8.30.4: the ask to pay a pledge says in one line how to withdraw it (owner, 2026-12-14).</summary>
public sealed class PledgeTemplateTests
{
    private static PledgeTemplates Templates() =>
        new(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions { Address = "https://lt2.pavyzdys.test" }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_ask_to_pay_links_to_the_page_where_the_pledge_is_withdrawn(bool monthly)
    {
        var email = Templates().Reminder(new PledgeReminderEmail(
            "ruta@pavyzdys.test", "Serveris metams", 20, monthly ? PledgeKinds.Monthly : PledgeKinds.Once, monthly ? 3 : 1, "LT2-M3X9", 0,
            new DateOnly(2027, 3, 1), "/parama#LT2-M3X9", Monthly: monthly, Path: "/parama"));

        email.TextBody.ShouldContain("Jei nebenorite paremti, pažadą galite atšaukti paramos puslapyje: https://lt2.pavyzdys.test/parama");
    }
}
