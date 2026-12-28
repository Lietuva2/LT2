using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Lt2.Identity.Infrastructure;
using Lt2.Notifications;
using Lt2.Notifications.Alerts;
using Lt2.Parliament.Import;

namespace Lt2.UnitTests;

/// <summary>Design 9.4: when each of the site's alerts is raised, repeated and over.</summary>
public sealed class AlertRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_alert_is_told_when_raised_once_a_day_while_it_lasts_and_when_it_is_over()
    {
        var alert = new Alert { Kind = "import-late" };
        AlertRules.Take(alert, "clear", null, Now).ShouldBeNull();
        AlertRules.Take(alert, "raised", "Sena.", Now.AddMinutes(5)).ShouldBe("raised");
        (alert.State, alert.Since, alert.Detail).ShouldBe(("raised", Now.AddMinutes(5), "Sena."));

        AlertRules.Take(alert, "raised", "Senesnė.", Now.AddMinutes(10)).ShouldBeNull();
        alert.Detail.ShouldBe("Senesnė.");
        AlertRules.Take(alert, "raised", "Sena.", Now.AddHours(24)).ShouldBeNull();
        AlertRules.Take(alert, "raised", "Sena.", Now.AddMinutes(5).AddHours(24)).ShouldBe("still");
        AlertRules.Take(alert, "raised", "Sena.", Now.AddMinutes(10).AddHours(24)).ShouldBeNull();

        var calm = Now.AddHours(30);
        AlertRules.Take(alert, "clear", null, calm).ShouldBeNull();
        AlertRules.Take(alert, "clear", null, calm.AddMinutes(29)).ShouldBeNull();
        alert.State.ShouldBe("raised");
        AlertRules.Take(alert, "clear", null, calm.AddMinutes(30)).ShouldBe("over");
        (alert.State, alert.Since, alert.Detail, alert.ToldAt).ShouldBe(("clear", calm, null, null));
        AlertRules.Take(alert, "clear", null, calm.AddMinutes(35)).ShouldBeNull();
    }

    [Fact]
    public void One_that_comes_and_goes_within_half_an_hour_is_one_alert()
    {
        var alert = new Alert();
        AlertRules.Take(alert, "raised", "A.", Now).ShouldBe("raised");
        AlertRules.Take(alert, "clear", null, Now.AddMinutes(5)).ShouldBeNull();
        AlertRules.Take(alert, "raised", "A.", Now.AddMinutes(25)).ShouldBeNull();
        AlertRules.Take(alert, "clear", null, Now.AddMinutes(30)).ShouldBeNull();
        AlertRules.Take(alert, "clear", null, Now.AddMinutes(55)).ShouldBeNull();
        AlertRules.Take(alert, "clear", null, Now.AddMinutes(60)).ShouldBe("over");
        alert.Since.ShouldBe(Now.AddMinutes(30));
    }

    [Fact]
    public void What_cannot_be_checked_neither_raises_an_alert_nor_ends_one()
    {
        var alert = new Alert();
        AlertRules.Take(alert, "unknown", null, Now).ShouldBeNull();
        (alert.State, alert.Since).ShouldBe(("unknown", Now));
        AlertRules.Take(alert, "raised", "A.", Now.AddMinutes(5)).ShouldBe("raised");
        AlertRules.Take(alert, "unknown", null, Now.AddHours(5)).ShouldBeNull();
        (alert.State, alert.Detail, alert.CheckedAt).ShouldBe(("raised", "A.", Now.AddHours(5)));
    }

    [Fact]
    public void What_is_switched_off_ends_an_alert_as_a_good_reading_does()
    {
        var alert = new Alert();
        AlertRules.Take(alert, "raised", "A.", Now).ShouldBe("raised");
        AlertRules.Take(alert, "off", null, Now.AddMinutes(5)).ShouldBeNull();
        AlertRules.Take(alert, "off", null, Now.AddMinutes(35)).ShouldBe("over");
        (alert.State, alert.Since, alert.Detail).ShouldBe(("off", Now.AddMinutes(5), null));
        AlertRules.Take(alert, "off", null, Now.AddMinutes(40)).ShouldBeNull();
    }

    [Theory]
    [InlineData(2, 2, false)] // two bad addresses say nothing of the sending
    [InlineData(3, 137, false)] // 2.1 % of 140
    [InlineData(7, 133, true)] // 5 % of 140
    [InlineData(3, 0, true)]
    [InlineData(0, 0, false)]
    public void Many_bounce_when_at_least_three_and_five_percent_of_a_day_came_back(long bounced, long sent, bool many) =>
        AlertRules.ManyBounce(bounced, sent).ShouldBe(many);

    [Fact]
    public void Agendas_fail_after_three_failed_runs_in_a_row_of_either_reader()
    {
        Pulse Failing(int failures, int hoursAgo) => new() { Failures = failures, FailingSince = Now.AddHours(-hoursAgo) };

        AlertRules.FailingSince([]).ShouldBeNull();
        AlertRules.FailingSince([new Pulse { GoodAt = Now }, Failing(2, 9)]).ShouldBeNull();
        AlertRules.FailingSince([new Pulse { GoodAt = Now }, Failing(3, 2)]).ShouldBe(Now.AddHours(-2));
        AlertRules.FailingSince([Failing(8, 7), Failing(3, 2)]).ShouldBe(Now.AddHours(-7));
    }

    [Theory]
    [InlineData(26, false)]
    [InlineData(27, true)]
    public void A_backup_is_missed_when_none_was_reported_for_more_than_26_hours(int hoursAgo, bool late) =>
        AlertRules.BackupIsLate(Now.AddHours(-hoursAgo), Now).ShouldBe(late);

    [Theory]
    [InlineData(30, false)]
    [InlineData(10, false)]
    [InlineData(9, true)]
    [InlineData(-1, true)]
    public void A_certificate_ends_soon_when_less_than_ten_days_are_left(int days, bool soon) =>
        AlertRules.EndsSoon(Now.AddDays(days), Now).ShouldBe(soon);

    [Theory]
    [InlineData("https://lietuva2.lt", true)]
    [InlineData("https://lt2.localhost:8443", false)]
    [InlineData("https://127.0.0.1", false)]
    [InlineData("http://lietuva2.lt", false)]
    public void Only_a_public_address_has_a_certificate_to_watch(string address, bool isPublic) =>
        SiteCertificate.IsPublic(new Uri(address)).ShouldBe(isPublic);

    /// <summary>The date is read from a real TLS handshake, which is refused: the server never gets a connection to talk over.</summary>
    [Fact]
    public async Task The_certificates_end_is_read_from_the_address_and_the_connection_refused()
    {
        var endsAt = new DateTimeOffset(2027, 1, 3, 12, 0, 0, TimeSpan.Zero);
        using var key = RSA.Create(2048);
        using var made = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(endsAt.AddDays(-90), endsAt);
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
            await using var tls = new SslStream(client.GetStream());
            try
            {
                await tls.AuthenticateAsServerAsync(certificate);
                return await tls.ReadAsync(new byte[1], TestContext.Current.CancellationToken);
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException)
            {
                return 0;
            }
        }, TestContext.Current.CancellationToken);

        var address = new Uri($"https://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}");
        (await SiteCertificate.ReadAsync(address, TestContext.Current.CancellationToken)).ShouldBe(endsAt);
        (await serving).ShouldBe(0, "nothing was sent");
    }

    [Fact]
    public void The_Seimas_data_is_late_when_no_import_succeeded_for_more_than_six_hours()
    {
        ImportAlertRules.State(null, null, Now).ShouldBe("unknown");
        ImportAlertRules.State(null, Now.AddHours(-1), Now).ShouldBe("unknown");
        ImportAlertRules.State(null, Now.AddHours(-7), Now).ShouldBe("raised");
        ImportAlertRules.State(Now.AddHours(-6), Now.AddDays(-9), Now).ShouldBe("clear");
        ImportAlertRules.State(Now.AddHours(-7), Now.AddDays(-9), Now).ShouldBe("raised");
    }

    [Theory]
    [InlineData(49, 0, false)]
    [InlineData(50, 0, true)]
    [InlineData(59, 280, false)] // 20 a day is usual
    [InlineData(60, 280, true)]
    public void Registrations_jump_when_a_day_has_fifty_and_three_times_the_usual(int lastDay, int inTwoWeeks, bool jumped) =>
        RegistrationAlertRules.Jumped(lastDay, inTwoWeeks).ShouldBe(jumped);

    [Fact]
    public void A_receivers_alerts_are_kept_once_each_in_the_pages_order_and_an_unknown_one_is_refused()
    {
        AlertRules.Chosen(["registrations", "emails-stopped", "registrations"]).ShouldBe(["emails-stopped", "registrations"]);
        AlertRules.Chosen([]).ShouldBe([]);
        AlertRules.Chosen(["emails-stopped", "other"]).ShouldBeNull();
    }

    [Fact]
    public void The_names_of_what_reports_its_runs_are_fixed() =>
        new[] { Pulse.Outbox, PulseNames.AgendaWatch, PulseNames.AgendaDocuments, PulseNames.Backup }
            .ShouldBe(["outbox", "agenda-watch", "agenda-documents", "backup"]);
}
