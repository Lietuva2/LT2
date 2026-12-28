using System.Net;
using System.Text.RegularExpressions;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>The sign-in page's own form (design 6.2), posted as a browser does before WebAssembly has come.</summary>
public static partial class SignInFormSteps
{
    /// <summary>Reads the page and posts its form with the address; the proof of work is solved unless one is given.</summary>
    public static async Task<HttpResponseMessage> PostSignInFormAsync(this TestBrowser browser, string email, string? invitation = null, string? botCheck = null)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var html = await browser.Client.GetStringAsync(new Uri("/prisijungti", UriKind.Relative));
        return await browser.Client.PostAsync(new Uri("/prisijungti", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "sign-in",
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(Antiforgery().Match(html).Groups[1].Value),
            ["Form.Email"] = email,
            ["Form.InvitationCode"] = invitation ?? "",
            ["Form.BotCheck"] = botCheck ?? await browser.SolveAsync(),
        }));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex Antiforgery();
}
