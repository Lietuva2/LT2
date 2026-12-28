using System.Text.Json;
using System.Text.RegularExpressions;
using Lt2.Api.Contracts;
using Lt2.Api.Contracts.Follows;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 8.34: the scripts of phone notifications are the site's own, write to no storage and load nothing from elsewhere; the
/// service worker answers no page's request and asks the site only for what a new address of its browser needs; the manifest and its
/// pictures are shipped; the key is a secret of the web and the worker, made by the secrets script and never a value in the repository.
/// </summary>
public sealed class PushScriptTests
{
    private static readonly DirectoryInfo Root = Lt2.Tests.Repository.Root;

    private static string Script(params string[] path) =>
        Regex.Replace(Regex.Replace(File.ReadAllText(Path.Combine([Root.FullName, "src", .. path])), @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");

    private static string Page() => Script("Lt2.Web.Client", "wwwroot", "js", "lt2-push.js");

    private static string Worker() => Script("Lt2.Web", "wwwroot", "push-worker.js");

    [Fact]
    public void They_write_to_no_storage_and_load_nothing()
    {
        foreach (var script in new[] { Page(), Worker() })
        {
            script.ShouldNotContain("://");
            Regex.IsMatch(script, @"\b(localStorage|sessionStorage|document\.cookie|indexedDB|caches|importScripts|XMLHttpRequest|WebSocket|sendBeacon|eval|new Function)\b").ShouldBeFalse();
            Regex.IsMatch(script, @"\bimport\s*\(").ShouldBeFalse();
        }
    }

    [Fact]
    public void The_service_worker_only_shows_notifications_opens_their_page_and_tells_the_site_its_new_address()
    {
        Regex.Matches(Worker(), @"addEventListener\(""(\w+)""").Select(m => m.Groups[1].Value).ShouldBe(["push", "notificationclick", "pushsubscriptionchange"]);
        Regex.Count(Page(), @"\bfetch\b").ShouldBe(0);
        Regex.Count(Worker(), @"\bfetch\b").ShouldBe(3);
        Regex.Matches(Worker(), @"\bfetch\(""([^""]+)""").Select(m => m.Groups[1].Value)
            .ShouldBe([PhoneNoticeRoutes.Mine, ApiRoutes.Auth.Antiforgery, PhoneNoticeRoutes.Devices]);
        Worker().ShouldContain($"\"{ApiHeaders.Antiforgery}\": token");
        Worker().ShouldContain("page.origin === self.location.origin");

        // Without its old address the site cannot tell whether the device was removed meanwhile (design 8.34.3), so it is not told.
        Worker().ShouldMatch(@"""pushsubscriptionchange"", \(event\) => \{\s*if \(!event\.oldSubscription\) return;");
    }

    [Fact]
    public void The_page_registers_the_worker_the_privacy_notice_lists() =>
        Regex.Matches(Page(), @"WORKER = ""([^""]+)""").Select(m => m.Groups[1].Value).ShouldBe([Lt2.Web.Client.BrowserKeys.PushWorker]);

    [Fact]
    public void The_manifest_names_pictures_that_are_shipped()
    {
        var web = Path.Combine(Root.FullName, "src", "Lt2.Web", "wwwroot");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(web, "manifest.webmanifest")));
        manifest.RootElement.GetProperty("display").GetString().ShouldBe("standalone", "an iPhone shows a site's notifications only for such a one");
        var pictures = manifest.RootElement.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("src").GetString()!).ToList();
        pictures.AddRange(Regex.Matches(Worker(), @"/img/app/[\w.-]+").Select(m => m.Value));
        pictures.ShouldNotBeEmpty();
        pictures.ShouldAllBe(p => File.Exists(web + p));
    }

    [Fact]
    public void The_key_is_a_secret_of_the_web_and_the_worker()
    {
        var compose = File.ReadAllText(Path.Combine(Root.FullName, "deploy", "compose.yaml"));
        Regex.Count(compose, @"source: push_private_key\s+target: Push__PrivateKey").ShouldBe(2);
        File.ReadAllText(Path.Combine(Root.FullName, "deploy", "init-secrets.py")).ShouldContain("\"push_private_key\": 32");
        foreach (var settings in Directory.EnumerateFiles(Path.Combine(Root.FullName, "src"), "appsettings*.json", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            File.ReadAllText(settings).ShouldNotContain("PrivateKey");
        }
    }
}
