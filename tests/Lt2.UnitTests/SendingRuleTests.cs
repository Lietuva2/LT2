using Lt2.Notifications;
using Lt2.Notifications.Digests;
using Lt2.Notifications.MpMail;
using Lt2.SharedKernel;
using Microsoft.Extensions.Configuration;

namespace Lt2.UnitTests;

/// <summary>Design 8.19: when summaries really go, which runs count, who receives one and in which order.</summary>
public sealed class SendingRuleTests
{
    private static readonly DateTimeOffset Monday0700 = new(2026, 11, 16, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Sending_is_off_by_the_setting_and_otherwise_what_the_setting_says_once_the_letter_went()
    {
        SendingRules.State("off", introductionSent: true, inventedData: false, mailCaught: false).ShouldBe(new SendingState("off", "off", null));
        SendingRules.State("automatic", true, false, false).ShouldBe(new SendingState("automatic", "automatic", null));
        SendingRules.State("approval", true, false, false).Mode.ShouldBe("off", "owner, 2026-11-17: there is no approval mode");
        SendingRules.State("nonsense", true, false, false).Mode.ShouldBe("off");
    }

    [Fact]
    public void Nothing_goes_before_the_introduction_letter_whatever_the_setting_says()
    {
        var state = SendingRules.State("automatic", introductionSent: false, inventedData: false, mailCaught: false);
        state.Mode.ShouldBe("off");
        state.Lock.ShouldBe(SendingRules.NoIntroduction);
        state.On.ShouldBeFalse();
    }

    [Fact]
    public void The_trial_switch_lets_summaries_go_before_the_introduction_letter()
    {
        SendingRules.State("automatic", introductionSent: false, inventedData: false, mailCaught: true, withoutIntroduction: true)
            .ShouldBe(new SendingState("automatic", "automatic", null));
        SendingRules.State("off", false, false, true, withoutIntroduction: true).ShouldBe(new SendingState("off", "off", null), "the setting still decides");
        SendingRules.State("automatic", false, inventedData: true, mailCaught: false, withoutIntroduction: true).Lock
            .ShouldBe(SendingRules.NotCaught, "the invented-data lock still holds");
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void An_mp_gets_the_letter_first_once_one_was_sent_or_while_no_switch_lifts_it(bool introduced, bool letterSent, bool withoutIntroduction, bool letterFirst) =>
        SendingRules.LetterFirst(introduced, letterSent, withoutIntroduction).ShouldBe(letterFirst);

    [Fact]
    public void Invented_data_reaches_no_mailbox_unless_the_deployment_declares_its_mail_caught()
    {
        SendingRules.State("automatic", introductionSent: true, inventedData: true, mailCaught: false).ShouldBe(new SendingState("off", "automatic", SendingRules.NotCaught));
        SendingRules.State("automatic", true, inventedData: true, mailCaught: true).Mode.ShouldBe("automatic");
        SendingRules.MailMayLeave(inventedData: true, mailCaught: false).ShouldBeFalse("the introduction letter is held too");
        SendingRules.MailMayLeave(inventedData: false, mailCaught: false).ShouldBeTrue("real data: the transport decides");
    }

    [Theory]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    public async Task The_data_is_invented_when_the_deployment_says_so_or_the_parliament_data_holds_anything_synthetic(
        bool demoAllowed, bool synthetic, bool caught, bool mayLeave)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Demo:Allowed"] = demoAllowed ? "true" : "false",
            ["Email:Caught"] = caught ? "true" : "false",
        }).Build();
        var locks = new MailLocks(configuration, new Parliament(synthetic));
        (await locks.InventedDataAsync(CancellationToken.None)).ShouldBe(demoAllowed || synthetic);
        (await locks.MailMayLeaveAsync(CancellationToken.None)).ShouldBe(mayLeave);
    }

    private sealed class Parliament(bool synthetic) : IMpMailAddresses
    {
        public Task<IReadOnlyDictionary<long, string>> OfficialAddressesForSendingAsync(IReadOnlyCollection<long> seimasPersonIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<long, string>>(new Dictionary<long, string>());

        public Task<bool> HoldsInventedDataAsync(CancellationToken cancellationToken) => Task.FromResult(synthetic);
    }

    [Fact]
    public void A_lock_is_named_only_when_it_is_what_keeps_sending_off()
    {
        SendingRules.State("off", introductionSent: false, inventedData: true, mailCaught: false).Lock.ShouldBeNull("the setting itself says off");
    }

    [Theory]
    [InlineData("off", "dry-run")]
    [InlineData("automatic", "sent")]
    public void A_prepared_summary_goes_as_a_dry_run_while_sending_is_off_and_is_sent_otherwise(string mode, string status) =>
        SendingRules.GoneStatus(mode).ShouldBe(status);

    [Theory]
    [InlineData("prepared", true, true)]
    [InlineData("sent", true, true)]
    [InlineData("dry-run", true, false)]
    [InlineData("cancelled", true, false)]
    [InlineData("dropped", true, false)]
    [InlineData("prepared", false, true)]
    [InlineData("dry-run", false, true)]
    [InlineData("sent", false, true)]
    [InlineData("cancelled", false, false)]
    [InlineData("dropped", false, false)]
    public void A_prepared_and_a_sent_run_count_and_a_declined_or_dropped_one_never_does(string status, bool sendingOn, bool counts) =>
        SendingRules.Counts(status, sendingOn).ShouldBe(counts);

    [Fact]
    public void Only_an_email_that_went_or_would_go_counts_for_the_ceiling()
    {
        SendingRules.CountsForCeiling("sent", "sent", sendingOn: true).ShouldBeTrue();
        SendingRules.CountsForCeiling("sent", "queued", true).ShouldBeTrue();
        SendingRules.CountsForCeiling("sent", "introduced", true).ShouldBeTrue("the letter in its place is an email that week");
        SendingRules.CountsForCeiling("sent", "skipped-preference", true).ShouldBeFalse();
        SendingRules.CountsForCeiling("sent", "suppressed", true).ShouldBeFalse();
        SendingRules.CountsForCeiling("sent", "skipped-ceiling", true).ShouldBeFalse();
        SendingRules.CountsForCeiling("dry-run", "dry-run", sendingOn: true).ShouldBeFalse("earlier dry runs do not thin the first real summary");
        SendingRules.CountsForCeiling("dry-run", "dry-run", sendingOn: false).ShouldBeTrue("as before while sending is off");
    }

    [Fact]
    public void Mondays_summary_at_seven_vilnius_time_is_five_utc_in_winter() =>
        DigestRules.At(new DateOnly(2026, 11, 16), new TimeOnly(7, 0)).ShouldBe(Monday0700);

    [Theory]
    [InlineData("default", "weekly", true)]
    [InlineData("default", "before-vote", true)]
    [InlineData("default", "urgent", true)]
    [InlineData("default", "before-committee", true)]
    [InlineData("weekly", "before-committee", false)]
    [InlineData("before-vote", "before-committee", false)]
    [InlineData("stopped", "before-committee", false)]
    [InlineData("weekly", "weekly", true)]
    [InlineData("weekly", "before-vote", false)]
    [InlineData("weekly", "urgent", false)]
    [InlineData("before-vote", "weekly", false)]
    [InlineData("before-vote", "before-vote", true)]
    [InlineData("before-vote", "urgent", true)]
    [InlineData("stopped", "weekly", false)]
    [InlineData("stopped", "urgent", false)]
    [InlineData("stopped", "introduction", false)]
    [InlineData("weekly", "introduction", true)]
    public void The_mps_choice_lets_through_its_kinds_and_an_urgent_summary_counts_as_one_before_votes(string frequency, string kind, bool allowed) =>
        SendingRules.PreferenceAllows(frequency, kind).ShouldBe(allowed);

    [Fact]
    public void Recipients_are_never_a_suppressed_address_then_follow_the_choice_then_get_the_letter_first_then_the_ceiling()
    {
        SendingRules.DeliveryStatus(suppressed: true, "default", "weekly", introduced: false, alreadyThisWeek: 9, maxPerWeek: 2).ShouldBe("suppressed");
        SendingRules.DeliveryStatus(false, "before-vote", "weekly", introduced: true, 0, 2).ShouldBe("skipped-preference");
        SendingRules.DeliveryStatus(false, "default", "weekly", introduced: false, 0, 2).ShouldBe("introduced", "the letter in place of the first summary");
        SendingRules.DeliveryStatus(false, "default", "weekly", true, alreadyThisWeek: 2, maxPerWeek: 2).ShouldBe("skipped-ceiling");
        SendingRules.DeliveryStatus(false, "default", "urgent", true, alreadyThisWeek: 2, maxPerWeek: 2).ShouldBe("queued", "an urgent summary may exceed the ceiling by one");
        SendingRules.DeliveryStatus(false, "default", "urgent", true, alreadyThisWeek: 3, maxPerWeek: 2).ShouldBe("skipped-ceiling");
        SendingRules.DeliveryStatus(false, "default", "weekly", true, 1, 2).ShouldBe("queued");
    }

    [Fact]
    public void An_office_member_gets_a_copy_by_their_own_choice_and_ceiling_whatever_the_mp_chose_and_never_at_a_suppressed_address()
    {
        SendingRules.OfficeStatus(suppressed: true, "default", "weekly", alreadyThisWeek: 0, maxPerWeek: 2).ShouldBe("suppressed");
        SendingRules.OfficeStatus(false, "before-vote", "weekly", 0, 2).ShouldBe("skipped-preference", "the member's own choice");
        SendingRules.OfficeStatus(false, "stopped", "urgent", 0, 2).ShouldBe("skipped-preference");
        SendingRules.OfficeStatus(false, "weekly", "weekly", 1, 2).ShouldBe("queued");
        SendingRules.OfficeStatus(false, "default", "weekly", 2, 2).ShouldBe("skipped-ceiling", "the member's own ceiling");
        SendingRules.OfficeStatus(false, "default", "urgent", 2, 2).ShouldBe("queued", "an urgent summary may exceed it by one");
    }

    [Fact]
    public void An_extra_recipient_gets_a_copy_only_once_confirmed_only_of_what_the_mp_gets_and_never_at_a_suppressed_address()
    {
        SendingRules.ExtraStatus("queued", extraConfirmed: true, extraSuppressed: false).ShouldBe("queued");
        SendingRules.ExtraStatus("queued", extraConfirmed: false, extraSuppressed: false).ShouldBeNull("waiting for the official address");
        SendingRules.ExtraStatus("skipped-preference", true, false).ShouldBeNull();
        SendingRules.ExtraStatus("introduced", true, false).ShouldBeNull("the letter is the MP's own");
        SendingRules.ExtraStatus("queued", true, extraSuppressed: true).ShouldBe("suppressed");
    }

    [Fact]
    public void One_mps_email_lists_the_bills_their_committee_leads_then_the_planned_ones_by_date_then_by_participants()
    {
        static DigestItemInfo Item(string number, DateOnly? planned, int participants) =>
            new(number, number, null, planned, participants, 0, 0, 0, null, null, []);
        var monday = new DateOnly(2026, 11, 16);
        var items = new[]
        {
            Item("XVP-0001", null, 500),
            Item("XVP-0002", monday.AddDays(3), 10),
            Item("XVP-0003", monday.AddDays(1), 5),
            Item("XVP-0004", null, 900),
            Item("XVP-0005", null, 1),
        };

        SendingRules.OrderForMp(items, new HashSet<string>()).Select(i => i.BillNumber)
            .ShouldBe(["XVP-0003", "XVP-0002", "XVP-0004", "XVP-0001", "XVP-0005"], "no lead committee known: that group is empty");
        SendingRules.OrderForMp(items, new HashSet<string> { "XVP-0005" }).Select(i => i.BillNumber).First()
            .ShouldBe("XVP-0005", "a bill the MP's committee leads comes first");
    }

    [Fact]
    public void A_bill_there_only_for_its_committee_day_goes_only_to_that_committees_members()
    {
        static DigestItemInfo Item(string number, DigestItemCommittee? committee) =>
            new(number, number, null, null, 10, 0, 0, 0, null, null, [], Committee: committee);
        var day = new DateOnly(2026, 12, 9);
        var items = new[]
        {
            Item("XVP-0001", null),
            Item("XVP-0002", new("biudzeto-ir-finansu-komitetas", "Biudžeto ir finansų komitetas", day, null, Only: true)),
            Item("XVP-0003", new("socialiniu-reikalu-ir-darbo-komitetas", "Socialinių reikalų ir darbo komitetas", day, null, Only: false)),
        };

        var nothing = new HashSet<string>();
        SendingRules.ItemsForMp(items, nothing, nothing).Select(i => i.BillNumber).ShouldBe(["XVP-0001", "XVP-0003"]);
        var budget = new HashSet<string> { "biudzeto-ir-finansu-komitetas" };
        SendingRules.ItemsForMp(items, budget, nothing).Select(i => i.BillNumber).ShouldBe(["XVP-0001", "XVP-0002", "XVP-0003"]);
        SendingRules.ItemsForMp(items, budget, new HashSet<string> { "XVP-0002" }).Select(i => i.BillNumber)
            .ShouldBe(["XVP-0001", "XVP-0003"], "a member who had it on Monday does not get it again");
    }

    [Theory]
    [InlineData("queued", false)]
    [InlineData("sent", false)] // the mail server took it
    [InlineData("dry-run", false)]
    [InlineData("introduced", true)] // the letter went in its place
    [InlineData("failed", true)] // given up, so nothing reached them
    [InlineData(null, true)] // not among its recipients
    [InlineData("skipped-preference", false)]
    [InlineData("skipped-ceiling", false)]
    [InlineData("suppressed", false)]
    [InlineData("bounced", false)] // the address refuses the next one too
    public void An_mp_missed_mondays_summary_when_they_were_no_recipient_got_the_letter_in_its_place_or_its_sending_was_given_up(string? delivery, bool missed) =>
        SendingRules.MissedSummary(delivery).ShouldBe(missed);

    [Theory]
    [InlineData("padejeja@pavyzdys.test", true)]
    [InlineData("  padejeja@pavyzdys.test ", true)]
    [InlineData("padejeja", false)]
    [InlineData("pa dejeja@pavyzdys.test", false)]
    [InlineData("a@b@pavyzdys.test", false)]
    [InlineData("padejeja@localhost", false)]
    [InlineData("", false)]
    public void The_extra_recipient_is_one_plain_address(string address, bool valid) => SendingRules.IsAddress(address).ShouldBe(valid);

    [Fact]
    public void Declining_a_summary_needs_a_statement_of_twenty_characters() =>
        SendingRules.CancelStatementMinimum.ShouldBe(20);

    [Fact]
    public void A_permanent_refusal_is_a_5xx_answer_to_the_recipient_and_nothing_else()
    {
        var mailbox = new MimeKit.MailboxAddress("", "pavyzdys.laima.uosyte@lrs.lt");
        Lt2.Notifications.Outbox.OutboxDispatcher.PermanentRefusal(new MailKit.Net.Smtp.SmtpCommandException(
            MailKit.Net.Smtp.SmtpErrorCode.RecipientNotAccepted, MailKit.Net.Smtp.SmtpStatusCode.MailboxUnavailable, mailbox, "550 no such user")).ShouldBeTrue();
        Lt2.Notifications.Outbox.OutboxDispatcher.PermanentRefusal(new MailKit.Net.Smtp.SmtpCommandException(
            MailKit.Net.Smtp.SmtpErrorCode.RecipientNotAccepted, MailKit.Net.Smtp.SmtpStatusCode.MailboxBusy, mailbox, "450 try later")).ShouldBeFalse("a temporary refusal is retried");
        Lt2.Notifications.Outbox.OutboxDispatcher.PermanentRefusal(new MailKit.Net.Smtp.SmtpCommandException(
            MailKit.Net.Smtp.SmtpErrorCode.SenderNotAccepted, MailKit.Net.Smtp.SmtpStatusCode.MailboxUnavailable, mailbox, "550 sender")).ShouldBeFalse("our own sender refused is not the MP's address");
        Lt2.Notifications.Outbox.OutboxDispatcher.PermanentRefusal(new IOException("connection reset")).ShouldBeFalse();
    }

    [Fact]
    public void A_link_token_is_derived_the_same_way_every_time_and_a_new_generation_or_another_key_gives_another()
    {
        static MailKeys Keys(string key) => new(new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [MailKeys.ConfigurationKey] = key }).Build());
        var keys = Keys("one-key");
        var token = keys.DerivedToken(99000006, "preferences", 0);
        token.Length.ShouldBe(43, "32 bytes, URL-safe");
        MailKeys.LooksLikeToken(token).ShouldBeTrue();
        keys.DerivedToken(99000006, "preferences", 0).ShouldBe(token);
        keys.DerivedToken(99000006, "preferences", 1).ShouldNotBe(token);
        keys.DerivedToken(99000007, "preferences", 0).ShouldNotBe(token);
        keys.DerivedToken(99000006, "extra-stop", 0).ShouldNotBe(token);
        Keys("another-key").DerivedToken(99000006, "preferences", 0).ShouldNotBe(token);
        MailKeys.TokenHash(token).ShouldNotContain(token);
        keys.AddressHash(" Pavyzdys.Laima.Uosyte@LRS.lt ").ShouldBe(keys.AddressHash("pavyzdys.laima.uosyte@lrs.lt"), "compared without case and spaces");
        keys.AddressHash("pavyzdys.laima.uosyte@lrs.lt").ShouldNotContain("uosyte");
        MailKeys.LooksLikeToken("not a token").ShouldBeFalse();
    }
}
