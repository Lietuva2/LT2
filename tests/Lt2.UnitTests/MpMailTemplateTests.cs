using Lt2.Notifications;
using Lt2.Notifications.Digests;
using Lt2.Notifications.MpMail;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>Design 8.19.3 to 8.19.5, appendix A: the summary an MP reads, its copy, the introduction letter and the notices.</summary>
public sealed class MpMailTemplateTests
{
    private const string Official = "pavyzdys.laima.uosyte@lrs.lt";
    private const string Token = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789_-abcde";
    private static readonly DateOnly Monday = new(2026, 11, 16);

    private static MpMailTemplates Templates() => new(
        new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
        Options.Create(new SiteOptions { Address = "https://lt2.test" }));

    private static MpDigestBill Bill(string number, MpStance? response = null) => new(
        new DigestItemInfo(
            number, "Gyventojų pajamų mokesčio įstatymo pataisa", "adoption", Monday.AddDays(3), 6800, 6150, 4280, 3900, null, null,
            [new DigestReason("for", "Gynyba finansuojama nekeliant PVM.", 1310), new DigestReason("against", "Skatina keisti rezidavimo vietą.", 970)],
            ForReasonCount: 14, AgainstReasonCount: 9),
        new DeliveryParty(number, "Reformų partija", 410, 520),
        response);

    private static MpDigestEmail Email(string recipient = "official", MpStance? response = null) => new(
        recipient == "official" ? Official : "padejeja@pavyzdys.test",
        recipient,
        "Laima Uosytė",
        "weekly",
        Monday,
        [Bill("XVP-0412", response)],
        MpMailPaths.PublicCopy(Monday),
        recipient == "official" ? MpMailPaths.Preferences(Token) : null,
        recipient == "official" ? MpMailPaths.OneClick(Token) : null,
        recipient == "official" ? null : MpMailPaths.StopCopies(Token),
        new DeliveryRef(Guid.NewGuid(), "laima-uosyte", recipient));

    /// <summary>Design 8.36 (owner, 2027-01-01): one line of numbers after the bills, each left out when it is 0; a copy speaks of the MP.</summary>
    [Theory]
    [InlineData("official", 3, 14, " Jus mini:\u00a03. Apie jūsų inicijuotus projektus arba jūsų pasiūlymus:\u00a014.")]
    [InlineData("official", 1200, 0, " Jus mini:\u00a01 200.")]
    [InlineData("official", 0, 2, " Apie jūsų inicijuotus projektus arba jūsų pasiūlymus:\u00a02.")]
    [InlineData("office", 3, 14, " Seimo narį mini:\u00a03. Apie Seimo nario inicijuotus projektus arba jo pasiūlymus:\u00a014.")]
    [InlineData("official", 0, 0, null)]
    public void The_line_of_numbers_says_what_was_written_about_the_mp(string recipient, int mentioning, int onOwn, string? line)
    {
        const string Start = "Dalyvių argumentai ir komentarai, paskelbti nuo 2026-09-14.";
        var mail = Templates().Digest(Email(recipient) with { Texts = new MpDigestTexts(new DateOnly(2026, 9, 14), mentioning, onOwn) });
        foreach (var body in new[] { mail.TextBody, System.Net.WebUtility.HtmlDecode(mail.HtmlBody!) })
        {
            if (line is null)
            {
                body.ShouldNotContain("Dalyvių argumentai ir komentarai, paskelbti");
            }
            else
            {
                body.ShouldContain(Start + line);
            }
        }

        Templates().Digest(Email(recipient)).TextBody.ShouldNotContain(Start);
    }

    /// <summary>Design 8.4, 8.13.1 (owner, 2026-12-30): the readable title leads and links, the official one stands under it, in both parts.</summary>
    [Fact]
    public void A_bill_leads_with_its_readable_title_and_has_the_official_one_under_it()
    {
        const string Title = "Gyventojų pajamų mokesčio įstatymo pataisa";
        var plain = Bill("XVP-0412");
        var readable = plain with { Item = plain.Item with { PlainTitle = "Didinamas <b>neapmokestinamųjų</b> pajamų dydis" } };

        var mail = Templates().Digest(Email() with { Bills = [readable] });
        mail.TextBody.ShouldContain("XVP-0412 · Didinamas <b>neapmokestinamųjų</b> pajamų dydis\nOficialus pavadinimas: " + Title + "\n");
        var html = System.Net.WebUtility.HtmlDecode(mail.HtmlBody!);
        mail.HtmlBody!.ShouldNotContain("<b>neapmokestinamųjų</b>", customMessage: "plain text, encoded on output");
        html.ShouldContain("pajamų dydis</a></h3>");
        html.ShouldContain(">Oficialus pavadinimas: " + Title + "</p>");

        var without = Templates().Digest(Email());
        without.TextBody.ShouldContain("XVP-0412 · " + Title);
        without.TextBody.ShouldNotContain("Oficialus pavadinimas");
        without.HtmlBody!.ShouldNotContain("Oficialus pavadinimas");
    }

    /// <summary>Design 8.33.7: an argument about a proposal to the bill says which in both parts, and that AI wrote the title when it did.</summary>
    [Fact]
    public void An_argument_about_a_proposal_says_which_one()
    {
        var plain = Bill("XVP-0412");
        var bill = plain with
        {
            Item = plain.Item with
            {
                Reasons =
                [
                    new DigestReason("for", "Šiuo atveju apmokestinimas būtų teisingas.", 12) { Proposals = [new("Mažesnis tarifas parduodant šeimos verslą", true), new("Didesnė riba", false)] },
                    new DigestReason("against", "Įsigaliojimas per ankstyvas.", 9) { Proposals = [new("Pataisa įsigaliotų metais vėliau", false)] },
                ],
            },
        };

        var email = Templates().Digest(Email() with { Bills = [bill] });

        email.TextBody.ShouldContain("Šiuo atveju apmokestinimas būtų teisingas. (12)\n    Apie pasiūlymą: „Mažesnis tarifas parduodant šeimos verslą“ (pavadinimą sukūrė DI)");
        email.TextBody.ShouldContain("Apie pasiūlymą: „Pataisa įsigaliotų metais vėliau“\n");
        System.Net.WebUtility.HtmlDecode(email.HtmlBody)!.ShouldContain("Apie pasiūlymą: „Pataisa įsigaliotų metais vėliau“</span>");
        Templates().Digest(Email()).TextBody.ShouldNotContain("Apie pasiūlymą");
    }

    [Fact]
    public void The_summary_has_both_sides_with_the_30_day_counts_and_the_arguments_without_authors()
    {
        var email = Templates().Digest(Email());

        email.To.ShouldBe(Official);
        email.Subject.ShouldBe("Lietuva 2.0 suvestinė Seimo nariams, 2026-11-16");
        email.TextBody.ShouldContain("XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa");
        email.TextBody.ShouldContain("Priėmimas · planuojama lapkričio 19 d.");
        email.TextBody.ShouldContain("Prašo balsuoti už: 6 800 (iš jų 6 150 – paskyros senesnės nei 30 d.)");
        email.TextBody.ShouldContain("Prašo balsuoti prieš: 4 280 (iš jų 3 900 – paskyros senesnės nei 30 d.)");
        email.TextBody.ShouldContain("Tarp nurodžiusiųjų, kad palaiko partiją „Reformų partija“, balsuoti už prašo 410.");
        email.TextBody.ShouldContain("· Gynyba finansuojama nekeliant PVM. (1 310)");
        email.TextBody.ShouldContain("· Skatina keisti rezidavimo vietą. (970)");
        email.TextBody.ShouldContain("Dažniausi argumentai už (iš 14):");
        email.TextBody.ShouldContain("Dažniausi argumentai prieš (iš 9):");
        email.HtmlBody.ShouldNotBeNull();
        email.HtmlBody.ShouldContain(">4 280</div>");
        email.Stream.ShouldBe("mp", "MP mail has its own stream");
    }

    [Theory]
    [InlineData(1240, 860, "už: 6 800 (iš jų patvirtintų asmenų: 1 240)", "prieš: 4 280 (iš jų patvirtintų asmenų: 860)")]
    [InlineData(1240, null, "už: 6 800 (iš jų patvirtintų asmenų: 1 240)", "prieš: 4 280\n")]
    public void The_confirmed_persons_stand_instead_of_the_30_day_counts(int? ofFor, int? ofAgainst, string forLine, string againstLine)
    {
        var plain = Bill("XVP-0412");
        var bill = plain with { Item = plain.Item with { ForConfirmed = ofFor, AgainstConfirmed = ofAgainst, SurgeSharePercent = 40, SurgeWindowHours = 24 } };
        var email = Templates().Digest(Email() with { Bills = [bill] });

        email.TextBody.ShouldContain(forLine);
        email.TextBody.ShouldContain(againstLine);
        email.TextBody.ShouldContain("Per pastarąsias 24 val.");
        foreach (var body in new[] { email.TextBody, System.Net.WebUtility.HtmlDecode(email.HtmlBody)! })
        {
            body.ShouldContain("iš jų patvirtintų asmenų: 1 240");
            body.ShouldNotContain("senesnės nei 30 d.");
            body.ShouldNotContain("senesnes nei 30 dienų");
        }
    }

    [Theory]
    [InlineData(0, 0, "Argumentų už dar nėra.")]
    [InlineData(1, 1, "Dažniausi argumentai už:")]
    [InlineData(2, 2, "Dažniausi argumentai už:")]
    [InlineData(3, 2, "Dažniausi argumentai už (iš 3):")]
    [InlineData(14, 2, "Dažniausi argumentai už (iš 14):")]
    [InlineData(1400, 2, "Dažniausi argumentai už (iš 1 400):")]
    public void The_heading_of_a_side_says_how_many_published_arguments_it_has_only_when_the_ones_shown_are_not_all(int published, int shown, string heading)
    {
        var plain = Bill("XVP-0412");
        var reasons = Enumerable.Range(1, shown).Select(i => new DigestReason("for", "Argumentas " + i + ".", 10 - i)).ToList();
        var bill = plain with { Item = plain.Item with { Reasons = reasons, ForReasonCount = published, AgainstReasonCount = 0 } };
        var text = Templates().Digest(Email() with { Bills = [bill] }).TextBody;

        text.ShouldContain(heading);
        if (!heading.Contains("(iš ", StringComparison.Ordinal))
        {
            text.ShouldNotContain("argumentai už (iš ");
        }
    }

    [Fact]
    public void A_snapshot_from_before_the_number_was_kept_shows_no_number()
    {
        var plain = Bill("XVP-0412");
        var bill = plain with { Item = plain.Item with { ForReasonCount = null, AgainstReasonCount = null } };
        var text = Templates().Digest(Email() with { Bills = [bill] }).TextBody;

        text.ShouldContain("Dažniausi argumentai už:");
        text.ShouldContain("Dažniausi argumentai prieš:");
        text.ShouldNotContain("(iš 1");
    }

    [Theory]
    [InlineData(null, 2, null)]
    [InlineData(0, 0, null)]
    [InlineData(1, 1, null)]
    [InlineData(2, 2, null)]
    [InlineData(3, 2, 3)]
    [InlineData(14, 2, 14)]
    public void A_sides_published_count_is_shown_only_when_the_shown_arguments_are_not_all_of_them(int? published, int shown, int? expected) =>
        DigestReasonCount.Shown(published, shown).ShouldBe(expected);

    [Fact]
    public void A_long_argument_is_shortened_like_the_page_with_a_link_to_the_whole_one_on_the_public_copy()
    {
        var run = Guid.Parse("0193a1b2-0000-7000-8000-0000000000aa");
        var longText = string.Concat(Enumerable.Repeat("Pajamų mokestis turi būti teisingas visiems dirbantiems. ", 30)).Trim();
        var plain = Bill("XVP-0412");
        var bill = plain with
        {
            Item = plain.Item with { Reasons = [new DigestReason("for", "Trumpas argumentas.", 12), new DigestReason("for", longText, 1310)] },
        };
        var model = Email() with { Bills = [bill], RunId = run };
        var text = Templates().Digest(model).TextBody;

        var shown = TextExcerpt.Of(longText, TextExcerpt.ArgumentShown, TextExcerpt.ArgumentMargin).Shown;
        text.ShouldContain("· " + shown + "… (1 310)");
        text.ShouldNotContain(longText, Case.Sensitive, "the email carries the beginning only");
        var anchor = Lt2.Api.Contracts.Digests.DigestRoutes.ReasonAnchor(run, "XVP-0412", "for", 2);
        text.ShouldContain("Visas argumentas: https://lt2.test/suvestines/2026-11-16#" + anchor);
        text.ShouldContain("· Trumpas argumentas. (12)");
        text.Split('\n').Count(l => l.Contains("Visas argumentas", StringComparison.Ordinal)).ShouldBe(1, "only a cut argument gets the link");

        // The text part is the same paragraphs.
        string.Join("\n\n", Templates().Text(model).Paragraphs).ShouldContain("Visas argumentas: https://lt2.test/suvestines/2026-11-16#" + anchor);
    }

    [Fact]
    public void An_office_members_copy_says_whose_it_is_carries_its_own_one_click_stop_and_never_the_mps_link()
    {
        var model = Email("extra") with
        {
            To = "biuras@pavyzdys.test",
            Recipient = "office",
            UnsubscribePath = MpMailPaths.OneClick(Token),
            Delivery = new DeliveryRef(Guid.NewGuid(), "laima-uosyte", "office", Guid.NewGuid()),
        };
        var email = Templates().Digest(model);
        email.Subject.ShouldBe("Lietuva 2.0 suvestinės kopija, 2026-11-16");
        email.TextBody.ShouldContain("Tai Seimo nario suvestinės kopija, siunčiama jums kaip jo biuro nariui. Seimo narys: Laima Uosytė.");
        email.TextBody.ShouldContain("pasirenkate savo paskyroje: https://lt2.test/paskyra#mp-link");
        email.TextBody.ShouldContain("Nebegauti kopijų: https://lt2.test/suvestines/kopijos/" + Token);
        email.TextBody.ShouldNotContain("/suvestines/nustatymai/", Case.Sensitive, "never the MP's own link");
        email.Headers!["List-Unsubscribe"].ShouldBe("<https://lt2.test/api/v1/mp-mail/" + Token + "/stop>");
        email.Headers["List-Unsubscribe-Post"].ShouldBe("List-Unsubscribe=One-Click", "design 8.19.3: the member's one-click stop");
    }

    [Fact]
    public void The_email_links_an_argument_at_the_same_place_the_public_copy_gives_it()
    {
        var run = Guid.NewGuid();
        MpMailPaths.ReasonOnPublicCopy(Monday, run, "XIVP-1234(2)", "against", 1)
            .ShouldBe(MpMailPaths.PublicCopy(Monday) + "#" + Lt2.Api.Contracts.Digests.DigestRoutes.ReasonAnchor(run, "XIVP-1234(2)", "against", 1));
    }

    [Fact]
    public void The_bills_of_the_mps_committee_come_first_under_their_heading_with_the_committees_day()
    {
        var committee = new DigestItemCommittee("biudzeto-ir-finansu-komitetas", "Biudžeto ir finansų komitetas", Monday.AddDays(2), new DateTimeOffset(2026, 11, 18, 8, 0, 0, TimeSpan.Zero), Only: true);
        var mine = Bill("XVP-0412") with { InYourCommittee = true };
        mine = mine with { Item = mine.Item with { Committee = committee } };
        var other = Bill("XVP-0413");

        var text = Templates().Digest(Email() with { Bills = [mine, other] }).TextBody;

        text.ShouldContain("Jūsų komitete");
        text.ShouldContain("Komitete planuojama lapkričio 18 d. 10:00");
        text.IndexOf("Jūsų komitete", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("XVP-0412", StringComparison.Ordinal));
        text.IndexOf("Kiti projektai", StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("XVP-0412", StringComparison.Ordinal));
        text.IndexOf("Kiti projektai", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("XVP-0413", StringComparison.Ordinal));
        Templates().Digest(Email()).TextBody.ShouldNotContain("Jūsų komitete", customMessage: "no committee bill: no headings");
    }

    [Fact]
    public void Without_a_response_the_mp_gets_the_link_to_answer_once_for_everyone()
    {
        var text = Templates().Digest(Email()).TextBody;

        text.ShouldContain("Atsakyti vieną kartą visiems: https://lt2.test/seimas/XVP-0412");
        text.ShouldNotContain("Jūsų atsakymas");
    }

    [Fact]
    public void With_a_published_response_the_mp_reads_it_with_its_date()
    {
        var response = new MpStance(99000006, "XVP-0412", "against", new DateTimeOffset(2026, 11, 14, 10, 0, 0, TimeSpan.Zero));
        var text = Templates().Digest(Email(response: response)).TextBody;

        text.ShouldContain("Jūsų atsakymas: balsuosiu prieš (2026-11-14). Keisti arba papildyti: https://lt2.test/seimas/XVP-0412");
        text.ShouldNotContain("Atsakyti vieną kartą visiems");
    }

    [Fact]
    public void Every_summary_ends_with_what_the_numbers_are_the_public_copy_the_preferences_and_the_take_over()
    {
        var text = Templates().Digest(Email()).TextBody;

        text.ShouldContain("Tai nėra reprezentatyvi apklausa");
        text.ShouldContain("Peržiūrėti viešą suvestinę: https://lt2.test/suvestines/2026-11-16");
        text.ShouldContain("Keisti suvestinių siuntimo dažnį arba jų atsisakyti: https://lt2.test/suvestines/nustatymai/" + Token);
        text.ShouldContain("galėsite perimti savo Seimo nario profilį ir vienu atsakymu kreiptis į visus dalyvius: https://lt2.test/prisijungti");
        text.IndexOf("Tai nėra reprezentatyvi apklausa", StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("XVP-0412", StringComparison.Ordinal));
    }

    [Fact]
    public void The_one_click_stop_is_in_the_headers_of_rfc_8058()
    {
        var email = Templates().Digest(Email());

        email.Headers.ShouldNotBeNull();
        email.Headers[MpMailTemplates.ListUnsubscribe].ShouldBe("<https://lt2.test/api/v1/mp-mail/" + Token + "/stop>");
        email.Headers[MpMailTemplates.ListUnsubscribePost].ShouldBe("List-Unsubscribe=One-Click");
    }

    [Fact]
    public void The_html_part_has_plain_links_to_the_sites_own_pages_and_no_tracking()
    {
        var html = Templates().Digest(Email()).HtmlBody!;

        html.ShouldContain("<a href=\"https://lt2.test/suvestines/nustatymai/" + Token + "\" style=\"color:#475569;text-decoration:underline\">Keisti suvestinių siuntimo dažnį arba jų atsisakyti</a>", Case.Sensitive, "the label is the link, the address is not printed");
        html.ShouldNotContain("<img", Case.Insensitive, "no tracking pixel");
        System.Text.RegularExpressions.Regex.Matches(html, "href=\"([^\"]+)\"").Select(m => m.Groups[1].Value)
            .ShouldAllBe(href => href.StartsWith("https://lt2.test/", StringComparison.Ordinal), "links are the site's own addresses, never rewritten");
    }

    [Fact]
    public void A_copy_says_whose_summary_it_is_has_its_own_stop_link_and_never_the_mps_preferences_link()
    {
        var email = Templates().Digest(Email("extra"));

        email.Subject.ShouldBe("Lietuva 2.0 suvestinės kopija, 2026-11-16");
        email.TextBody.ShouldContain("Seimo narys: Laima Uosytė.", Case.Sensitive, "the name in the nominative after a colon");
        email.TextBody.ShouldContain("Nebegauti kopijų: https://lt2.test/suvestines/kopijos/" + Token);
        email.TextBody.ShouldNotContain("/suvestines/nustatymai/");
        email.TextBody.ShouldNotContain("perimti savo Seimo nario profilį");
        email.Headers.ShouldNotBeNull();
        email.Headers[MpMailTemplates.ListUnsubscribe].ShouldBe("<https://lt2.test/suvestines/kopijos/" + Token + ">");
        email.Headers.ContainsKey(MpMailTemplates.ListUnsubscribePost).ShouldBeFalse("the one-click form is the MP's alone");
    }

    [Fact]
    public void The_introduction_letter_is_the_persons_text_and_signature_followed_by_what_every_mp_email_carries()
    {
        var email = Templates().Introduction(new MpIntroductionEmail(
            Official, 1, "Lietuva 2.0 – kas tai ir ko tikėtis", "Gerbiama Seimo nare,\n\npirma pastraipa.\n\nAntra pastraipa.", "Rūta Mockutė", "VšĮ LT2.0 vadovė",
            MpMailPaths.Preferences(Token), MpMailPaths.OneClick(Token), Test: false, null));

        email.Subject.ShouldBe("Lietuva 2.0 – kas tai ir ko tikėtis");
        email.TextBody.ShouldStartWith("Gerbiama Seimo nare,\n\npirma pastraipa.\n\nAntra pastraipa.\n\nRūta Mockutė\nVšĮ LT2.0 vadovė\n\nKeisti suvestinių siuntimo dažnį");
        email.TextBody.ShouldContain("perimti savo Seimo nario profilį");
        email.Headers![MpMailTemplates.ListUnsubscribePost].ShouldBe("List-Unsubscribe=One-Click");
    }

    [Fact]
    public void The_letters_lists_are_lists_in_the_html_part_and_stay_as_typed_in_the_plain_part()
    {
        // Design 8.2, "A text's layout" (owner, 2026-11-17).
        const string Letter = "Ką rasite:\n- projektų puslapius\n- argumentus <b>abiem</b> pusėms\nKaip tai veikia:\n1. Žmonės renkasi pusę.\n2. Suvestinę gaunate jūs.";
        var email = Templates().Introduction(new MpIntroductionEmail(
            Official, 1, "Tema", Letter, "Rūta Mockutė", "VšĮ LT2.0 vadovė", MpMailPaths.Preferences(Token), MpMailPaths.OneClick(Token), Test: false, null));

        email.TextBody.ShouldStartWith(Letter + "\n\nRūta Mockutė");
        email.HtmlBody!.ShouldContain("<p style=\"margin:0 0 24px\">Ką rasite:</p><ul style=\"margin:0 0 24px;padding-left:24px\"><li style=\"margin:0 0 8px\">projektų puslapius</li><li style=\"margin:0 0 8px\">argumentus &lt;b&gt;abiem&lt;/b&gt; pusėms</li></ul>"
            + "<p style=\"margin:0 0 24px\">Kaip tai veikia:</p><ol style=\"margin:0 0 24px;padding-left:24px\"><li value=\"1\" style=\"margin:0 0 8px\">Žmonės renkasi pusę.</li><li value=\"2\" style=\"margin:0 0 8px\">Suvestinę gaunate jūs.</li></ol>");
        email.HtmlBody!.ShouldNotContain("<b>abiem</b>", Case.Sensitive, "nothing typed becomes markup");
    }

    [Fact]
    public void A_test_copy_of_the_letter_says_so_and_carries_no_personal_link()
    {
        var email = Templates().Introduction(new MpIntroductionEmail(
            "administratore@pavyzdys.test", 1, "Tema", "Tekstas.", "Rūta Mockutė", "Vadovė", null, null, Test: true, null));

        email.Subject.ShouldBe("[Bandomoji kopija] Tema");
        email.TextBody.ShouldStartWith("[Bandomoji kopija");
        email.Headers.ShouldBeNull("no one-click stop on a test copy");
    }

    [Fact]
    public void The_welcome_to_an_extra_recipient_carries_its_stop_link_in_the_footer_not_in_the_letter()
    {
        var email = Templates().Notice(new MpMailNoticeEmail(Official, MpMailNotices.ExtraWelcome, "Laima Uosytė", null, MpMailPaths.StopCopies(Token), "padejeja@pavyzdys.test", null));

        email.TextBody.ShouldContain("Seimo narys patvirtino, kad šiuo adresu siųstume jo suvestinių kopijas. Seimo narys: Laima Uosytė.");
        email.TextBody.ShouldNotContain("galite atsisakyti ir dabar");
        var footer = email.TextBody[email.TextBody.IndexOf("Nebegauti kopijų: ", StringComparison.Ordinal)..];
        footer.ShouldContain(MpMailPaths.StopCopies(Token));
        footer.ShouldContain("privatumo pranešime");
        email.HtmlBody!.ShouldContain(">Nebegauti kopijų</a>");
    }

    [Theory]
    [InlineData(MpMailNotices.Changed, "suvestinių nustatymai pakeisti")]
    [InlineData(MpMailNotices.NewLink, "nauja suvestinių nustatymų nuoroda")]
    [InlineData(MpMailNotices.ExtraConfirm, "patvirtinkite papildomą gavėją")]
    [InlineData(MpMailNotices.ExtraConfirmed, "papildomas gavėjas patvirtintas")]
    [InlineData(MpMailNotices.ExtraWelcome, "gausite Seimo nario suvestinių kopijas")]
    [InlineData(MpMailNotices.ExtraRemoved, "papildomas gavėjas pašalintas")]
    public void Every_change_of_the_mps_choices_is_confirmed_by_email_with_the_mps_name_in_the_nominative(string notice, string subject)
    {
        var email = Templates().Notice(new MpMailNoticeEmail(Official, notice, "Laima Uosytė", "weekly", MpMailPaths.Preferences(Token), "padejeja@pavyzdys.test", 24));

        email.Subject.ShouldBe("Lietuva 2.0: " + subject);
        email.TextBody.ShouldContain("Seimo narys: Laima Uosytė.");
        email.Stream.ShouldBe("mp");
    }

    [Fact]
    public void The_stop_is_confirmed_too_and_says_nothing_more_will_come()
    {
        var text = Templates().Notice(new MpMailNoticeEmail(Official, MpMailNotices.Changed, "Laima Uosytė", "stopped", MpMailPaths.Preferences(Token), null)).TextBody;

        text.ShouldContain("Dabar: Nesiųsti.");
        text.ShouldContain("Daugiau suvestinių nesiųsime");
        text.ShouldContain("Atsiųsti naują nuorodą");
    }

    /// <summary>Design 8.33.5 (owner, 2026-12-23): the most supported proposals under a bill, and beside each side's number the one it supports most.</summary>
    [Fact]
    public void The_summary_names_the_supported_proposals_and_beside_each_sides_number_the_one_it_supports_most()
    {
        var family = new SideProposal(Guid.NewGuid(), "Mažesnis tarifas parduodant šeimos verslą", true, 310);
        var later = new SideProposal(Guid.NewGuid(), "Pataisa įsigaliotų metais vėliau", false, 640);
        var bill = Bill("XVP-0412");
        var withProposals = Email() with
        {
            Bills = [bill with
            {
                Item = bill.Item with
                {
                    Proposals = new DigestProposals(
                        [
                            new DigestProposal(family.Id, family.Title, true, ["Ona Jonaitienė", "Marius Ąžuolaitis", "Eglė Beržinytė", "Laima Uosytė"], null, 1240, 310),
                            new DigestProposal(later.Id, later.Title, false, [], "Pavyzdinė asociacija", 700, null,
                                [new DigestRefusal(new DateOnly(2026, 11, 18), "3 straipsnis, 5 straipsnis"), new DigestRefusal(new DateOnly(2026, 11, 20), null)]),
                        ],
                        3, later, family),
                },
            }],
        };

        var text = Templates().Digest(withProposals).TextBody;
        text.ShouldContain("Prašo balsuoti už: 6 800 (iš jų 6 150 – paskyros senesnės nei 30 d.)\n  iš jų 640 palaiko pasiūlymą „Pataisa įsigaliotų metais vėliau“");
        text.ShouldContain("Prašo balsuoti prieš: 4 280 (iš jų 3 900 – paskyros senesnės nei 30 d.)\n  iš jų 310 palaiko pasiūlymą „Mažesnis tarifas parduodant šeimos verslą“");
        text.ShouldContain("Labiausiai palaikomi pasiūlymai, kaip keisti projektą (svarstomų iš viso: 3):");
        text.ShouldContain("· Mažesnis tarifas parduodant šeimos verslą: 1 240 palaiko, iš jų 310 prašo balsuoti prieš projektą. Siūlo: Ona Jonaitienė, Marius Ąžuolaitis, Eglė Beržinytė ir dar 1.");
        text.ShouldContain("· Pataisa įsigaliotų metais vėliau: 700 palaiko. Siūlo: Pavyzdinė asociacija."
            + " Svarstydamas projektą Seimas nepritarė (2026-11-18): 3 straipsnis, 5 straipsnis. Svarstydamas projektą Seimas nepritarė (2026-11-20).");
        text.ShouldContain("Pasiūlymų pavadinimus sukūrė DI");
        text.ShouldContain("https://lt2.test/seimas/XVP-0412?pasiulymai=5#proposals-list");
        Templates().Digest(Email()).TextBody.ShouldNotContain("pasiūlym", Case.Insensitive, "a bill without them says nothing");

        // Owner, 2026-12-23: before a committee's sitting the list stands under the numbers, before the arguments; once.
        const string List = "Labiausiai palaikomi pasiūlymai";
        text.IndexOf(List, StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("argumentai prieš", StringComparison.Ordinal));
        var committee = Templates().Digest(withProposals with { Kind = "before-committee" });
        foreach (var part in new[] { committee.TextBody, committee.HtmlBody! })
        {
            part.Split(List).Length.ShouldBe(2);
            part.IndexOf(List, StringComparison.Ordinal).ShouldBeLessThan(part.IndexOf("argumentai už", StringComparison.Ordinal));
        }
    }
}
