using Lt2.Notifications.Outbox;
using Lt2.Notifications.Transports;
using Shouldly;

namespace Lt2.UnitTests;

/// <summary>Design 9.4: when sending email counts as stopped.</summary>
public sealed class OutboxAlertRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Ago(double minutes) => Now.AddMinutes(-minutes);

    private static IReadOnlyList<string> Of(params StreamState[] streams) => OutboxAlertRules.Stopped(Now, Ago(0.5), streams, 0);

    [Fact]
    public void Nothing_waiting_and_a_worker_at_work_is_no_alert() =>
        Of(new StreamState("codes", null, Ago(600), false), new StreamState("notices", null, null, false), new StreamState("mp", null, null, true)).ShouldBeEmpty();

    [Theory]
    [InlineData(4.9, false)]
    [InlineData(5, true)]
    public void A_worker_silent_for_five_minutes_is_an_alert_even_with_nothing_waiting(double minutes, bool alert) =>
        OutboxAlertRules.Stopped(Now, Ago(minutes), [], 0).Contains("worker").ShouldBe(alert);

    [Fact]
    public void A_worker_never_seen_is_an_alert() => OutboxAlertRules.Stopped(Now, null, [], 0).ShouldBe(["worker"]);

    [Theory]
    [InlineData(2.9, false)]
    [InlineData(3, true)]
    public void A_code_waiting_three_minutes_is_an_alert(double minutes, bool alert) =>
        Of(new StreamState("codes", Ago(minutes), null, false)).Contains("codes").ShouldBe(alert);

    [Fact]
    public void Other_codes_going_or_a_ceiling_reached_do_not_excuse_a_waiting_code() =>
        Of(new StreamState("codes", Ago(4), Ago(0), true)).ShouldBe(["codes"]);

    [Fact]
    public void One_pause_for_an_unreachable_mail_server_is_shorter_than_a_code_may_wait_and_a_refusal_s_pause_is_longer()
    {
        SmtpRefusals.UnreachablePause.ShouldBeLessThan(OutboxAlertRules.CodeWait);
        SmtpRefusals.StreamPause.ShouldBeGreaterThan(OutboxAlertRules.StandStill, "a stream refused for an hour is told of within it");
        OutboxDispatcher.PulseEvery.ShouldBeLessThan(OutboxAlertRules.WorkerSilence / 2);
    }

    [Theory]
    [InlineData("notices", 29, false)]
    [InlineData("notices", 30, true)]
    [InlineData("mp", 30, true)]
    public void Notices_and_mp_emails_waiting_thirty_minutes_with_none_sent_are_an_alert(string stream, double minutes, bool alert) =>
        Of(new StreamState(stream, Ago(minutes), Ago(300), false)).Contains(stream).ShouldBe(alert);

    [Fact]
    public void A_long_batch_that_is_still_going_is_no_alert() =>
        Of(new StreamState("notices", Ago(180), Ago(1), false)).ShouldBeEmpty();

    [Fact]
    public void A_stream_at_its_daily_ceiling_waits_on_purpose_until_an_email_has_waited_a_whole_day()
    {
        Of(new StreamState("notices", Ago(23 * 60), Ago(20 * 60), true)).ShouldBeEmpty();
        Of(new StreamState("notices", Ago(24 * 60), Ago(1), true)).ShouldBe(["notices"]);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Five_emails_given_up_in_a_day_are_an_alert(long gaveUp, bool alert) =>
        OutboxAlertRules.Stopped(Now, Ago(0), [], gaveUp).Contains("failed").ShouldBe(alert);

    [Fact]
    public void Everything_that_has_stopped_is_named_the_worker_first() =>
        OutboxAlertRules.Stopped(
                Now, null, [new("codes", Ago(10), null, false), new("notices", Ago(60), null, false), new("mp", Ago(60), null, false)], 7)
            .ShouldBe(["worker", "codes", "notices", "mp", "failed"]);
}
