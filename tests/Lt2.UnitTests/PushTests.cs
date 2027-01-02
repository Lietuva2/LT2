using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lt2.Notifications.Push;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.34: phone notifications. Where one may go and when, what a push service's answer means, the encryption against the
/// standard's own example (RFC 8291, appendix A), the site's signature (RFC 8292), and the words.
/// </summary>
public sealed class PushTests
{
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/abc:def";

    private static readonly string PrivateKey = Convert.ToBase64String(Base64Url.DecodeFromChars("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"));

    private static PushKeys Keys(string? key, string? site = "https://lt2.test") =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Push:PrivateKey"] = key, ["Site:Address"] = site }).Build());

    private static PushNotes Notes() =>
        new(new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)));

    private static OutboxMessage Message<T>(string kind, T payload) => new(kind, JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web));

    private static FollowPlannedEmail Planned(DateOnly? before = null, string title = "Gyventojų pajamų mokesčio įstatymo pataisa") =>
        new("", "XVP-0412", title, "adoption", new DateOnly(2026, 11, 19), "/seimas/XVP-0412", "/paskyra", MovedFrom: before);

    [Theory]
    [InlineData("https://web.push.apple.com/QGuQ", "apple")]
    [InlineData(Endpoint, "google")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAA", "mozilla")]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=x", null)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", null)]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc", null)]
    [InlineData("https://someone@fcm.googleapis.com/fcm/send/abc", null)]
    [InlineData("https://fcm.googleapis.com.pavyzdys.test/fcm", null)]
    [InlineData("https://postgres/", null)]
    [InlineData("fcm.googleapis.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_notification_goes_only_to_a_push_service_on_the_list(string? endpoint, string? service) =>
        PushRules.ServiceOf(endpoint).ShouldBe(service);

    [Fact]
    public void An_address_longer_than_a_push_service_gives_is_refused() =>
        PushRules.ServiceOf("https://fcm.googleapis.com/" + new string('a', PushRules.MaxEndpointLength)).ShouldBeNull();

    [Fact]
    public void A_device_is_the_hash_of_its_address() =>
        PushRules.DeviceId("abc").ShouldBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");

    /// <summary>Vilnius is UTC+2 in winter and UTC+3 in summer.</summary>
    [Theory]
    [InlineData("2026-12-01T05:59:00Z", false)]
    [InlineData("2026-12-01T06:00:00Z", true)]
    [InlineData("2026-12-01T19:59:00Z", true)]
    [InlineData("2026-12-01T20:00:00Z", false)]
    [InlineData("2026-07-01T05:00:00Z", true)]
    [InlineData("2026-07-01T19:00:00Z", false)]
    public void Notifications_go_from_eight_to_ten_in_the_evening_Vilnius_time(string at, bool sent) =>
        PushRules.InHours(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(sent);

    /// <summary>News waits for eight in the morning when its try falls at night, whenever it was written; Vilnius is UTC+2 in winter, UTC+3 in summer.</summary>
    [Theory]
    [InlineData(false, "2026-12-01T19:55:00Z", "2026-12-01T19:55:00Z")]
    [InlineData(false, "2026-12-01T20:00:00Z", "2026-12-02T06:00:00Z")]
    [InlineData(false, "2026-12-02T03:00:00Z", "2026-12-02T06:00:00Z")]
    [InlineData(false, "2026-03-28T21:00:00Z", "2026-03-29T05:00:00Z")] // the clocks go forward that night
    [InlineData(true, "2026-12-01T21:01:00Z", "2026-12-01T21:01:00Z")] // a device's first one: the answer to a person's press
    public void News_that_would_go_at_night_waits_for_the_morning_and_a_welcome_does_not(bool welcome, string tried, string goes)
    {
        static DateTimeOffset At(string at) => DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
        PushRules.MayGoAt(welcome, At(tried)).ShouldBe(At(goes));
    }

    [Fact]
    public void A_device_is_told_only_what_was_first_seen_after_it_was_added()
    {
        var added = new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);
        PushRules.Tells(added, added.AddMinutes(-1)).ShouldBeFalse();
        PushRules.Tells(added, added.AddMinutes(1)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(201, "Sent")]
    [InlineData(404, "DeviceGone")]
    [InlineData(410, "DeviceGone")]
    [InlineData(429, "Retry")]
    [InlineData(503, "Retry")]
    [InlineData(400, "Refused")]
    [InlineData(403, "Refused")]
    [InlineData(413, "Refused")]
    [InlineData(307, "Refused")]
    public void A_push_services_answer_says_what_to_do_next(int status, string outcome) =>
        PushRules.OutcomeOf(status).ToString().ShouldBe(outcome);

    [Fact]
    public void Tries_come_further_and_further_apart() =>
        Enumerable.Range(1, 5).Select(n => PushRules.RetryAfter(n).TotalMinutes).ShouldBe([1, 5, 30, 120, 120]);

    [Fact]
    public void A_message_is_encrypted_as_in_the_standards_own_example()
    {
        using var mine = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Convert.FromBase64String(PrivateKey) });
        var body = WebPush.Encrypt(
            "When I grow up, I want to be a watermelon"u8.ToArray(),
            Base64Url.DecodeFromChars("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            Base64Url.DecodeFromChars("BTBZMqHH6r4Tts7J_aSIgg"),
            mine,
            Base64Url.DecodeFromChars("DGv6ra1nlYgDCS1FRnbzlw"));
        Base64Url.EncodeToString(body).ShouldBe(
            "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_"
            + "yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN");
    }

    [Fact]
    public void Two_messages_of_one_text_share_nothing_and_the_longest_text_makes_a_body_of_4096_bytes()
    {
        var phone = new TestPhone();
        var text = new byte[WebPush.MaxTextBytes];
        var one = WebPush.Encrypt(text, phone.P256dh, phone.Auth);
        one.Length.ShouldBe(4096);
        one.SequenceEqual(WebPush.Encrypt(text, phone.P256dh, phone.Auth)).ShouldBeFalse();
        Should.Throw<ArgumentOutOfRangeException>(() => WebPush.Encrypt(new byte[WebPush.MaxTextBytes + 1], phone.P256dh, phone.Auth));
    }

    [Fact]
    public void Only_a_point_on_the_curve_and_a_secret_of_sixteen_bytes_are_a_browsers_keys()
    {
        var phone = new TestPhone();
        WebPush.AreKeys(phone.P256dh, phone.Auth).ShouldBeTrue();
        WebPush.AreKeys(phone.P256dh, new byte[15]).ShouldBeFalse();
        WebPush.AreKeys(null, phone.Auth).ShouldBeFalse();
        WebPush.AreKeys(phone.P256dh[..64], phone.Auth).ShouldBeFalse();
        byte[] elsewhere = [4, .. Enumerable.Repeat((byte)1, 64)];
        WebPush.AreKeys(elsewhere, phone.Auth).ShouldBeFalse("not a point on the curve");
    }

    [Fact]
    public void Without_a_key_or_the_sites_address_nothing_is_offered_and_a_wrong_key_stops_the_host_without_naming_it()
    {
        Keys(null).PublicKey.ShouldBeNull();
        Keys("  ").PublicKey.ShouldBeNull();
        Keys(PrivateKey, site: "").PublicKey.ShouldBeNull();
        foreach (var wrong in new[] { "ne-raktas", Convert.ToBase64String(new byte[20]) })
        {
            Should.Throw<InvalidOperationException>(() => Keys(wrong)).ToString().ShouldNotContain(wrong);
        }
    }

    [Fact]
    public void The_site_signs_for_one_push_service_and_half_a_day()
    {
        var keys = Keys(PrivateKey);
        keys.PublicKey.ShouldBe("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        var now = new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);
        var header = keys.Authorization(new Uri(Endpoint), keys.Site, now);
        header.ShouldStartWith("vapid t=");
        header.ShouldEndWith(", k=" + keys.PublicKey);
        var token = header["vapid t=".Length..header.IndexOf(',', StringComparison.Ordinal)].Split('.');
        Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token[0])).ShouldBe("""{"typ":"JWT","alg":"ES256"}""");
        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(token[1]));
        claims.RootElement.GetProperty("aud").GetString().ShouldBe("https://fcm.googleapis.com");
        claims.RootElement.GetProperty("sub").GetString().ShouldBe("https://lt2.test");
        claims.RootElement.GetProperty("exp").GetInt64().ShouldBe(now.AddHours(12).ToUnixTimeSeconds());

        var point = Base64Url.DecodeFromChars(keys.PublicKey);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
        verifier.VerifyData(Encoding.ASCII.GetBytes(token[0] + "." + token[1]), Base64Url.DecodeFromChars(token[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            .ShouldBeTrue();
    }

    [Fact]
    public void A_planned_bill_says_planuojama_with_the_day_and_a_moved_one_the_day_before()
    {
        var note = Notes().Of([Message(MessageKinds.FollowPlannedEmail, Planned())]);
        note.ShouldBe(new PushNote("Planuojama 2026-11-19, priėmimas", "XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa", "/seimas/XVP-0412"));
        note = Notes().Of([Message(MessageKinds.FollowPlannedEmail, Planned(new DateOnly(2026, 11, 17)))]);
        note.Title.ShouldBe("Perkelta: planuojama 2026-11-19, priėmimas");
        note.Body.ShouldEndWith("\nAnksčiau planuota 2026-11-17.");
    }

    [Fact]
    public void A_vote_says_the_result_and_opens_the_votes_page()
    {
        FollowVotedEmail Voted(bool consensus, int? votes, string? remark) => new(
            "", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "adoption", new DateOnly(2026, 11, 19), consensus, votes, votes is null ? null : 44, votes is null ? null : 10,
            remark, "/seimas/balsavimai/99100006", [], "/paskyra");
        var note = Notes().Of([Message(MessageKinds.FollowVotedEmail, Voted(false, 74, "Rezultatai nesutampa."))]);
        note.Title.ShouldBe("Seimas balsavo: už 74, prieš 44, susilaikė 10");
        note.Body.ShouldBe("XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa\nEtapas: priėmimas.\nSeimo pastaba: Rezultatai nesutampa.");
        note.Path.ShouldBe("/seimas/balsavimai/99100006");
        Notes().Of([Message(MessageKinds.FollowVotedEmail, Voted(true, null, null))]).Title.ShouldBe("Seimas pritarė bendru sutarimu");
        Notes().Of([Message(MessageKinds.FollowVotedEmail, Voted(false, null, null))]).Title.ShouldBe("Seimas balsavo");
    }

    [Fact]
    public void A_rejected_or_withdrawn_bill_and_MPs_answers_have_their_own_words()
    {
        FollowClosedEmail Closed(string reason) => new("", "XVP-0412", "Pataisa", reason, new DateOnly(2026, 11, 19), "https://www.lrs.lt/", "/seimas/XVP-0412", "/paskyra");
        Notes().Of([Message(MessageKinds.FollowClosedEmail, Closed("rejected"))]).Title.ShouldBe("Seimas atmetė projektą");
        Notes().Of([Message(MessageKinds.FollowClosedEmail, Closed("withdrawn"))]).Title.ShouldBe("Iniciatoriai atsiėmė projektą");
        Notes().Of([Message(MessageKinds.FollowClosedEmail, Closed("adopted"))]).Title.ShouldBe("Seimas priėmė projektą");

        FollowResponsesEmail Answered(params FollowedResponse[] answers) => new("", "XVP-0412", "Pataisa", new DateOnly(2026, 11, 19), answers, "/seimas/XVP-0412#mp-responses", "/paskyra");
        var jonas = new FollowedResponse("Jonas Petraitis", "Reformų frakcija", "against");
        var one = Notes().Of([Message(MessageKinds.FollowResponsesEmail, Answered(jonas))]);
        one.Title.ShouldStartWith("Jonas Petraitis: ");
        one.Path.ShouldBe("/seimas/XVP-0412#mp-responses");
        Notes().Of([Message(MessageKinds.FollowResponsesEmail, Answered(jonas, new FollowedResponse("Ona Jonaitienė", null, "for")))]).Title.ShouldBe("Seimo narių atsakymai: 2");
    }

    [Fact]
    public void Several_things_make_one_notification_of_a_few_lines_that_opens_the_front_page_or_their_one_bill()
    {
        var ofOneBill = Enumerable.Repeat(Message(MessageKinds.FollowPlannedEmail, Planned()), 5).ToList();
        Notes().Of(ofOneBill).Path.ShouldBe("/seimas/XVP-0412");
        var notes = Notes().Of([.. ofOneBill, Message(MessageKinds.FollowPlannedEmail, Planned() with { BillNumber = "XVP-0413" })]);
        notes.Title.ShouldBe("Naujienos apie projektus: 6");
        notes.Path.ShouldBe("/");
        var lines = notes.Body.Split('\n');
        lines.Length.ShouldBe(5);
        lines[0].ShouldBe("XVP-0412: Planuojama 2026-11-19, priėmimas");
        lines[4].ShouldBe("…");
    }

    /// <summary>Owner, 2026-12-29: every kind that comes by email has words for a phone. An organisation's stance, a member's text and a comment open where they are.</summary>
    [Fact]
    public void A_committee_day_an_organisation_a_followed_member_and_a_comment_have_their_own_words()
    {
        const string bill = "XVP-0412 · Pataisa";
        var day = new DateOnly(2026, 11, 19);
        Notes().Of([Message(MessageKinds.FollowCommitteeEmail, new FollowCommitteeEmail("", "XVP-0412", "Pataisa", "biudzeto", "Biudžeto ir finansų komitetas", day, null, null, "/seimas/XVP-0412", "/paskyra"))])
            .ShouldBe(new PushNote("Komitete planuojama 2026-11-19", bill + "\nBiudžeto ir finansų komitetas", "/seimas/XVP-0412"));
        Notes().Of([Message(MessageKinds.FollowStatementEmail, new FollowStatementEmail("", "Pavyzdinė asociacija", null, null, "XVP-0412", "Pataisa", "for", "/seimas/XVP-0412", "/paskyra"))])
            .ShouldBe(new PushNote("„Pavyzdinė asociacija“: prašo balsuoti už", bill, "/seimas/XVP-0412"));
        FollowMemberEmail Wrote(string what) => new("", "Rūta Mockutė", "XVP-0412", "Pataisa", "/seimas/XVP-0412#tekstas", "/nariai/x", "/paskyra", what);
        Notes().Of([Message(MessageKinds.FollowMemberEmail, Wrote("argument"))]).ShouldBe(new PushNote("Rūta Mockutė: naujas argumentas", bill, "/seimas/XVP-0412#tekstas"));
        Notes().Of([Message(MessageKinds.FollowMemberEmail, Wrote("comment"))]).Title.ShouldBe("Rūta Mockutė: naujas komentaras");
        Notes().Of([Message(MessageKinds.CommentNoticeEmail, new CommentNoticeEmail("", [new CommentedArgumentLine("XVP-0412", "Pataisa", "/seimas/XVP-0412#komentaras")], "/paskyra"))])
            .ShouldBe(new PushNote("Nauji komentarai po jūsų argumentu", bill, "/seimas/XVP-0412#komentaras"));
    }

    /// <summary>Design 8.34.1: a locked screen says what became of a proposal to the bill, never whose support or which proposal it is.</summary>
    [Theory]
    [InlineData("opinion", null, null, "Komiteto nuomonė dėl pasiūlymo, kaip keisti projektą")]
    [InlineData("decided", "accepted", null, "Seimas pritarė pasiūlymui, kaip keisti projektą")]
    [InlineData("decided", "partly", null, "Seimas iš dalies pritarė pasiūlymui, kaip keisti projektą")]
    [InlineData("decided", "rejected", null, "Seimas nepritarė pasiūlymui, kaip keisti projektą")]
    [InlineData("decided", "rejected", "3 straipsnis", "Seimas balsavo dėl pasiūlymo, kaip keisti projektą, dalies")]
    [InlineData("withdrawn", null, null, "Pasiūlymas, kaip keisti projektą, atsiimtas")]
    [InlineData("final-vote", null, null, "Seimas balsavo dėl projekto priėmimo")]
    [InlineData("bill-rejected", null, null, "Seimas atmetė projektą")]
    [InlineData("bill-withdrawn", null, null, "Iniciatoriai atsiėmė projektą")]
    public void What_became_of_a_supported_proposal_names_neither_the_proposal_nor_the_support(string kind, string? outcome, string? part, string title)
    {
        var email = new ProposalNewsEmail("", "XVP-0412", "Pataisa", "Mažesnis tarifas", true, [new ProposalNewsLine("opinion"), new ProposalNewsLine(kind, null, outcome, part)], false, "/seimas/XVP-0412#p", "/paskyra");
        Notes().Of([Message(MessageKinds.ProposalNewsEmail, email)]).ShouldBe(new PushNote(title, "XVP-0412 · Pataisa", "/seimas/XVP-0412#p"));
    }

    [Fact]
    public void The_message_is_the_form_Safari_shows_by_itself_and_fits_even_with_the_longest_titles()
    {
        var note = Notes().Of([Message(MessageKinds.FollowPlannedEmail, Planned(new DateOnly(2026, 11, 17), string.Concat(Enumerable.Repeat("Žemės ūkio įstatymo pakeitimo ", 200))))]);
        note.Body.Length.ShouldBeLessThan(260);
        var json = note.Json("https://lt2.test", "abc");
        Encoding.UTF8.GetByteCount(json).ShouldBeLessThan(WebPush.MaxTextBytes);
        json.ShouldContain("Žemės");
        using var message = JsonDocument.Parse(json);
        message.RootElement.GetProperty("web_push").GetInt32().ShouldBe(8030);
        var shown = message.RootElement.GetProperty("notification");
        shown.GetProperty("navigate").GetString().ShouldBe("https://lt2.test/seimas/XVP-0412");
        shown.GetProperty("tag").GetString().ShouldBe("abc");
        shown.GetProperty("lang").GetString().ShouldBe("lt");
    }

    /// <summary>A browser's half of a subscription, invented for a test.</summary>
    private sealed class TestPhone
    {
        public TestPhone()
        {
            using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            P256dh = WebPush.Point(key.ExportParameters(false).Q);
        }

        public byte[] P256dh { get; }

        public byte[] Auth { get; } = RandomNumberGenerator.GetBytes(16);
    }

    /// <summary>Design 8.11.9, 8.34.1.</summary>
    [Fact]
    public void A_registered_bill_is_told_with_the_followed_tags_it_has() =>
        Notes().Of([Message(MessageKinds.FollowTagBillEmail, new FollowTagBillEmail("", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", new DateOnly(2026, 11, 17), ["šeima", "vaikai"], "/seimas/XVP-0412", "/paskyra"))])
            .ShouldBe(new PushNote("Užregistruotas projektas: #šeima, #vaikai", "XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa", "/seimas/XVP-0412"));

    /// <summary>Design 8.33.9, 8.34.1: how many proposals are new on the bill, opening them on its page.</summary>
    [Theory]
    [InlineData(1, "1 naujas pasiūlymas, kaip keisti projektą")]
    [InlineData(3, "3 nauji pasiūlymai, kaip keisti projektą")]
    [InlineData(110, "110 naujų pasiūlymų, kaip keisti projektą")]
    public void New_proposals_are_counted_and_open_the_bills_proposals(int count, string title)
    {
        var note = Notes().Of([Message(MessageKinds.FollowProposalsEmail, new FollowProposalsEmail("", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", count,
            new DateOnly(2026, 11, 17), "/seimas/XVP-0412?pasiulymai=5#proposals-list", "/paskyra"))]);
        note.ShouldBe(new PushNote(title, "XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa", "/seimas/XVP-0412?pasiulymai=5#proposals-list"));
    }
}
