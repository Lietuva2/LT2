using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 8.34: the scripts of phone notifications are the site's own, write to no storage and load nothing from elsewhere; the
/// service worker answers no page's request; the manifest and its pictures are shipped; the key is a secret of the web and the
/// worker, made by the secrets script and never a value in the repository.
/// </summary>
public sealed class PushScriptTests
{
    private static readonly DirectoryInfo Root = Lt2.Tests.Repository.Root;

    private static string Script(params string[] path) =>
        Regex.Replace(Regex.Replace(File.ReadAllText(Path.Combine([Root.FullName, "src", .. path])), @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");

    private static string Page() => Script("Lt2.Web.Client", "wwwroot", "js", "lt2-push.js");

    private static string Worker() => Script("Lt2.Web", "wwwroot", "push-worker.js");

    [Fact]
    public void They_write_to_no_storage_load_nothing_and_send_nothing()
    {
        foreach (var script in new[] { Page(), Worker() })
        {
            script.ShouldNotContain("://");
            Regex.IsMatch(script, @"\b(localStorage|sessionStorage|document\.cookie|indexedDB|caches|fetch|importScripts|XMLHttpRequest|WebSocket|sendBeacon|eval|new Function)\b").ShouldBeFalse();
            Regex.IsMatch(script, @"\bimport\s*\(").ShouldBeFalse();
        }
    }

    [Fact]
    public void The_service_worker_only_shows_notifications_and_opens_their_page()
    {
        Regex.Matches(Worker(), @"addEventListener\(""(\w+)""").Select(m => m.Groups[1].Value).ShouldBe(["push", "notificationclick"]);
        Worker().ShouldContain("page.origin === self.location.origin");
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
