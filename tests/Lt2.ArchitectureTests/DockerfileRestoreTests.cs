using System.Xml.Linq;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Pull requests do not build the images (only the hand-started end-to-end job and a deploy do), and deploy/Dockerfile lists the
/// projects of its restore layer by hand: a project the web, worker or migrator comes to reference without its line there fails only when the images are built
/// for a deploy. This test holds the list to the hosts' project references.
/// </summary>
public sealed class DockerfileRestoreTests
{
    private static readonly string[] Hosts = ["src/Lt2.Web/Lt2.Web.csproj", "src/Lt2.Worker/Lt2.Worker.csproj", "src/Lt2.Migrator/Lt2.Migrator.csproj"];

    [Fact]
    public void Every_project_the_images_build_has_its_project_file_and_lock_file_copied_before_the_restore()
    {
        var restoreLayer = File.ReadLines(Path.Combine(Root, "deploy", "Dockerfile"))
            .TakeWhile(line => !line.StartsWith("RUN dotnet restore", StringComparison.Ordinal))
            .Where(line => line.StartsWith("COPY ", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList())
            .ToList();
        restoreLayer.ShouldNotBeEmpty("the Dockerfile copies the project files before its first restore");

        var projects = Closure();
        projects.ShouldContain("src/Modules/Lt2.Identity/Lt2.Identity.csproj", "the walk follows the hosts' references");
        var missing = projects
            .Where(project =>
            {
                var folder = project[..(project.LastIndexOf('/') + 1)];
                return !restoreLayer.Any(words =>
                    words.Contains(project) && words.Contains(folder + "packages.lock.json") && words[^1] == folder);
            })
            .ToList();
        missing.ShouldBeEmpty("each needs a line \"COPY <folder>/<name>.csproj <folder>/packages.lock.json <folder>/\" in deploy/Dockerfile's restore layer");
    }

    [Fact]
    public void Every_project_the_images_build_is_in_the_solution()
    {
        var solution = File.ReadAllText(Path.Combine(Root, "LT2.sln")).Replace('\\', '/');
        Closure().Where(project => !solution.Contains(project, StringComparison.Ordinal)).ToList().ShouldBeEmpty();
    }

    /// <summary>The hosts and every project they reference, directly or not, as paths from the repository's root with '/'.</summary>
    private static SortedSet<string> Closure()
    {
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(Hosts);
        while (queue.TryDequeue(out var project))
        {
            if (!seen.Add(project))
            {
                continue;
            }

            var path = Path.Combine(Root, project);
            File.Exists(path).ShouldBeTrue(project);
            var folder = Path.GetDirectoryName(path)!;
            foreach (var reference in XDocument.Load(path).Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value;
                if (string.IsNullOrEmpty(include))
                {
                    continue;
                }

                var full = Path.GetFullPath(Path.Combine(folder, include.Replace('\\', Path.DirectorySeparatorChar)));
                queue.Enqueue(Path.GetRelativePath(Root, full).Replace('\\', '/'));
            }
        }

        return seen;
    }

    private static string Root { get; } = Lt2.Tests.Repository.RootPath;
}
