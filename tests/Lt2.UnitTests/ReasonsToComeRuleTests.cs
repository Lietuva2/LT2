using Lt2.Api.Contracts.Me;
using Lt2.Appeals.Ai;
using Lt2.Appeals.Domain;
using Lt2.Notifications.Follows;
using Lt2.SharedKernel;

namespace Lt2.UnitTests;

/// <summary>Design 8.11.4: the AI draft of a description.</summary>
public sealed class AiDraftRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Without_a_source_text_and_without_a_reader_there_is_no_draft(string? source) =>
        AiDraftRules.CheckRequest(source, canRead: false, 0).ShouldBe("draft.source-required");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Without_a_source_text_but_with_a_reader_the_draft_may_be_asked_for(string? source)
    {
        AiDraftRules.CheckRequest(source, canRead: true, 0).ShouldBeNull();
        AiDraftRules.CheckRequest(source, canRead: true, 20).ShouldBe("draft.too-many", "the hourly limit still holds");
    }

    [Fact]
    public void A_source_over_twenty_thousand_characters_is_refused_not_cut()
    {
        AiDraftRules.CheckRequest(new string('a', 20_001), canRead: false, 0).ShouldBe("draft.source-too-long");
        AiDraftRules.CheckRequest(new string('a', 20_001), canRead: true, 0).ShouldBe("draft.source-too-long");
        AiDraftRules.CheckRequest(new string('a', 20_000), canRead: false, 0).ShouldBeNull();
    }

    [Fact]
    public void A_moderator_may_ask_for_twenty_drafts_an_hour()
    {
        AiDraftRules.CheckRequest("Aiškinamasis raštas.", canRead: false, 19).ShouldBeNull();
        AiDraftRules.CheckRequest("Aiškinamasis raštas.", canRead: false, 20).ShouldBe("draft.too-many");
    }

    private static BillDocument Note(string text, string? address = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pavyzdys-ar") =>
        new(BillDocumentKinds.ExplanatoryNote, text, address);

    private static BillDocument BillText(string text, string? address = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pavyzdys") =>
        new(BillDocumentKinds.BillText, text, address);

    [Fact]
    public void The_documents_sent_keep_the_readers_order_trimmed()
    {
        var sent = AiDraftRules.Sendable([Note("  Aiškinamasis raštas. \n"), BillText("\nProjekto tekstas.")]);
        sent.Select(d => d.Kind).ShouldBe([BillDocumentKinds.ExplanatoryNote, BillDocumentKinds.BillText]);
        sent.Select(d => d.Text).ShouldBe(["Aiškinamasis raštas.", "Projekto tekstas."]);
        sent[0].Address.ShouldBe("https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pavyzdys-ar");
    }

    [Fact]
    public void An_empty_document_is_not_sent_and_none_read_is_none_sent()
    {
        AiDraftRules.Sendable([Note("   "), BillText("Projekto tekstas.")]).Select(d => d.Kind).ShouldBe([BillDocumentKinds.BillText]);
        AiDraftRules.Sendable([Note(""), BillText(" \n ")]).ShouldBeEmpty();
        AiDraftRules.Sendable([]).ShouldBeEmpty();
        AiDraftRules.Sendable(null).ShouldBeEmpty();
    }

    [Fact]
    public void A_document_that_would_pass_two_hundred_thousand_characters_is_left_out_whole_and_a_later_small_one_is_kept()
    {
        var note = Note(new string('a', 150_000));
        var longText = BillText(new string('b', 60_000));
        var small = new BillDocument(BillDocumentKinds.BillText, new string('c', 50_000), null);
        var sent = AiDraftRules.Sendable([note, longText, small]);

        sent.Select(d => d.Text.Length).ShouldBe([150_000, 50_000], "nothing is cut");
        sent.Select(d => d.Text[0]).ShouldBe(['a', 'c']);
        sent.Sum(d => d.Text.Length).ShouldBe(200_000);
    }

    [Fact]
    public void The_second_try_has_the_comparison_version_last_and_never_leaves_it_out_for_a_longer_document()
    {
        BillDocument Comparison(int length) => new(BillDocumentKinds.Comparison, new string('l', length), "https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/lyginamasis");

        AiDraftRules.WithComparison([Note("Raštas."), BillText("Tekstas.")], Comparison(10)).ShouldNotBeNull().Select(d => d.Kind)
            .ShouldBe([BillDocumentKinds.ExplanatoryNote, BillDocumentKinds.BillText, BillDocumentKinds.Comparison]);
        AiDraftRules.WithComparison([Note(new string('a', 150_000)), BillText("Tekstas.")], Comparison(90_000)).ShouldNotBeNull().Select(d => d.Kind)
            .ShouldBe([BillDocumentKinds.BillText, BillDocumentKinds.Comparison], "the note is what does not fit");
        AiDraftRules.WithComparison([Note(new string('a', 105_000)), BillText(new string('b', 85_000))], Comparison(30_000)).ShouldNotBeNull().Select(d => d.Kind)
            .ShouldBe([BillDocumentKinds.BillText, BillDocumentKinds.Comparison], "the bill's text before the note, which was not enough");
        AiDraftRules.WithComparison([Note("Raštas."), BillText(new string('b', 180_000))], Comparison(30_000)).ShouldNotBeNull().Select(d => d.Kind)
            .ShouldBe([BillDocumentKinds.ExplanatoryNote, BillDocumentKinds.Comparison]);
        AiDraftRules.WithComparison([Note(new string('a', 100_000)), BillText(new string('b', 100_000))], Comparison(150_000)).ShouldNotBeNull().Select(d => d.Kind)
            .ShouldBe([BillDocumentKinds.Comparison]);
        AiDraftRules.WithComparison([Note("Raštas.")], null).ShouldBeNull();
        AiDraftRules.WithComparison([Note("Raštas.")], Comparison(0)).ShouldBeNull();
        AiDraftRules.WithComparison([Note("Raštas.")], Comparison(AiDraftRules.ReadMaxLength + 1)).ShouldBeNull("nothing more to show");
    }

    [Fact]
    public void An_answer_resting_on_the_comparison_version_has_the_address_of_the_bill_s_version_read()
    {
        var note = Note("Raštas.", "https://e-seimas.lrs.lt/n");
        var text = BillText("Tekstas.", "https://e-seimas.lrs.lt/t");
        var comparison = new BillDocument(BillDocumentKinds.Comparison, "Lyginamasis.", "https://e-seimas.lrs.lt/l");

        AiDraftRules.SourceAddress([note, text, comparison], 3, text.Address).ShouldBe(text.Address);
        AiDraftRules.SourceAddress([note, text, comparison], 1, text.Address).ShouldBe(note.Address);
        AiDraftRules.SourceAddress([comparison], 1, text.Address).ShouldBe(text.Address, "also when the bill's text was not sent");
        AiDraftRules.SourceAddress([BillText("Tekstas.", null)], 1, null).ShouldBeNull();

        var earlier = new BillDocument(BillDocumentKinds.EarlierExplanatoryNote, "Raštas.", "https://e-seimas.lrs.lt/a");
        AiDraftRules.SourceAddress([text, earlier], 2, text.Address).ShouldBe(text.Address, "an earlier version's note does not say what this version changes");
    }

    [Fact]
    public void One_document_over_two_hundred_thousand_characters_is_not_sent_at_all()
    {
        AiDraftRules.Sendable([Note(new string('a', 200_001))]).ShouldBeEmpty();
        AiDraftRules.Sendable([Note(new string('a', 200_000))]).Single().Text.Length.ShouldBe(200_000);
    }

    [Fact]
    public void A_description_counts_as_from_a_draft_only_when_a_draft_was_asked_for_on_the_bill_within_a_day()
    {
        AiDraftRules.CheckFromDraft(fromDraft: false, null, Now).ShouldBeNull();
        AiDraftRules.CheckFromDraft(fromDraft: true, null, Now).ShouldBe("draft.none");
        AiDraftRules.CheckFromDraft(fromDraft: true, Now.AddHours(-2), Now).ShouldBeNull();
        AiDraftRules.CheckFromDraft(fromDraft: true, Now.AddHours(-25), Now).ShouldBe("draft.none");
    }



    [Fact]
    public void The_public_prompt_asks_for_neutral_sentences_from_the_source_only()
    {
        var prompt = AiPrompts.DescriptionDraft;
        prompt.ShouldContain("{{number}}");
        prompt.ShouldContain("{{title}}");
        prompt.ShouldContain("one opening sentence saying in general what the bill changes");
        prompt.ShouldContain("on its own line starting with „- “");
        prompt.ShouldContain("Do not give arguments for or against the bill");
        prompt.ShouldContain("Iš pateikto teksto neaišku");
    }

    [Fact]
    public void Both_prompts_name_a_length_within_the_descriptions_limit()
    {
        AiPrompts.DescriptionDraft.ShouldContain("never over 2,500 characters");
        AiPrompts.DescriptionSummary.ShouldContain("never over 2,500 characters");
        AppealRules.DescriptionMaxLength.ShouldBeGreaterThan(2_500);
    }

    /// <summary>A line for each change is asked for an ordinary bill only: for a large one it would undo the grouping and pass the limit.</summary>
    [Fact]
    public void Both_prompts_ask_a_line_for_each_change_of_an_ordinary_bill_only_and_count_the_whole_description()
    {
        foreach (var prompt in new[] { AiPrompts.DescriptionDraft, AiPrompts.DescriptionSummary })
        {
            var lines = prompt.Split('\n').Select(l => l.Trim()).ToList();
            lines.Where(l => l.Contains("each change the source names", StringComparison.Ordinal)).ShouldHaveSingleItem().ShouldStartWith("- An ordinary bill:");
            var large = lines.Where(l => l.StartsWith("- A large bill", StringComparison.Ordinal)).ShouldHaveSingleItem();
            large.ShouldContain("only its main changes, related ones grouped on one line");
            large.ShouldNotContain("each change");
            lines.Where(l => l.Contains("2,500", StringComparison.Ordinal)).ShouldHaveSingleItem()
                .ShouldBe("The whole description, with the opening sentence, the changes and the paragraph on why, is never over 2,500 characters.");
        }
    }

    /// <summary>Owner, 2027-01-02: why the bill is proposed, always as the note's own words, and no sentence saying that nothing is needed.</summary>
    [Fact]
    public void Both_prompts_ask_why_the_bill_is_proposed_as_the_notes_statement_and_nothing_about_what_it_does_not_need()
    {
        foreach (var prompt in new[] { AiPrompts.DescriptionDraft, AiPrompts.DescriptionSummary })
        {
            prompt.ShouldContain("one short paragraph on why the bill is proposed, only from the explanatory note and only what it states");
            prompt.ShouldContain("- the reason: the problem or the event that the note says led to the bill");
            prompt.ShouldContain("- the aim the note states");
            prompt.ShouldContain("never that no money is needed");
            prompt.ShouldContain("- a negative consequence, only when the note itself names one");
            prompt.ShouldContain("begin with „Aiškinamajame rašte nurodyta …“");
            prompt.ShouldContain("with how it is now when a document says so and the change cannot be understood without it");
        }
    }

    [Fact]
    public void Both_prompts_take_from_an_earlier_versions_note_only_what_still_fits_the_bill()
    {
        foreach (var prompt in new[] { AiPrompts.DescriptionDraft, AiPrompts.DescriptionSummary })
        {
            prompt.ShouldContain("Say what the bill changes only from the bill's text or the comparison version");
            prompt.ShouldContain("when the bill no longer does what a reason, an aim or a cost in the note is about, leave it out");
            prompt.ShouldContain("always when the note is of an earlier version");
        }
    }

    [Fact]
    public void A_large_bills_grouped_answer_is_taken_and_one_with_a_line_for_each_change_over_the_limit_is_refused_by_its_length()
    {
        static string Answer(int lines) =>
            "Keičiama rinkliavų tvarka\n\nProjektas keičia rinkliavų nustatymą.\n"
            + string.Join('\n', Enumerable.Range(1, lines).Select(i => $"- Savivaldybės galėtų nustatyti {i} rinkliavą pagal sąnaudas."))
            + "\n\nŠaltinis: 1\nPaaiškinimas: Perskaitytas projekto tekstas.";

        DraftAnswers.Read(Answer(20), 1).Kind.ShouldBe(DraftAnswerKind.Valid);
        var refused = DraftAnswers.Read(Answer(100), 1);
        refused.Kind.ShouldBe(DraftAnswerKind.Invalid);
        refused.Problem.ShouldNotBeNull().ShouldStartWith("description: ");
    }
}

/// <summary>Design 8.11.2: which follow events are sent, when, and to whom.</summary>
public sealed class FollowRuleTests
{
    // 2026-11-13 10:00 UTC is 12:00 in Vilnius.
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_planned_date_first_seen_on_its_sitting_day_or_later_is_never_sent()
    {
        FollowRules.PlannedIsSendable(new DateOnly(2026, 11, 12), Now).ShouldBeFalse();
        FollowRules.PlannedIsSendable(new DateOnly(2026, 11, 13), Now).ShouldBeFalse();
        FollowRules.PlannedIsSendable(new DateOnly(2026, 11, 14), Now).ShouldBeTrue();
        FollowRules.PlannedIsSendable(new DateOnly(2026, 11, 19), Now).ShouldBeTrue();
        // 23:30 in Vilnius on the 13th is still the day before the 14th.
        FollowRules.PlannedIsSendable(new DateOnly(2026, 11, 14), new DateTimeOffset(2026, 11, 13, 21, 30, 0, TimeSpan.Zero)).ShouldBeTrue();
    }

    [Fact]
    public void A_planned_date_moved_when_the_bills_date_before_was_still_ahead_as_it_was_first_seen()
    {
        var date = new DateOnly(2026, 11, 19);
        FollowRules.PlannedMovedFrom(date, Now, []).ShouldBeNull("first on the agenda");
        FollowRules.PlannedMovedFrom(date, Now, [(new DateOnly(2026, 11, 17), Now.AddDays(-2))]).ShouldBe(new DateOnly(2026, 11, 17));
        FollowRules.PlannedMovedFrom(date, Now, [(new DateOnly(2026, 11, 13), Now.AddDays(-2))]).ShouldBe(new DateOnly(2026, 11, 13), "taken off today's sitting");

        // The latest date before counts; a past one is a sitting that came, not a move.
        FollowRules.PlannedMovedFrom(date, Now, [(new DateOnly(2026, 11, 12), Now.AddDays(-1)), (new DateOnly(2026, 11, 17), Now.AddDays(-3))])
            .ShouldBeNull();
        FollowRules.PlannedMovedFrom(date, Now, [(new DateOnly(2026, 11, 12), Now.AddDays(-3)), (new DateOnly(2026, 11, 17), Now.AddDays(-1))])
            .ShouldBe(new DateOnly(2026, 11, 17));

        // Only dates seen before this one, and not the same date.
        FollowRules.PlannedMovedFrom(date, Now, [(new DateOnly(2026, 11, 17), Now.AddHours(1)), (date, Now.AddDays(-1))]).ShouldBeNull();
    }

    [Fact]
    public void A_vote_held_more_than_three_days_before_it_was_first_seen_is_never_sent()
    {
        FollowRules.VoteIsSendable(Now.AddDays(-3), Now).ShouldBeTrue();
        FollowRules.VoteIsSendable(Now.AddDays(-3).AddMinutes(-1), Now).ShouldBeFalse();
        FollowRules.VoteIsSendable(Now.AddHours(-1), Now).ShouldBeTrue();
    }

    [Fact]
    public void At_most_one_planned_email_per_bill_per_Vilnius_day()
    {
        FollowRules.MaySendToday(null, Now).ShouldBeTrue();
        FollowRules.MaySendToday(Now.AddHours(-1), Now).ShouldBeFalse();

        // 22:30 UTC on the 12th is already the 13th in Vilnius.
        FollowRules.MaySendToday(new DateTimeOffset(2026, 11, 12, 22, 30, 0, TimeSpan.Zero), Now).ShouldBeFalse();
        FollowRules.MaySendToday(new DateTimeOffset(2026, 11, 12, 22, 30, 0, TimeSpan.Zero), Now.AddDays(1)).ShouldBeTrue();
        FollowRules.MaySendToday(new DateTimeOffset(2026, 11, 12, 20, 0, 0, TimeSpan.Zero), Now).ShouldBeTrue();
    }

    [Fact]
    public void A_waiting_date_that_moved_again_is_not_sent_the_current_one_is()
    {
        var waiting = new DateOnly(2026, 11, 17);
        FollowRules.PlannedStillHolds(waiting, waiting, Now).ShouldBeTrue();
        FollowRules.PlannedStillHolds(waiting, new DateOnly(2026, 11, 19), Now).ShouldBeFalse();
        FollowRules.PlannedStillHolds(waiting, null, Now).ShouldBeFalse();
        FollowRules.PlannedStillHolds(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 12), Now).ShouldBeFalse();
    }

    [Fact]
    public void A_committee_day_is_sent_only_while_it_is_the_bills_next_one_on_its_main_committees_agenda_and_not_past()
    {
        static BillCommitteeDay Plan(string committee, DateOnly day) => new("XVP-0412", committee, "Komitetas", day, null, null, Now);
        var key = FollowRules.CommitteeKey("biudzeto-ir-finansu-komitetas", new DateOnly(2026, 11, 17));
        key.ShouldBe("biudzeto-ir-finansu-komitetas/2026-11-17");
        FollowRules.CommitteeStillHolds(key, Plan("biudzeto-ir-finansu-komitetas", new DateOnly(2026, 11, 17)), Now).ShouldBeTrue();
        FollowRules.CommitteeStillHolds(key, Plan("biudzeto-ir-finansu-komitetas", new DateOnly(2026, 11, 19)), Now).ShouldBeFalse("another day");
        FollowRules.CommitteeStillHolds(key, Plan("socialiniu-reikalu-ir-darbo-komitetas", new DateOnly(2026, 11, 17)), Now).ShouldBeFalse("another committee");
        FollowRules.CommitteeStillHolds(key, null, Now).ShouldBeFalse("off the agenda");
        FollowRules.CommitteeStillHolds(key, Plan("biudzeto-ir-finansu-komitetas", new DateOnly(2026, 11, 17)), Now.AddDays(5)).ShouldBeFalse("past");
    }

    [Fact]
    public void An_event_goes_only_to_those_who_followed_before_it_was_first_seen()
    {
        FollowRules.IsRecipient(Now.AddMinutes(-1), Now, null).ShouldBeTrue();
        FollowRules.IsRecipient(Now, Now, null).ShouldBeFalse();
        FollowRules.IsRecipient(Now.AddMinutes(1), Now, null).ShouldBeFalse();
    }

    [Fact]
    public void Nobody_is_told_about_a_planned_date_that_was_on_the_bill_before_they_followed()
    {
        var since = Now.AddHours(-2);
        FollowRules.IsPlannedRecipient(since.AddMinutes(-1), Now, since).ShouldBeTrue();
        FollowRules.IsPlannedRecipient(since.AddMinutes(1), Now, since).ShouldBeFalse("the date was on the page when they followed");
        FollowRules.IsPlannedRecipient(Now.AddMinutes(1), Now, since).ShouldBeFalse();
    }

    [Fact]
    public void Nobody_is_told_about_a_vote_held_before_they_followed()
    {
        var held = Now.AddHours(-2);
        FollowRules.IsRecipient(held.AddMinutes(-1), Now, held).ShouldBeTrue();
        FollowRules.IsRecipient(held.AddMinutes(1), Now, held).ShouldBeFalse();
    }

    [Fact]
    public void A_planned_event_is_keyed_by_its_date_and_a_vote_by_its_id()
    {
        FollowRules.PlannedKey(new DateOnly(2026, 11, 19)).ShouldBe("2026-11-19");
        FollowRules.PlannedDateOf("2026-11-19").ShouldBe(new DateOnly(2026, 11, 19));
        FollowRules.VotedKey(99100102).ShouldBe("99100102");
    }
}

/// <summary>Design 8.11.5: the page a share link lands on.</summary>
public sealed class LandingPathTests
{
    [Theory]
    [InlineData("/seimas/XVP-0412/kreipimasis")]
    [InlineData("/seimas/XVP-0412")]
    public void A_path_on_this_site_under_seimas_is_accepted(string path) => LandingPath.Accept(path).ShouldBe(path);

    /// <summary>Design 8.21, 8.25.2: an account screen (a visitor sent to sign in comes back to it) and a member's public page.</summary>
    [Theory]
    [InlineData("/paskyra")]
    [InlineData("/paskyra/pranesimai")]
    [InlineData("/veikla")]
    [InlineData("/veikla/mano")]
    [InlineData("/veikla/sekimas")]
    [InlineData("/paskyra/saugumas")]
    [InlineData("/nariai/abcdefgh23")]
    [InlineData("/nariai/ruta-mockute-abcdefgh23")]
    public void An_account_screen_and_a_members_page_are_accepted(string path) => LandingPath.Accept(path).ShouldBe(path);

    /// <summary>Design 8.11.5: a visitor who pressed "Sekti" on an MP or an organisation, or came to register one, comes back to it.</summary>
    [Theory]
    [InlineData("/p/jonas-petraitis")]
    [InlineData("/p/jonas-petraitis/balsavimai")]
    [InlineData("/o/pavyzdine-asociacija")]
    [InlineData("/organizacijos/nauja")]
    public void An_mps_and_an_organisations_page_and_registering_one_are_accepted(string path) => LandingPath.Accept(path).ShouldBe(path);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://piktas.example/seimas/XVP-0412")]
    [InlineData("//piktas.example/seimas/XVP-0412")]
    [InlineData("/\\piktas.example")]
    [InlineData("\\seimas\\XVP-0412")]
    [InlineData("/seimas//piktas.example")]
    [InlineData("/seimas/../paskyra")]
    [InlineData("/paskyra/sekimas/kita")]
    [InlineData("/veikla/kita")]
    [InlineData("/paskyra/Sekimas")]
    [InlineData("/nariai/trumpas")]
    [InlineData("/sveiki")]
    [InlineData("/p/")]
    [InlineData("/p/Jonas")]
    [InlineData("/p/jonas-petraitis/kita")]
    [InlineData("/p//piktas.example")]
    [InlineData("/o/pavyzdine/valdymas")]
    [InlineData("/organizacijos/kvietimas#ABCD")]
    [InlineData("/nariai/Ruta-abcdefgh23")]
    [InlineData("/nariai/abcdefgh23/x")]
    [InlineData("/administravimas/nustatymai")]
    [InlineData("seimas/XVP-0412")]
    [InlineData("/seimas/XVP-0412?x=1")]
    [InlineData("/seimas/XVP-0412#x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/seimas/XVP 0412")]
    public void Anything_else_is_ignored(string? path) => LandingPath.Accept(path).ShouldBeNull();

    /// <summary>Design 8.11.5 (owner, 2026-11-17): the share link is the bill's own address, so a link preview shows the bill.</summary>
    [Fact]
    public void The_share_link_is_the_bills_own_address_with_the_invitation_code_after_the_hash() =>
        LandingPath.ShareLink("ABCD-EFGH", "/seimas/XVP-0412").ShouldBe("/seimas/XVP-0412#kodas=ABCD-EFGH");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Without_a_usable_code_the_share_link_is_the_plain_address(string? code) =>
        LandingPath.ShareLink(code, "/seimas/XVP-0412").ShouldBe("/seimas/XVP-0412");

    [Fact]
    public void The_code_in_a_share_link_is_escaped_and_never_in_the_path_or_a_query()
    {
        var link = LandingPath.ShareLink("AB&C D", "/seimas/XVP-0412");
        link.ShouldBe("/seimas/XVP-0412#kodas=AB%26C%20D");
        link.Split('#')[0].ShouldNotContain("AB");
        link.ShouldNotContain("?");
        InvitationLink.FromFragment("https://lt2.test" + link, InvitationLink.CodeParameter).ShouldBe("AB&C D");
    }

    [Fact]
    public void The_code_and_the_page_are_read_back_from_after_the_hash_and_nothing_from_the_query()
    {
        const string Address = "https://lt2.test/prisijungti?x=1#kodas=ABCD-EFGH&tikslas=%2Fseimas%2FXVP-0412";
        InvitationLink.FromFragment(Address, InvitationLink.CodeParameter).ShouldBe("ABCD-EFGH");
        InvitationLink.FromFragment(Address, LandingPath.Parameter).ShouldBe("/seimas/XVP-0412");
        InvitationLink.FromFragment("https://lt2.test/prisijungti?kodas=ABCD-EFGH", InvitationLink.CodeParameter).ShouldBeNull();
        InvitationLink.Fragment("https://lt2.test/organizacijos/kvietimas#tok%2Ben").ShouldBe("tok+en");
        InvitationLink.Fragment("https://lt2.test/organizacijos/kvietimas").ShouldBeNull();
    }

    [Theory]
    [InlineData("https://piktas.example/")]
    [InlineData("/administravimas")]
    [InlineData("/seimas/XVP-0412?x=1")]
    public void A_share_link_never_points_off_the_site_or_to_a_page_not_on_the_list(string path) =>
        Should.Throw<ArgumentException>(() => LandingPath.ShareLink("ABCD-EFGH", path));
    /// <summary>Design 6.9 (owner, 2026-11-15): a sign-in link on a bill's page brings the person back to the bill.</summary>
    [Fact]
    public void A_sign_in_link_on_a_bills_page_carries_the_page_after_the_hash_and_only_a_page_under_seimas()
    {
        LandingPath.SignInLink("/seimas/XVP-0412").ShouldBe("/prisijungti#tikslas=%2Fseimas%2FXVP-0412");
        LandingPath.SignInLink("/administravimas").ShouldBe("/prisijungti");
        LandingPath.SignInLink("https://piktas.example/seimas/XVP-0412").ShouldBe("/prisijungti");
        LandingPath.SignInLink(null).ShouldBe("/prisijungti");
        InvitationLink.FromFragment("https://lt2.test" + LandingPath.SignInLink("/seimas/XVP-0412"), LandingPath.Parameter).ShouldBe("/seimas/XVP-0412");
    }

    [Theory]
    [InlineData("https://lt2.test/seimas/XVP-0412", "/seimas/XVP-0412")]
    [InlineData("https://lt2.test/seimas/XVP-0412?x=1#arguments", "/seimas/XVP-0412")]
    [InlineData("https://lt2.test/", "/")]
    public void The_page_path_is_read_from_the_address_without_query_or_fragment(string address, string path) =>
        LandingPath.PathOf(address, "https://lt2.test/").ShouldBe(path);
}
