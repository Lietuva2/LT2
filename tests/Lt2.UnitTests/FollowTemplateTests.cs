using Lt2.Notifications.Templates;
using Lt2.SharedKernel;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lt2.UnitTests;

/// <summary>Design 8.11.2, 8.14.14, 8.20.1: the follow emails (planned, voted, an organisation's statement, MPs' answers). No tracking, nobody named.</summary>
public sealed class FollowTemplateTests
{
    private static FollowTemplates Templates() =>
        new(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions()));

    [Fact]
    public void The_planned_email_says_planuojama_with_the_date_that_dates_move_and_links_to_the_account_page()
    {
        var email = Templates().Planned(new FollowPlannedEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "adoption", new DateOnly(2026, 11, 19), "/seimas/XVP-0412", "/paskyra#followed-items"));
        email.Subject.ShouldBe("Lietuva 2.0: projektas XVP-0412 Seimo darbotvarkėje (2026-11-19)");
        email.TextBody.ShouldContain("Planuojama 2026-11-19.");
        email.TextBody.ShouldContain("Etapas: priėmimas.");
        email.TextBody.ShouldContain("darbotvarkė dar gali keistis");
        email.TextBody.ShouldContain("/seimas/XVP-0412");
        email.TextBody.ShouldContain("/paskyra#followed-items");
        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive);
    }

    [Fact]
    public void The_committee_email_names_the_committee_the_day_with_the_sittings_start_and_links_the_committees_page()
    {
        var model = new FollowCommitteeEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "biudzeto-ir-finansu-komitetas", "Biudžeto ir finansų komitetas",
            new DateOnly(2026, 11, 18), new DateTimeOffset(2026, 11, 18, 8, 0, 0, TimeSpan.Zero), "consideration", "/seimas/XVP-0412", "/paskyra#followed-items");
        var email = Templates().Committee(model);
        email.Subject.ShouldBe("Lietuva 2.0: projektas XVP-0412 komiteto darbotvarkėje (2026-11-18)");
        email.TextBody.ShouldContain("pagrindinio komiteto posėdžio darbotvarkę. Komitetas: Biudžeto ir finansų komitetas.");
        email.TextBody.ShouldContain("Planuojama 2026-11-18 10:00.");
        email.TextBody.ShouldContain("Etapas: svarstymas.");
        email.TextBody.ShouldContain("/komitetai/biudzeto-ir-finansu-komitetas");
        Templates().CommitteePart([model with { StartsAt = null }]).ShouldContain("Planuojama 2026-11-18, etapas: svarstymas. Komitetas: Biudžeto ir finansų komitetas.");
    }

    [Fact]
    public void A_planned_email_for_a_moved_date_says_it_moved_and_the_date_before()
    {
        var email = Templates().Planned(new FollowPlannedEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "adoption", new DateOnly(2026, 11, 19), "/seimas/XVP-0412", "/paskyra#followed-items",
            MovedFrom: new DateOnly(2026, 11, 17)));
        email.TextBody.ShouldContain("XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa Seimo darbotvarkėje perkeltas į kitą dieną.");
        email.TextBody.ShouldContain("Planuojama 2026-11-19 (anksčiau planuota 2026-11-17).");
        email.TextBody.ShouldNotContain("įtrauktas");
    }

    [Fact]
    public void The_voted_email_has_the_result_the_note_and_how_the_followed_MPs_voted()
    {
        var email = Templates().Voted(new FollowVotedEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "consideration", new DateOnly(2026, 5, 19), false, 74, 44, 10,
            "Pavardinio balsavimo rezultatai nesutampa su protokolu.", "/seimas/balsavimai/99100006",
            [new FollowedMpChoice("Jonas Petraitis", "against"), new FollowedMpChoice("Ona Jonaitienė", "did-not-vote")], "/paskyra#followed-items"));
        email.TextBody.ShouldContain("Rezultatas: už 74, prieš 44, susilaikė 10.");
        email.TextBody.ShouldContain("Seimo pastaba: Pavardinio");
        email.TextBody.ShouldContain("– Jonas Petraitis: prieš");
        email.TextBody.ShouldContain("– Ona Jonaitienė: nebalsavo");
        email.TextBody.ShouldContain("/seimas/balsavimai/99100006");
        email.TextBody.ShouldNotContain("kreipim", Case.Insensitive, "nothing about the person's side or the record");
    }

    /// <summary>
    /// Design 8.1 step 6, 8.6: a followed bill that ended without a final vote: what happened and when, that
    /// taking a side has ended, the source on lrs.lt and the bill's page; never the counts, a side or the moderator.
    /// </summary>
    [Theory]
    [InlineData("rejected", "Lietuva 2.0: Seimas atmetė XVP-0618", "2026-11-17 Seimas atmetė jūsų sekamą projektą XVP-0618 · Pataisa.", "Seimas projektą atmetė.")]
    [InlineData("withdrawn", "Lietuva 2.0: XVP-0618 atsiimtas", "2026-11-17 jūsų sekamą projektą XVP-0618 · Pataisa atsiėmė jo iniciatoriai.", "Iniciatoriai projektą atsiėmė.")]
    [InlineData("adopted", "Lietuva 2.0: Seimas priėmė XVP-0618", "2026-11-17 Seimas priėmė jūsų sekamą projektą XVP-0618 · Pataisa.", "Seimas projektą priėmė.")]
    public void The_closed_email_says_what_happened_the_day_the_source_and_the_bill_and_nothing_else(string reason, string subject, string body, string line)
    {
        var templates = new FollowTemplates(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions { Address = "https://lt2.pavyzdys.test" }));
        const string Source = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/bandymas";
        var model = new FollowClosedEmail("ruta@pavyzdys.test", "XVP-0618", "Pataisa", reason, new DateOnly(2026, 11, 17), Source, "/seimas/XVP-0618", "/paskyra/pranesimai#email-frequency");
        var email = templates.Closed(model);
        email.Subject.ShouldBe(subject);
        email.TextBody.ShouldContain(body);
        email.TextBody.ShouldContain("Pateikti pozicijos dėl šio projekto nebegalite.");
        email.TextBody.ShouldContain("Šaltinis: " + Source);
        email.TextBody.ShouldContain("https://lt2.pavyzdys.test/seimas/XVP-0618");
        email.TextBody.ShouldNotContain("{", Case.Sensitive, "every placeholder is filled");
        email.TextBody.ShouldNotContain("moderator", Case.Insensitive);
        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive);

        var part = templates.ClosedPart([model]);
        part.ShouldStartWith("Seimas nebesvarsto:");
        part.ShouldContain($"– 2026-11-17 XVP-0618 · Pataisa. {line}\n  Projektas: https://lt2.pavyzdys.test/seimas/XVP-0618\n  Šaltinis: " + Source);
        part.ShouldContain("Šaltinis: " + Source);

        // Design 8.11.2: a finished bill's email shows where to stop following finished bills, a plain link (no token).
        email.TextBody.ShouldContain("Jį ir kitus baigtus projektus galite nebesekti iš karto: https://lt2.pavyzdys.test/veikla/sekimas#follows-finished");
        part.ShouldEndWith("Baigtus projektus galite nebesekti iš karto: https://lt2.pavyzdys.test/veikla/sekimas#follows-finished");
    }

    /// <summary>
    /// Design 8.11.2: the final vote (the adoption stage) finishes the bill, so its email, and a gathered part holding one, link
    /// to "Seimas baigė svarstyti" on the account screen; an earlier stage's vote does not.
    /// </summary>
    [Fact]
    public void Only_the_final_votes_email_links_to_unfollowing_finished_bills()
    {
        var templates = new FollowTemplates(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions { Address = "https://lt2.pavyzdys.test" }));
        var final = new FollowVotedEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "adoption", new DateOnly(2026, 5, 26), false, 74, 44, 10,
            null, "/seimas/balsavimai/99100906", [], "/paskyra/pranesimai#email-frequency");
        const string Link = "https://lt2.pavyzdys.test/veikla/sekimas#follows-finished";
        var email = templates.Voted(final);
        email.TextBody.ShouldContain("Seimas šio projekto nebesvarsto. Jį ir kitus baigtus projektus galite nebesekti iš karto: " + Link);
        email.HtmlBody!.ShouldContain(Link);
        templates.VotedPart([final with { Stage = "consideration" }, final]).ShouldEndWith("Baigtus projektus galite nebesekti iš karto: " + Link);

        var earlier = final with { Stage = "consideration" };
        templates.Voted(earlier).TextBody.ShouldNotContain("#follows-finished");
        templates.VotedPart([earlier]).ShouldNotContain("#follows-finished");
    }

    [Theory]
    [InlineData("domain", "lgs.pavyzdys.test", "patvirtinta per el. pašto adresą @lgs.pavyzdys.test")]
    [InlineData("moderator", null, "patvirtino moderatorius")]
    [InlineData(null, null, "nepatvirtinta")]
    public void The_statement_email_has_the_organisation_its_label_the_bill_the_stance_and_a_full_link_and_nothing_else(string? by, string? domain, string label)
    {
        var templates = new FollowTemplates(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions { Address = "https://lt2.pavyzdys.test" }));
        var email = templates.Statement(new FollowStatementEmail(
            "ruta@pavyzdys.test", "Pavyzdinė asociacija", by, domain, "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "against", "/seimas/XVP-0412", "/paskyra#followed-items"));
        email.Subject.ShouldBe("Lietuva 2.0: „Pavyzdinė asociacija“ paskelbė poziciją dėl XVP-0412");
        email.TextBody.ShouldContain($"„Pavyzdinė asociacija“ ({label})");
        email.TextBody.ShouldContain("XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa");
        email.TextBody.ShouldContain("Pozicija: prašo balsuoti prieš.");
        email.TextBody.ShouldContain("https://lt2.pavyzdys.test/seimas/XVP-0412");
        email.TextBody.ShouldContain("https://lt2.pavyzdys.test/paskyra#followed-items");
        email.TextBody.ShouldNotContain("{", Case.Sensitive, "every placeholder is filled");
        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive);
    }

    [Fact]
    public void Every_stance_has_its_words_in_the_statement_email()
    {
        foreach (var stance in new[] { "for", "against", "remarks" })
        {
            var email = Templates().Statement(new FollowStatementEmail("r@pavyzdys.test", "Asociacija", null, null, "XVP-0412", "Pataisa", stance, "/seimas/XVP-0412", "/paskyra#followed-items"));
            email.TextBody.ShouldNotContain("Follow.Stance", Case.Sensitive, stance);
        }
    }

    [Fact]
    public void The_responses_email_lists_each_MP_with_faction_and_stance_links_to_the_answers_and_holds_no_explanation()
    {
        var templates = new FollowTemplates(
            new StringLocalizer<EmailTemplates>(new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)),
            Options.Create(new SiteOptions { Address = "https://lt2.pavyzdys.test" }));
        var email = templates.Responses(new FollowResponsesEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", new DateOnly(2026, 11, 16),
            [
                new FollowedResponse("Ona Jonaitienė", "Pilietinės sąjungos frakcija", "for"),
                new FollowedResponse("Jonas Petraitis", null, "against"),
            ],
            "/seimas/XVP-0412#responses", "/paskyra#followed-items"));
        email.Subject.ShouldBe("Lietuva 2.0: Seimo narių atsakymai dėl XVP-0412");
        email.TextBody.ShouldContain("2026-11-16 dėl jūsų sekamo projekto XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa atsakė:\n– Ona Jonaitienė");
        email.TextBody.ShouldContain("– Ona Jonaitienė (Pilietinės sąjungos frakcija): balsuos už");
        email.TextBody.ShouldContain("– Jonas Petraitis: balsuos prieš");
        email.TextBody.ShouldContain("https://lt2.pavyzdys.test/seimas/XVP-0412#responses");
        email.TextBody.ShouldContain("https://lt2.pavyzdys.test/paskyra#followed-items");
        email.TextBody.ShouldNotContain("{", Case.Sensitive, "every placeholder is filled");
        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive);
    }

    [Theory]
    [InlineData("for", "balsuos už")]
    [InlineData("against", "balsuos prieš")]
    [InlineData("undecided", "dar neapsisprendė")]
    public void Every_stance_of_an_answer_has_its_words_in_the_responses_email(string stance, string words) =>
        Templates().Responses(new FollowResponsesEmail(
                "r@pavyzdys.test", "XVP-0412", "Pataisa", new DateOnly(2026, 11, 16), [new FollowedResponse("Jonas Petraitis", "Reformų partijos frakcija", stance)],
                "/seimas/XVP-0412#responses", "/paskyra#followed-items"))
            .TextBody.ShouldContain("– Jonas Petraitis (Reformų partijos frakcija): " + words);

    [Fact]
    public void A_consensus_vote_says_so_without_numbers() =>
        Templates().Voted(new FollowVotedEmail("r@pavyzdys.test", "XVP-0533", "Pataisa", "presentation", new DateOnly(2026, 3, 17), true, null, null, null, null, "/seimas/balsavimai/1", [], "/paskyra#followed-items"))
            .TextBody.ShouldContain("bendru sutarimu");

    /// <summary>Design 8.33.9: how many proposals to change the followed bill are new, and nothing about supporting them.</summary>
    [Theory]
    [InlineData(1, "Lietuva 2.0: 1 naujas pasiūlymas, kaip keisti XVP-0412", "Seime užregistruotas 1 naujas pasiūlymas, kaip keisti jūsų sekamą projektą XVP-0412 · ", "\nUžregistruotas 2026-11-17.")]
    [InlineData(3, "Lietuva 2.0: 3 nauji pasiūlymai, kaip keisti XVP-0412", "Seime užregistruoti 3 nauji pasiūlymai, kaip keisti jūsų sekamą projektą XVP-0412 · ", "\nPaskutinis užregistruotas 2026-11-17.")]
    [InlineData(110, "Lietuva 2.0: 110 naujų pasiūlymų, kaip keisti XVP-0412", "Seime užregistruota 110 naujų pasiūlymų, kaip keisti jūsų sekamą projektą XVP-0412 · ", "\nPaskutinis užregistruotas 2026-11-17.")]
    public void The_new_proposals_email_says_how_many_came_and_when_the_latest_was_registered(int count, string subject, string body, string day)
    {
        var email = Templates().NewProposals(new FollowProposalsEmail("ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", count, new DateOnly(2026, 11, 17),
            "/seimas/XVP-0412?pasiulymai=5#proposals-list", "/paskyra/pranesimai#email-frequency"));
        email.Subject.ShouldBe(subject);
        email.TextBody.ShouldContain(body);
        email.TextBody.ShouldContain(day);
        email.TextBody.ShouldContain("Pasiūlymai: ");
        email.TextBody.ShouldContain("Šį laišką gavote, nes sekate šį projektą");
        email.TextBody.ShouldNotContain("palaik", Case.Insensitive);
        email.TextBody.ShouldNotContain("{", Case.Sensitive);
    }

    private const string TaxBill = "Gyventojų pajamų mokesčio įstatymo pataisa";
    private static readonly string[] TwoTags = ["šeima", "mokesčiai"];

    /// <summary>Design 8.11.9.</summary>
    [Fact]
    public void The_email_about_a_registered_bill_names_the_followed_tags_it_has()
    {
        var email = Templates().TagBill(new FollowTagBillEmail("ruta@pavyzdys.test", "XVP-0412", TaxBill, new DateOnly(2026, 11, 17), TwoTags, "/seimas/XVP-0412", "/paskyra/pranesimai#email-frequency"));
        email.Subject.ShouldBe("Lietuva 2.0: užregistruotas projektas XVP-0412 (#šeima, #mokesčiai)");
        email.TextBody.ShouldContain("2026-11-17 Seime užregistruotas projektas XVP-0412 · " + TaxBill + ".");
        email.TextBody.ShouldContain("Jūsų sekamos žymos: #šeima, #mokesčiai");
        email.TextBody.ShouldContain("sekate žymą, kurią turi šis projektas");
        email.TextBody.ShouldNotContain("{", Case.Sensitive);
    }

    /// <summary>Design 8.11.9: who is told by a tag does not follow the bill, so its emails neither say so nor offer to stop following finished bills.</summary>
    [Fact]
    public void Emails_that_come_by_a_tag_name_it_and_do_not_call_the_bill_a_followed_one()
    {
        const string to = "ruta@pavyzdys.test";
        const string account = "/paskyra/pranesimai#email-frequency";
        var day = new DateOnly(2026, 11, 17);
        string[] bodies =
        [
            Templates().Planned(new FollowPlannedEmail(to, "XVP-0412", TaxBill, "adoption", day, "/seimas/XVP-0412", account, Tags: TwoTags)).TextBody,
            Templates().Planned(new FollowPlannedEmail(to, "XVP-0412", TaxBill, "adoption", day, "/seimas/XVP-0412", account, MovedFrom: day.AddDays(-2), Tags: TwoTags)).TextBody,
            Templates().Voted(new FollowVotedEmail(to, "XVP-0412", TaxBill, "adoption", day, false, 74, 44, 10, null, "/seimas/balsavimai/1", [], account, Tags: TwoTags)).TextBody,
            .. new[] { "rejected", "withdrawn", "adopted" }.Select(r =>
                Templates().Closed(new FollowClosedEmail(to, "XVP-0412", TaxBill, r, day, "https://e-seimas.lrs.lt/1", "/seimas/XVP-0412", account, Tags: TwoTags)).TextBody),
        ];
        foreach (var body in bodies)
        {
            body.ShouldContain("Jūsų sekamos žymos: #šeima, #mokesčiai");
            body.ShouldNotContain("jūsų sekam", Case.Sensitive);
            body.ShouldNotContain("nebesekti", Case.Insensitive);
            body.ShouldNotContain("sekate šį projektą");
            body.ShouldNotContain("{", Case.Sensitive);
        }
    }

    private static string Proposal(bool notKnown, params ProposalNewsLine[] lines) =>
        Templates().Proposal(new ProposalNewsEmail("ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "Mažesnis tarifas parduodant šeimos verslą", true,
            lines, notKnown, "/seimas/XVP-0412?pasiulymai=5#proposals-list", "/paskyra/pranesimai#email-frequency")).TextBody;

    /// <summary>Design 8.33.8: support of a proposal is a political opinion, so neither the subject nor a line nor the footer says that the person gave it.</summary>
    [Fact]
    public void The_proposal_email_names_the_proposal_and_its_bill_and_never_says_that_the_person_supports_it()
    {
        var email = Templates().Proposal(new ProposalNewsEmail(
            "ruta@pavyzdys.test", "XVP-0412", "Gyventojų pajamų mokesčio įstatymo pataisa", "Mažesnis tarifas parduodant šeimos verslą", true,
            [new ProposalNewsLine("decided", new DateOnly(2026, 11, 17), "rejected", MayReturn: true)], false, "/seimas/XVP-0412?pasiulymai=5#proposals-list", "/paskyra/pranesimai#email-frequency"));
        email.Subject.ShouldBe("Lietuva 2.0: pasiūlymas, kaip keisti XVP-0412");
        email.TextBody.ShouldContain("pasiūlymą „Mažesnis tarifas parduodant šeimos verslą“, kaip keisti projektą XVP-0412 · Gyventojų pajamų mokesčio įstatymo pataisa:");
        email.TextBody.ShouldContain("– 2026-11-17 svarstydamas projektą Seimas pasiūlymui nepritarė. Pasiūlymą dar galima pateikti iš naujo");
        email.TextBody.ShouldContain("/seimas/XVP-0412?pasiulymai=5#proposals-list");
        email.TextBody.ShouldContain("Pasiūlymo pavadinimą sukūrė DI");
        email.TextBody.ShouldContain("Šį laišką gavote pagal savo paskyroje pasirinktus laiškų nustatymus.");
        email.TextBody.ShouldNotContain("{", Case.Sensitive, "every placeholder is filled");
        foreach (var said in new[] { email.Subject, email.TextBody, email.HtmlBody! })
        {
            said.ShouldNotContain("palaik", Case.Insensitive);
            said.ShouldNotContain("jūsų pasiūlym", Case.Insensitive);
        }

        email.HtmlBody!.ShouldNotContain("<img", Case.Insensitive);
    }

    [Theory]
    [InlineData("accepted", null, false, "Seimas pasiūlymui pritarė.")]
    [InlineData("partly", null, false, "Seimas pasiūlymui pritarė iš dalies.")]
    [InlineData("rejected", null, true, "balsuodamas dėl projekto priėmimo Seimas pasiūlymui nepritarė.")]
    [InlineData("accepted", "3 straipsnis", false, "Seimas pritarė pasiūlymo daliai: 3 straipsnis.")]
    [InlineData("partly", "3 straipsnis", true, "Seimas iš dalies pritarė pasiūlymo daliai: 3 straipsnis.")]
    [InlineData("rejected", "3 straipsnis", true, "Seimas nepritarė pasiūlymo daliai: 3 straipsnis.")]
    public void Every_decision_on_a_proposal_has_its_words(string outcome, string? part, bool atAdoption, string words) =>
        Proposal(false, new ProposalNewsLine("decided", new DateOnly(2026, 11, 17), outcome, part, atAdoption)).ShouldContain("– 2026-11-17 " + words);

    [Fact]
    public void The_end_of_the_bill_is_told_with_the_votes_numbers_and_never_as_an_adoption_the_data_does_not_state()
    {
        var day = new DateOnly(2026, 11, 24);
        var opinion = new ProposalNewsLine("opinion", Opinions: [new ProposalOpinionPart("accepted", "3 straipsnis"), new ProposalOpinionPart("rejected", "5 straipsnis"), new ProposalOpinionPart("rejected", "other")]);
        var ended = Proposal(true, opinion, new ProposalNewsLine("final-vote", day, For: 74, Against: 44, Abstain: 10));
        ended.ShouldContain("– Pagrindinio komiteto nuomonė: pritarti (3 straipsnis), nepritarti (5 straipsnis, kita dalis).");
        ended.ShouldNotContain("Sprendimą priims Seimas", Case.Sensitive, "nothing is left to decide");
        ended.ShouldContain("– 2026-11-24 Seimas balsavo dėl projekto priėmimo. ");
        ended.ShouldContain("74");
        ended.ShouldContain("– Ar pasiūlymas įtrauktas į projektą, balsavimų duomenys nerodo.");
        ended.ShouldNotContain("priimtas", Case.Insensitive);
        Proposal(false, new ProposalNewsLine("final-vote", day, IsConsensus: true)).ShouldContain("bendru sutarimu");
        Proposal(false, new ProposalNewsLine("bill-rejected", day)).ShouldContain("– 2026-11-24 Seimas projektą atmetė.");
        Proposal(false, new ProposalNewsLine("bill-withdrawn", day)).ShouldContain("– 2026-11-24 projektą atsiėmė jo iniciatoriai.");
    }
}
