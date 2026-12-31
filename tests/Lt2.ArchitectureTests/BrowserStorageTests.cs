using System.Text.RegularExpressions;
using Lt2.Api.Contracts.Me;
using Lt2.Web.Client;
using Lt2.Web.Client.Components;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 8.22.1: nothing that is not strictly necessary is kept in the browser, and the privacy notice lists it all. The
/// end-to-end storage test reads the browser; this one reads the code, so a script that starts storing something fails before
/// any browser runs: only the theme's two scripts (with <see cref="BrowserKeys.Theme"/>) and the offer to install the site (<see cref="BrowserKeys.InstallOffer"/>) touch local storage, only the script that
/// takes what a link carries after the <c>#</c>, the sign-in steps, which read and remove it, and the page confirming one's identity was started from (<see cref="IdentityOrigin"/>) touch session storage (with
/// <see cref="BrowserKeys.Landing"/> and <see cref="BrowserKeys.InvitationCode"/>), and no script writes a cookie.
/// </summary>
public sealed partial class BrowserStorageTests
{
    private static readonly DirectoryInfo Root = Lt2.Tests.Repository.Root;

    [GeneratedRegex(@"\b(localStorage|sessionStorage|document\.cookie|indexedDB|caches\.open)\b")]
    private static partial Regex Storage();

    private static IEnumerable<FileInfo> Sources() =>
        new[] { Path.Combine(Root.FullName, "src", "Lt2.Web"), Path.Combine(Root.FullName, "src", "Lt2.Web.Client") }
            .SelectMany(dir => new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
            .Where(f => f.Extension is ".js" or ".razor" or ".cs")
            .Where(f => !f.FullName.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.FullName.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    public void Only_the_theme_scripts_the_install_offer_the_invitation_script_and_the_pages_that_lead_back_use_the_browsers_storage()
    {
        var users = Sources().Where(f => Storage().IsMatch(StripComments(File.ReadAllText(f.FullName)))).Select(f => f.Name).Order(StringComparer.Ordinal).ToList();
        users.ShouldBe(["IdentityOrigin.cs", "SignInFlow.razor", "lt2-install.js", "lt2-invitation.js", "lt2-theme-blazor.js", "lt2-theme.js"]);
    }

    /// <summary>
    /// Design 6.9, 8.11.5: the script that takes an invitation code and the page to come back to from after the <c>#</c> on any page
    /// keeps them under the keys the inventory lists for them, in session storage only, and nothing else.
    /// </summary>
    [Fact]
    public void The_invitation_script_keeps_only_the_invitation_code_and_the_landing_page_in_session_storage()
    {
        var script = StripComments(File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web", "wwwroot", "js", "lt2-invitation.js")));
        Regex.Matches(script, @"'(lt2[^']*)'").Select(m => m.Groups[1].Value).Distinct().ShouldBe([BrowserKeys.InvitationCode, BrowserKeys.Landing]);
        Regex.Matches(script, @"\b(localStorage|sessionStorage|document\.cookie|indexedDB|caches\.open)\b").Select(m => m.Value).Distinct().ShouldBe(["sessionStorage"]);
        Regex.Matches(script, @"sessionStorage\.(\w+)").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ShouldBe(["getItem", "setItem"]);
    }

    [Fact]
    public void The_theme_scripts_keep_only_the_theme_key()
    {
        foreach (var name in new[] { "lt2-theme.js", "lt2-theme-blazor.js" })
        {
            var script = File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web", "wwwroot", "js", name));
            Regex.Matches(script, @"'(lt2[^']*)'").Select(m => m.Groups[1].Value).Distinct().ShouldBe([BrowserKeys.Theme], name);
            script.ShouldNotContain("sessionStorage");
        }
    }

    /// <summary>Design 8.34.3: that the offer was closed, and nothing else; the script asks the site and others nothing.</summary>
    [Fact]
    public void The_install_script_keeps_only_that_its_offer_was_closed()
    {
        var script = StripComments(File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web", "wwwroot", "js", "lt2-install.js")));
        Regex.Match(script, @"KEY = '([^']*)'").Groups[1].Value.ShouldBe(BrowserKeys.InstallOffer);
        Regex.Matches(script, @"(localStorage|sessionStorage)\.\w+\([^)]*\)").Select(m => m.Value)
            .ShouldBe(["localStorage.getItem(KEY)", "localStorage.setItem(KEY, 'closed')"]);
        Regex.IsMatch(script, @"\b(fetch|XMLHttpRequest|WebSocket|sendBeacon|import)\b").ShouldBeFalse();
    }

    [Fact]
    public void The_sign_in_steps_only_read_and_remove_the_landing_page_and_the_invitation_code()
    {
        var form = File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web.Client", "Components", "SignInFlow.razor"));
        form.ShouldContain("LandingKey = BrowserKeys.Landing");
        form.ShouldContain("CodeKey = BrowserKeys.InvitationCode");
        form.ShouldNotContain("localStorage");
        form.ShouldNotContain("setItem", Case.Sensitive, "a code typed into the form is sent, not kept");
    }

    /// <summary>Kept only with the mark that tells it from a sign-in's; the script leaves it in the address of the page that link leads to.</summary>
    [Fact]
    public void Confirming_ones_identity_keeps_only_the_page_to_go_back_to()
    {
        var origin = File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web.Client", "Components", "IdentityOrigin.cs"));
        Regex.Matches(origin, @"sessionStorage\.\w+"", ([\w.]+)").Select(m => m.Groups[1].Value).Distinct().ShouldBe(["BrowserKeys.Landing"]);
        Regex.Matches(origin, @"sessionStorage\.setItem"", ([^)]+)\)").ShouldHaveSingleItem().Groups[1].Value.ShouldBe("BrowserKeys.Landing, Mark + from");
        origin.ShouldNotContain("localStorage");
        LandingPath.Accept(IdentityOrigin.Mark + "/seimas/XVP-0412").ShouldBeNull("signing in does not go there");

        File.ReadAllText(Path.Combine(Root.FullName, "src", "Lt2.Web", "wwwroot", "js", "lt2-invitation.js"))
            .ShouldContain($"CONFIRMING = '{IdentityRoutes.AccountPart.Split('#')[0]}'");
    }

    [Fact]
    public void The_frameworks_key_names_the_client_assembly() =>
        BrowserKeys.FrameworkResourceHash.ShouldBe("blazor-resource-hash:" + typeof(BrowserKeys).Assembly.GetName().Name);

    /// <summary>Comments explain storage; only code counts.</summary>
    private static string StripComments(string text) =>
        Regex.Replace(Regex.Replace(Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline), @"@\*.*?\*@", "", RegexOptions.Singleline), @"//[^\n]*", "");
}
