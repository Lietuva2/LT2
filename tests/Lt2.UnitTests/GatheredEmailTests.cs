using System.Text.Json;
using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.24: the gathered email. A part per kind in the switches' order, each line with its day and its link, the link to
/// the switches and the choice at the end, the footer; nothing about the person's side, a bill's counts or other people.
/// </summary>
public sealed class GatheredEmailTests
{
    private const string Bill = "XVP-0412";
    private const string Title = "Gyventojų pajamų mokesčio įstatymo pataisa";
    private const string To = "ruta@pavyzdys.test";

    private static readonly IStringLocalizer<EmailTemplates> L =
        new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance));

    private static GatheredTemplates Templates()
    {
        var site = Options.Create(new SiteOptions { Address = "https://lietuva2.test" });
        var follow = new FollowTemplates(L, site);
        INoticePart[] parts =
        [
            new NoticePart<FollowResponsesEmail>(MessageKinds.FollowResponsesEmail, 40, follow.Responses, follow.ResponsesPart),
            new NoticePart<FollowPlannedEmail>(MessageKinds.FollowPlannedEmail, 10, follow.Planned, follow.PlannedPart),
            new NoticePart<FollowStatementEmail>(MessageKinds.FollowStatementEmail, 30, follow.Statement, follow.StatementPart),
            new NoticePart<FollowVotedEmail>(MessageKinds.FollowVotedEmail, 20, follow.Voted, follow.VotedPart),
            new NoticePart<CommentNoticeEmail>(MessageKinds.CommentNoticeEmail, 60, follow.Comments, follow.CommentsPart),
            new NoticePart<ProposalNewsEmail>(MessageKinds.ProposalNewsEmail, 70, follow.Proposal, follow.ProposalsPart),
            new NoticePart<FollowProposalsEmail>(MessageKinds.FollowProposalsEmail, 28, follow.NewProposals, follow.NewProposalsPart),
            new NoticePart<FollowTagBillEmail>(MessageKinds.FollowTagBillEmail, 29, follow.TagBill, follow.TagBillsPart),
            new NoticePart<FollowMemberEmail>(MessageKinds.FollowMemberEmail, 50, follow.Member, follow.MemberPart),
        ];
        return new GatheredTemplates(L, site, parts);
    }

    private static GatheredNotice Item<T>(string kind, T payload) => new(kind, JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web));

    private static GatheredNoticesEmail Everything(string rhythm) => new(To, rhythm,
    [
        Item(MessageKinds.FollowResponsesEmail, new FollowResponsesEmail(To, Bill, Title, new DateOnly(2026, 11, 15),
            [new FollowedResponse("Jonas Petraitis", "Reformų partija", "against")], "/seimas/XVP-0412#responses", "/paskyra/pranesimai#email-frequency")),
        Item(MessageKinds.FollowStatementEmail, new FollowStatementEmail(To, "Pavyzdžių asociacija", "domain", "pavyzdys.test", Bill, Title, "for",
            "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency", new DateOnly(2026, 11, 14))),
        Item(MessageKinds.FollowVotedEmail, new FollowVotedEmail(To, Bill, Title, "consideration", new DateOnly(2026, 11, 13), false, 74, 44, 10, null,
            "/seimas/balsavimai/99100006", [new FollowedMpChoice("Ona Jonaitienė", "for")], "/paskyra/pranesimai#email-frequency")),
        Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, Bill, Title, "adoption", new DateOnly(2026, 11, 19), "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency")),
    ], "/paskyra/pranesimai#email-frequency");

    [Fact]
    public void Each_kind_has_its_part_in_the_switches_order_whatever_order_things_were_found_in()
    {
        var text = Templates().Render(Everything("immediate")).TextBody;
        var planned = text.IndexOf("Įtraukta į Seimo darbotvarkę:", StringComparison.Ordinal);
        var voted = text.IndexOf("Seimas balsavo:", StringComparison.Ordinal);
        var statements = text.IndexOf("Organizacijų pozicijos:", StringComparison.Ordinal);
        var answers = text.IndexOf("Seimo narių atsakymai:", StringComparison.Ordinal);
        planned.ShouldBeGreaterThan(0);
        voted.ShouldBeGreaterThan(planned);
        statements.ShouldBeGreaterThan(voted);
        answers.ShouldBeGreaterThan(statements);
    }

    [Fact]
    public void Every_line_says_its_day_and_links_to_its_page_with_the_full_address()
    {
        var text = Templates().Render(Everything("weekly")).TextBody;
        text.ShouldContain("Planuojama 2026-11-19, etapas: priėmimas.\n  Projektas: https://lietuva2.test/seimas/XVP-0412");
        text.ShouldContain("– 2026-11-13 XVP-0412 · " + Title + " (svarstymas). Rezultatas: už 74, prieš 44, susilaikė 10.\n  Balsavimo rezultatai: https://lietuva2.test/seimas/balsavimai/99100006");
        text.ShouldContain("Ona Jonaitienė: už");
        text.ShouldContain("– 2026-11-14 „Pavyzdžių asociacija“ (patvirtinta per el. pašto adresą @pavyzdys.test)");
        text.ShouldContain("– 2026-11-15 XVP-0412 · " + Title + ": https://lietuva2.test/seimas/XVP-0412#responses");
        text.ShouldContain("Jonas Petraitis (Reformų partija): balsuos prieš");
    }

    /// <summary>Design 8.24: the planned part says what happened on the agenda, bills put on it first and moved ones after.</summary>
    [Fact]
    public void The_planned_part_says_which_bills_were_put_on_the_agenda_and_which_moved_from_which_date()
    {
        var email = new GatheredNoticesEmail(To, "daily",
        [
            Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, "XVP-0413", "Akcizų įstatymo pataisa", "consideration", new DateOnly(2026, 12, 3), "/seimas/XVP-0413", "/paskyra/pranesimai#email-frequency", MovedFrom: new DateOnly(2026, 12, 1))),
            Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, Bill, Title, "adoption", new DateOnly(2026, 12, 1), "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency")),
        ], "/paskyra/pranesimai#email-frequency");
        var text = Templates().Render(email).TextBody;
        text.ShouldContain("Įtraukta į Seimo darbotvarkę:\n– XVP-0412 · " + Title + ". Planuojama 2026-12-01, etapas: priėmimas.\n  Projektas: https://lietuva2.test/seimas/XVP-0412");
        text.ShouldContain("Perkelta Seimo darbotvarkėje:\n– XVP-0413 · Akcizų įstatymo pataisa. Planuojama 2026-12-03, etapas: svarstymas (anksčiau planuota 2026-12-01).\n  Projektas: https://lietuva2.test/seimas/XVP-0413");
        text.IndexOf("Perkelta", StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("Įtraukta", StringComparison.Ordinal));
        text.ShouldContain("darbotvarkė dar gali keistis");
    }

    /// <summary>Design 8.11.9: a line that came by a tag names it; one about a followed bill stays as it is.</summary>
    [Fact]
    public void Bills_told_by_a_tag_stand_with_the_followed_ones_and_name_the_tag()
    {
        var email = new GatheredNoticesEmail(To, "weekly",
        [
            Item(MessageKinds.FollowTagBillEmail, new FollowTagBillEmail(To, "XVP-0533", "Vaiko teisių įstatymo pataisa", new DateOnly(2026, 11, 12), ["šeima"], "/seimas/XVP-0533", "/paskyra/pranesimai#email-frequency")),
            Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, Bill, Title, "adoption", new DateOnly(2026, 12, 1), "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency")),
            Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, "XVP-0533", "Vaiko teisių įstatymo pataisa", "consideration", new DateOnly(2026, 12, 3), "/seimas/XVP-0533", "/paskyra/pranesimai#email-frequency", Tags: ["šeima"])),
        ], "/paskyra/pranesimai#email-frequency");
        var text = Templates().Render(email).TextBody;
        text.ShouldContain("– XVP-0412 · " + Title + ". Planuojama 2026-12-01, etapas: priėmimas.\n  Projektas: ");
        text.ShouldContain("– XVP-0533 · Vaiko teisių įstatymo pataisa. Planuojama 2026-12-03, etapas: svarstymas.\n  Jūsų sekamos žymos: #šeima\n  Projektas: ");
        text.ShouldContain("Užregistruoti projektai:\n– XVP-0533 · Vaiko teisių įstatymo pataisa. Užregistruotas 2026-11-12.\n  Jūsų sekamos žymos: #šeima\n  Projektas: https://lietuva2.test/seimas/XVP-0533");
    }

    [Fact]
    public void A_planned_part_with_only_moved_dates_has_no_heading_for_added_ones()
    {
        var email = new GatheredNoticesEmail(To, "weekly",
        [
            Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, Bill, Title, null, new DateOnly(2026, 12, 3), "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency", MovedFrom: new DateOnly(2026, 12, 1))),
            Item(MessageKinds.FollowVotedEmail, new FollowVotedEmail(To, Bill, Title, "consideration", new DateOnly(2026, 11, 13), true, null, null, null, null, "/seimas/balsavimai/99100006", [], "/paskyra/pranesimai#email-frequency")),
        ], "/paskyra/pranesimai#email-frequency");
        var text = Templates().Render(email).TextBody;
        text.ShouldNotContain("Įtraukta į Seimo darbotvarkę:");
        text.ShouldContain("– XVP-0412 · " + Title + ". Planuojama 2026-12-03 (anksčiau planuota 2026-12-01).");
    }

    [Fact]
    public void It_ends_with_the_footer_linking_how_often_and_the_privacy_notice()
    {
        var email = Templates().Render(Everything("daily"));
        email.TextBody.ShouldEndWith(
            "Šį laišką gavote pagal savo paskyroje pasirinktus laiškų nustatymus.\n"
            + "Keisti laiškų dažnį: https://lietuva2.test/paskyra/pranesimai#email-frequency\n"
            + "Kaip tvarkome duomenis, rašoma privatumo pranešime: https://lietuva2.test/privatumas\n");
        email.HtmlBody!.ShouldContain("<a href=\"https://lietuva2.test/paskyra/pranesimai#email-frequency\" style=\"color:#64748b;text-decoration:underline\">Keisti laiškų dažnį</a>");
        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive, "no tracking");
    }

    [Theory]
    [InlineData("immediate", "Lietuva 2.0: naujienos apie tai, ką sekate")]
    [InlineData("daily", "Lietuva 2.0: dienos naujienos apie tai, ką sekate")]
    [InlineData("weekly", "Lietuva 2.0: savaitės naujienos apie tai, ką sekate")]
    public void The_subject_says_which_email_it_is(string rhythm, string subject) =>
        Templates().Render(Everything(rhythm)).Subject.ShouldBe(subject);

    [Fact]
    public void A_gathered_email_says_nothing_about_the_persons_side_a_bills_counts_or_other_people()
    {
        var text = Templates().Render(Everything("weekly")).TextBody;
        foreach (var word in new[] { "jūsų pozicija", "dalyvi", "Man svarbu", "argument", "naudotoj" })
        {
            text.ShouldNotContain(word, Case.Insensitive);
        }
    }

    [Fact]
    public void A_kind_without_a_part_is_refused_rather_than_left_out_silently() =>
        Should.Throw<InvalidOperationException>(() => Templates().Render(new GatheredNoticesEmail(To, "immediate",
            [Item("email.unknown", new { to = To }), Item(MessageKinds.FollowPlannedEmail, new FollowPlannedEmail(To, Bill, Title, null, new DateOnly(2026, 11, 19), "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency"))],
            "/paskyra/pranesimai#email-frequency")));

    /// <summary>
    /// The kinds that joined from the profiles and the comments (design 8.25.5, 8.23.9): their parts come after the four follow
    /// parts, a line per argument with the bill and the link; never an argument's or a comment's text, a writer, a count or
    /// "Sutinku". Comments of two runs for the same person come in one part.
    /// </summary>
    [Fact]
    public void A_followed_members_argument_and_comments_under_ones_own_have_their_own_parts_last_with_only_names_bills_and_links()
    {
        var everything = Everything("daily");
        var email = everything with
        {
            Notices =
            [
                Item(MessageKinds.CommentNoticeEmail, new CommentNoticeEmail(To, [new CommentedArgumentLine(Bill, Title, "/seimas/XVP-0412#reason-a")], "/paskyra/pranesimai#email-frequency")),
                .. everything.Notices,
                Item(MessageKinds.FollowMemberEmail, new FollowMemberEmail(To, "Rūta Mockutė", Bill, Title, "/seimas/XVP-0412#reason-b", "/nariai/abcd1234", "/paskyra/pranesimai#email-frequency")),
                Item(MessageKinds.CommentNoticeEmail, new CommentNoticeEmail(To, [new CommentedArgumentLine("XVP-0533", "Kita pataisa", "/seimas/XVP-0533#reason-c")], "/paskyra/pranesimai#email-frequency")),
            ],
        };
        var text = Templates().Render(email).TextBody;
        var answers = text.IndexOf("Seimo narių atsakymai:", StringComparison.Ordinal);
        var members = text.IndexOf("Ką paskelbė sekami dalyviai:", StringComparison.Ordinal);
        var comments = text.IndexOf("Nauji komentarai po jūsų argumentais:", StringComparison.Ordinal);
        members.ShouldBeGreaterThan(answers);
        comments.ShouldBeGreaterThan(members);
        text.IndexOf("Nauji komentarai", comments + 1, StringComparison.Ordinal).ShouldBe(-1, "one part for the comments");
        text.ShouldContain("– argumentas dėl XVP-0412 · " + Title + ". Paskelbė: Rūta Mockutė.\n  Projektas: https://lietuva2.test/seimas/XVP-0412#reason-b");
        text.ShouldContain("– XVP-0412 · " + Title + ": https://lietuva2.test/seimas/XVP-0412#reason-a");
        text.ShouldContain("– XVP-0533 · Kita pataisa: https://lietuva2.test/seimas/XVP-0533#reason-c");
        text.ShouldNotContain("Sutinku", Case.Insensitive);
    }

    /// <summary>Design 8.33.8: what became of proposals comes last, each with its bill, a line for each thing known and its link.</summary>
    [Fact]
    public void What_became_of_proposals_has_its_part_last_and_never_says_that_the_person_supports_them()
    {
        ProposalNewsEmail News(string title, bool byAi, params ProposalNewsLine[] lines) =>
            new(To, Bill, Title, title, byAi, lines, false, "/seimas/XVP-0412?pasiulymai=5#proposals-list", "/paskyra/pranesimai#email-frequency");
        var everything = Everything("daily");
        var text = Templates().Render(everything with
        {
            Notices =
            [
                Item(MessageKinds.ProposalNewsEmail, News("Mažesnis tarifas parduodant šeimos verslą", true, new ProposalNewsLine("opinion", Opinions: [new ProposalOpinionPart("rejected", null)]))),
                Item(MessageKinds.ProposalNewsEmail, News("Įsigaliotų vėliau", false, new ProposalNewsLine("withdrawn"))),
                .. everything.Notices,
            ],
        }).TextBody;
        text.IndexOf("Pasiūlymai, kaip keisti projektus:", StringComparison.Ordinal).ShouldBeGreaterThan(text.IndexOf("Seimo narių atsakymai:", StringComparison.Ordinal));
        text.ShouldContain("– „Mažesnis tarifas parduodant šeimos verslą“ (XVP-0412 · " + Title + ")\n  Pagrindinio komiteto nuomonė: nepritarti. Sprendimą priims Seimas.\n  Pasiūlymas: https://lietuva2.test/seimas/XVP-0412?pasiulymai=5#proposals-list");
        text.ShouldContain("– „Įsigaliotų vėliau“ (XVP-0412 · " + Title + ")\n  Pasiūlymas atsiimtas.");
        text.ShouldContain("sukūrė DI");
        text.ShouldNotContain("palaik", Case.Insensitive);
    }

    /// <summary>Design 8.33.9: a line a bill with how many proposals are new, in their Lithuanian form, and the day of the latest.</summary>
    [Fact]
    public void New_proposals_have_a_line_a_bill_between_the_votes_and_the_statements()
    {
        GatheredNotice New(string number, int count) => Item(MessageKinds.FollowProposalsEmail, new FollowProposalsEmail(
            To, number, Title, count, new DateOnly(2026, 11, 16), $"/seimas/{number}?pasiulymai=5#proposals-list", "/paskyra/pranesimai#email-frequency"));
        var everything = Everything("daily");
        var text = Templates().Render(everything with { Notices = [New(Bill, 3), New("XVP-0533", 1), New("XVP-0534", 11), .. everything.Notices] }).TextBody;
        text.ShouldContain("Nauji pasiūlymai, kaip keisti projektus:\n– XVP-0412 · " + Title
            + ": 3 nauji pasiūlymai, paskutinis užregistruotas 2026-11-16.\n  Pasiūlymai: https://lietuva2.test/seimas/XVP-0412?pasiulymai=5#proposals-list");
        text.ShouldContain(": 1 naujas pasiūlymas, užregistruotas 2026-11-16.");
        text.ShouldContain(": 11 naujų pasiūlymų, paskutinis");
        var part = text.IndexOf("Nauji pasiūlymai", StringComparison.Ordinal);
        part.ShouldBeGreaterThan(text.IndexOf("Seimas balsavo:", StringComparison.Ordinal));
        part.ShouldBeLessThan(text.IndexOf("Organizacijų pozicijos:", StringComparison.Ordinal));
    }

    /// <summary>Design 8.24.2: the new arguments' counts come last; with one thing alone the email keeps that thing's own subject.</summary>
    [Fact]
    public void New_arguments_are_counted_last_and_an_email_with_one_thing_keeps_its_own_subject()
    {
        var arguments = new NewArguments([new NewArgumentsLine(Bill, Title, 5, "/seimas/XVP-0412"), new NewArgumentsLine("XVP-0533", "Kita pataisa", 21, "/seimas/XVP-0533")], More: false);
        var everything = Everything("daily") with { Arguments = arguments };
        var all = Templates().Render(everything);
        all.Subject.ShouldBe("Lietuva 2.0: dienos naujienos apie tai, ką sekate");
        all.TextBody.ShouldContain("Nauji argumentai dėl jūsų sekamų projektų:\n– XVP-0412 · " + Title + ": 5 nauji argumentai.\n  Projektas: https://lietuva2.test/seimas/XVP-0412\n– XVP-0533 · Kita pataisa: 21 naujas argumentas.");
        all.TextBody.IndexOf("Nauji argumentai", StringComparison.Ordinal).ShouldBeGreaterThan(all.TextBody.IndexOf("Seimo narių atsakymai:", StringComparison.Ordinal));
        all.TextBody.ShouldNotContain("kitų jūsų sekamų projektų");

        var voted = everything.Notices.Single(n => n.Kind == MessageKinds.FollowVotedEmail);
        var one = Templates().Render(everything with { Rhythm = "immediate", Notices = [voted], Arguments = arguments with { More = true } });
        one.Subject.ShouldBe("Lietuva 2.0: Seimas balsavo dėl XVP-0412");
        one.TextBody.ShouldContain("Rezultatas: už 74, prieš 44, susilaikė 10.");
        one.TextBody.ShouldContain("Naujų argumentų yra ir dėl kitų jūsų sekamų projektų: https://lietuva2.test/veikla/sekimas");
    }
}
