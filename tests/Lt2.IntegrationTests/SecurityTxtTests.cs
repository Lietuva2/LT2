using System.Net;
using Lt2.IntegrationTests.Infrastructure;

namespace Lt2.IntegrationTests;

/// <summary>Design 6.7: <c>/.well-known/security.txt</c> (RFC 9116) exists only when <c>Site:SecurityContact</c> is set.</summary>
public sealed class SecurityTxtTests(DatabaseFixture database) : ApiTest(database)
{
    private const string Path = "/.well-known/security.txt";

    [Fact]
    public async Task Without_a_security_contact_there_is_no_file()
    {
        using var browser = NewBrowser();
        using var response = await browser.Client.GetAsync(Path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task With_a_security_contact_the_file_has_the_fields_of_RFC_9116()
    {
        using var browser = SiteHost.NewBrowser();
        var before = DateTimeOffset.UtcNow;
        using var response = await browser.Client.GetAsync(Path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
        response.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        var lines = (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines[0].ShouldBe("Contact: mailto:sauga@lt2.test");
        lines[2].ShouldBe("Preferred-Languages: lt, en");
        lines[3].ShouldBe("Canonical: https://lt2.test/.well-known/security.txt");
        lines[1].ShouldStartWith("Expires: ");
        var expires = DateTimeOffset.Parse(lines[1]["Expires: ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        expires.ShouldBeInRange(before.AddDays(180).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(180).AddMinutes(1));
        lines[1].ShouldEndWith("Z");
    }
}
