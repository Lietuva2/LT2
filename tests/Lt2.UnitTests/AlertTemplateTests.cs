using Lt2.Notifications.Alerts;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Lt2.Vocabulary;
using Lt2.Web.Client.Appeals;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>The alerts' emails and their texts (design 9.4).</summary>
public sealed class AlertTemplateTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 27, 8, 5, 0, TimeSpan.Zero);

    private static readonly ResourceManagerStringLocalizerFactory Texts = new(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance);
    private static readonly StringLocalizer<EmailTemplates> L = new(Texts);
    private static readonly AlertTemplates Templates = new(L, Options.Create(new SiteOptions { Address = "https://lietuva2.test" }));

    [Fact]
    public void A_raised_alert_says_since_when_what_was_seen_and_what_to_look_at()
    {
        var email = Templates.Alert(new AlertEmail("budetojas@pavyzdys.test", "import-late", "raised", Since, null, "Seimo duomenys paskutinį kartą sėkmingai importuoti 2026-12-27 03:45."));

        email.Subject.ShouldBe("Lietuva 2.0 įspėjimas: vėluoja Seimo duomenys");
        email.TextBody.ShouldContain("nuo 2026-12-27 10:05 galioja svetainės įspėjimas.");
        email.TextBody.ShouldContain("Seimo duomenys paskutinį kartą sėkmingai importuoti 2026-12-27 03:45.");
        email.TextBody.ShouldContain(L["Alert.What.import-late"]);
        email.TextBody.ShouldContain("https://lietuva2.test/moderavimas/ispejimai");
        AlertTemplates.Page.ShouldBe(Lt2.Api.Contracts.Alerts.AlertRoutes.Page);
    }

    [Fact]
    public void An_alert_that_is_over_says_from_when_to_when_it_was()
    {
        var email = Templates.Alert(new AlertEmail("budetojas@pavyzdys.test", "emails-stopped", "over", Since, Since.AddHours(2), "Prisijungimo kodai laukia ilgiau nei tris minutes."));

        email.Subject.ShouldBe("Lietuva 2.0 įspėjimas baigėsi: laiškai neišeina");
        email.TextBody.ShouldContain("nuo 2026-12-27 10:05 iki 2026-12-27 12:05");
        email.TextBody.ShouldNotContain(L["Alert.What.emails-stopped"]);
    }

    [Fact]
    public void A_test_names_the_alerts_its_receiver_chose()
    {
        Templates.Test(new AlertTestEmail("budetojas@pavyzdys.test", ["bounces", "certificate"])).TextBody
            .ShouldContain("grįžta laiškai Seimo nariams; baigiasi svetainės sertifikatas");
        Templates.Test(new AlertTestEmail("budetojas@pavyzdys.test", [])).TextBody.ShouldContain(L["AlertTest.None"]);
    }

    [Fact]
    public void Every_alert_has_its_texts_in_the_emails_and_on_the_page()
    {
        var page = new StringLocalizer<AppealUi>(Texts);
        foreach (var kind in AlertKinds.All)
        {
            L["Alert.Name." + kind].ResourceNotFound.ShouldBeFalse(kind);
            L["Alert.What." + kind].ResourceNotFound.ShouldBeFalse(kind);
            (kind == AlertKinds.EmailsStopped || !L["Alert.Detail." + kind].ResourceNotFound).ShouldBeTrue(kind);
            page["Alerts.Kind." + kind].ResourceNotFound.ShouldBeFalse(kind);
            page["Alerts.When." + kind].ResourceNotFound.ShouldBeFalse(kind);
        }

        foreach (var word in new[] { "codes", "notices", "mp", "alerts", "failed" })
        {
            L["Alert.Email." + word].ResourceNotFound.ShouldBeFalse(word);
        }
    }

    [Fact]
    public void What_was_seen_is_one_sentence_a_reading()
    {
        AlertText.Detail(L, new AlertReading("emails-stopped", "raised", "codes", "failed"))
            .ShouldBe(L["Alert.Email.codes"] + " " + L["Alert.Email.failed"]);
        AlertText.Detail(L, new AlertReading("bounces", "raised", "7", "140")).ShouldBe("Per parą grįžo laiškų Seimo nariams: 7 iš 140.");
        AlertText.Detail(L, new AlertReading("import-late", "raised", (string?)null)).ShouldBe("Seimo duomenys dar nė karto nebuvo sėkmingai importuoti.");
    }
}
