using Lt2.Appeals.Domain;

namespace Lt2.UnitTests;

/// <summary>
/// Design 8.13.3 (owner, 2026-12-16): a description of any source is due a check when it was last made or checked before the
/// bill's latest consideration-stage result, or before its adopted act reached the site: the start (Vilnius) of the day it was
/// published, or the later moment the site first read it; the later point decides what the check is for, and one check after
/// it answers both. None without a description or on a hidden record.
/// </summary>
public sealed class DescriptionCheckRuleTests
{
    private static readonly DateTimeOffset Considered = DateTimeOffset.Parse("2026-11-12T10:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly DateOnly Published = new(2026, 12, 11);

    // 2026-12-11 00:00 in Vilnius (UTC+2 in winter).
    private static readonly DateTimeOffset PublishedStart = DateTimeOffset.Parse("2026-12-10T22:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    private static DescriptionCheckRules.Due? Due(DateTimeOffset? described, DateTimeOffset? checkedAt = null, DateTimeOffset? considered = null, DateOnly? published = null,
        DateTimeOffset? read = null, string status = BillRecordStatuses.Open, string description = "Aprašymas.") =>
        DescriptionCheckRules.Of(status, description, described, checkedAt, considered, published, read);

    [Fact]
    public void A_description_made_before_the_svarstymas_is_due_a_check_after_it() =>
        Due(Considered.AddDays(-30), considered: Considered).ShouldBe(new DescriptionCheckRules.Due(DescriptionCheckpoints.Consideration, Considered, Considered));

    [Fact]
    public void A_description_made_after_the_svarstymas_is_not_due() =>
        Due(Considered.AddMinutes(1), considered: Considered).ShouldBeNull();

    [Fact]
    public void The_published_law_waits_from_the_start_of_its_publication_day_in_vilnius() =>
        Due(Considered.AddDays(1), considered: Considered, published: Published).ShouldBe(new DescriptionCheckRules.Due(DescriptionCheckpoints.Act, PublishedStart, PublishedStart));

    [Fact]
    public void A_description_older_than_both_points_waits_for_the_later_one() =>
        Due(Considered.AddDays(-30), considered: Considered, published: Published)!.Checkpoint.ShouldBe(DescriptionCheckpoints.Act);

    [Fact]
    public void One_check_after_the_published_law_answers_both() =>
        Due(Considered.AddDays(-30), checkedAt: PublishedStart.AddHours(9), considered: Considered, published: Published).ShouldBeNull();

    [Fact]
    public void A_check_after_the_svarstymas_does_not_answer_the_published_law() =>
        Due(Considered.AddDays(-30), checkedAt: Considered.AddDays(2), considered: Considered, published: Published)!.Checkpoint.ShouldBe(DescriptionCheckpoints.Act);

    [Fact]
    public void A_description_made_or_checked_after_the_publication_day_but_before_the_site_read_the_act_is_due_and_shows_the_publication_day()
    {
        var read = PublishedStart.AddDays(2);
        var due = new DescriptionCheckRules.Due(DescriptionCheckpoints.Act, PublishedStart, read);
        Due(read.AddHours(-1), considered: Considered, published: Published, read: read).ShouldBe(due);
        Due(Considered.AddDays(-30), checkedAt: read.AddHours(-1), considered: Considered, published: Published, read: read).ShouldBe(due);
    }

    [Fact]
    public void A_description_is_compared_with_a_newer_text_once_it_is_looked_at_after_a_point_that_passed_since_its_address_was_given()
    {
        var made = Considered.AddDays(-30);
        bool Compared(DateTimeOffset addressed, DateTimeOffset? described, DateTimeOffset? checkedAt, DateTimeOffset? considered = null, DateOnly? published = null, DateTimeOffset? read = null) =>
            DescriptionCheckRules.ComparedSince(addressed, described, checkedAt, considered, published, read);

        Compared(made, made, null, Considered).ShouldBeFalse("nobody looked since");
        Compared(made, made, Considered.AddDays(1), Considered).ShouldBeTrue("checked");
        Compared(made, Considered.AddDays(1), null, Considered).ShouldBeTrue("corrected");
        Compared(made, made.AddDays(1), null, Considered).ShouldBeFalse("corrected before there was a newer text");
        Compared(made, made.AddDays(1), null).ShouldBeFalse("no point has passed");
        Compared(Considered.AddDays(1), Considered.AddDays(2), null, Considered).ShouldBeFalse("made after the Svarstymas and only reworded");
        Compared(made, made, Considered.AddDays(1), Considered, Published).ShouldBeTrue("a comparison made after the Svarstymas stands when the law is published");
        Compared(made, made, PublishedStart.AddDays(1), published: Published, read: PublishedStart.AddDays(2)).ShouldBeFalse("the site had not read the act yet");
        Compared(made, made, PublishedStart.AddDays(3), published: Published, read: PublishedStart.AddDays(2)).ShouldBeTrue();
    }

    private const string First = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/pirma";
    private const string Second = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/antra";

    [Fact]
    public void A_description_made_from_an_earlier_version_is_due_a_check_as_soon_as_the_site_is_given_a_newer_one()
    {
        var made = Considered.AddDays(-30);
        var changed = Considered.AddDays(-10);
        DescriptionCheckRules.Due? DueOf(DateTimeOffset? checkedAt, DescriptionCheckRules.Versions versions, DateTimeOffset? considered = null, DateOnly? published = null) =>
            DescriptionCheckRules.Of(BillRecordStatuses.Open, "Aprašymas.", made, checkedAt, considered, published, null, versions);

        var newer = new DescriptionCheckRules.Versions(First, made, Second, changed);
        DueOf(null, newer).ShouldBe(new DescriptionCheckRules.Due(DescriptionCheckpoints.Version, changed, changed));
        DueOf(changed.AddDays(1), newer).ShouldBeNull("compared since");
        DueOf(changed.AddDays(1), newer with { ChangedAt = changed.AddDays(5) })!.Checkpoint.ShouldBe(DescriptionCheckpoints.Version, "a third version came after the check");
        DueOf(null, new(null, null, Second, changed))!.Checkpoint.ShouldBe(DescriptionCheckpoints.Version, "one made from the explanatory note too");
        DueOf(null, new(null, null, Second, null)).ShouldBeNull("the bill has had one version");
        DueOf(null, newer with { MadeFrom = Second }).ShouldBeNull("made from the current version");

        // Made from an earlier version when the site had the newer one, or before the site kept when it came: due until anyone looks again.
        foreach (var at in new DateTimeOffset?[] { made.AddDays(-5), null })
        {
            DueOf(null, newer with { ChangedAt = at })!.Checkpoint.ShouldBe(DescriptionCheckpoints.Version);
            DueOf(made.AddDays(1), newer with { ChangedAt = at }).ShouldBeNull();
        }

        DueOf(changed.AddDays(1), newer, considered: Considered)!.Checkpoint.ShouldBe(DescriptionCheckpoints.Consideration, "the Svarstymas came later");
        DueOf(null, newer with { ChangedAt = PublishedStart.AddDays(3) }, published: Published)!.Checkpoint.ShouldBe(DescriptionCheckpoints.Act, "the published act is the text adopted");
    }

    [Fact]
    public void A_check_against_a_newer_version_leaves_the_earlier_one_behind_also_once_the_law_is_published()
    {
        var made = Considered.AddDays(-30);
        var newer = new DescriptionCheckRules.Versions(First, made, Second, Considered.AddDays(-10));
        DescriptionCheckRules.ComparedSince(made, made, null, null, null, null, newer).ShouldBeFalse();
        DescriptionCheckRules.ComparedSince(made, made, Considered, null, null, null, newer).ShouldBeTrue();
        DescriptionCheckRules.ComparedSince(made, made, Considered, null, Published, null, newer).ShouldBeTrue();
    }

    [Fact]
    public void A_check_after_the_site_read_the_act_answers_it() =>
        Due(Considered.AddDays(-30), checkedAt: PublishedStart.AddDays(2), considered: Considered, published: Published, read: PublishedStart.AddDays(2)).ShouldBeNull();

    [Fact]
    public void An_act_read_before_its_publication_day_waits_from_that_day() =>
        Due(PublishedStart.AddHours(-1), published: Published, read: PublishedStart.AddDays(-1)).ShouldNotBeNull();

    [Fact]
    public void Without_either_point_nothing_is_due() =>
        Due(Considered.AddDays(-30)).ShouldBeNull();

    [Theory]
    [InlineData(BillRecordStatuses.Rejected, "Aprašymas.")]
    [InlineData(BillRecordStatuses.Open, "")]
    public void A_hidden_record_or_one_without_a_description_is_never_due(string status, string description) =>
        Due(null, considered: Considered, published: Published, status: status, description: description).ShouldBeNull();

    [Fact]
    public void A_closed_record_is_due_too() =>
        Due(null, considered: Considered, published: Published, status: BillRecordStatuses.Closed).ShouldNotBeNull();

    [Fact]
    public void The_list_is_the_longest_waiting_first_then_by_number()
    {
        var rows = new[] { ("XVP-3", PublishedStart), ("XVP-2", Considered), ("XVP-1", Considered) };
        DescriptionCheckRules.Order(rows, r => r.Item2, r => r.Item1).Select(r => r.Item1).ShouldBe(["XVP-1", "XVP-2", "XVP-3"]);
    }

    [Theory]
    [InlineData(BillRecordStatuses.Open, "Aprašymas.", "Palyginta.", null)]
    [InlineData(BillRecordStatuses.Closed, "Aprašymas.", "Palyginta.", null)]
    [InlineData(BillRecordStatuses.Open, "Aprašymas.", " ", "statement.required")]
    [InlineData(BillRecordStatuses.Open, "", "Palyginta.", "moderation.wrong-state")]
    [InlineData(BillRecordStatuses.Rejected, "Aprašymas.", "Palyginta.", "moderation.wrong-state")]
    public void A_description_can_be_marked_checked_on_an_open_or_closed_record_with_a_statement(string status, string description, string statement, string? refused) =>
        DescriptionCheckRules.CheckMark(status, description, statement).ShouldBe(refused);

    [Theory]
    [InlineData(BillRecordStatuses.Open, "Santrauka.", DescriptionSources.Ai, true)]
    [InlineData(BillRecordStatuses.Closed, "Santrauka.", DescriptionSources.Ai, true)]
    [InlineData(BillRecordStatuses.Rejected, "Santrauka.", DescriptionSources.Ai, false)]
    [InlineData(BillRecordStatuses.Open, "", null, false)]
    [InlineData(BillRecordStatuses.Open, "Aprašymas.", DescriptionSources.AiDraft, false)]
    [InlineData(BillRecordStatuses.Open, "Aprašymas.", DescriptionSources.Moderator, false)]
    public void An_AI_text_nobody_has_read_is_on_the_list_open_or_finished_unless_hidden(string status, string description, string? source, bool unread) =>
        DescriptionCheckRules.IsUnread(status, description, source).ShouldBe(unread);

    private static readonly DescriptionCheckRules.Due Act = new(DescriptionCheckpoints.Act, PublishedStart, PublishedStart.AddDays(2));

    [Fact]
    public void The_check_job_takes_a_bill_never_tried_or_last_tried_before_this_point()
    {
        DescriptionCheckRules.MayTry(Act, null, null, Act.After).ShouldBeTrue();
        DescriptionCheckRules.MayTry(Act, Act.After.AddDays(-1), null, Act.After).ShouldBeTrue("its answer after the svarstymas says nothing of the law");
        DescriptionCheckRules.MayTry(Act, Act.After.AddHours(1), null, Act.After.AddYears(1)).ShouldBeFalse("answered at this point");
    }

    [Theory]
    [InlineData(DescriptionCheckOutcomes.Unavailable, true)]
    [InlineData(DescriptionCheckOutcomes.Failed, true)]
    [InlineData(DescriptionCheckOutcomes.Found, false)]
    [InlineData(DescriptionCheckOutcomes.Unsure, false)]
    [InlineData(DescriptionCheckOutcomes.TooLong, false)]
    public void Only_a_failed_try_is_repeated_after_a_day(string outcome, bool repeated)
    {
        var tried = Act.After.AddHours(1);
        var retry = DescriptionCheckRules.RetryAfter(outcome, tried);
        DescriptionCheckRules.MayTry(Act, tried, retry, tried.AddDays(1).AddMinutes(-1)).ShouldBeFalse();
        DescriptionCheckRules.MayTry(Act, tried, retry, tried.AddDays(1)).ShouldBe(repeated);
    }

    [Theory]
    [InlineData(DescriptionCheckOutcomes.Found, DescriptionCheckNotes.Found)]
    [InlineData(DescriptionCheckOutcomes.Unsure, DescriptionCheckNotes.Undecided)]
    [InlineData(DescriptionCheckOutcomes.TooLong, DescriptionCheckNotes.Undecided)]
    [InlineData(DescriptionCheckOutcomes.Failed, null)]
    [InlineData(DescriptionCheckOutcomes.Unavailable, null)]
    public void Moderators_are_told_what_waits_for_them_until_a_later_point(string outcome, string? note)
    {
        DescriptionCheckRules.Note(Act, outcome, Act.After.AddHours(1)).ShouldBe(note);
        DescriptionCheckRules.Note(Act, outcome, Act.After.AddHours(-1)).ShouldBeNull();
        DescriptionCheckRules.Note(Act, null, null).ShouldBeNull();
    }

    [Theory]
    [InlineData(DescriptionSources.Ai, true)]
    [InlineData(DescriptionSources.AiDraft, false)]
    [InlineData(DescriptionSources.Moderator, false)]
    [InlineData(null, false)]
    public void Only_a_text_no_person_wrote_or_read_is_corrected_by_the_job(string? source, bool corrected) =>
        DescriptionCheckRules.MayCorrect(source).ShouldBe(corrected);

    /// <summary>The same document's address written another way gives the description nothing new, so a check already made stands.</summary>
    [Fact]
    public void A_description_got_its_document_when_its_address_last_named_another_one()
    {
        const string One = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989101";
        const string Two = "https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/00000000000000000000000000989102";
        var at = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

        DescriptionCheckRules.AddressedAt([]).ShouldBeNull();
        DescriptionCheckRules.AddressedAt([(null, One, at), (One, One + "/", at.AddDays(1)), (One + "/", One + "?jfwid=x", at.AddDays(2))]).ShouldBe(at);
        DescriptionCheckRules.AddressedAt([(null, One, at), (One, Two, at.AddDays(1)), (Two, One, at.AddDays(2))]).ShouldBe(at.AddDays(2));
        DescriptionCheckRules.AddressedAt([(null, One, at), (One, null, at.AddDays(1)), (null, One, at.AddDays(2))]).ShouldBe(at.AddDays(2));
    }
}
