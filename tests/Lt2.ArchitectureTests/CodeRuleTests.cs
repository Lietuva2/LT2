using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Lt2.ArchitectureTests;

/// <summary>
/// AGENTS.md's code rules that the compiled code can show: the clock comes from <see cref="TimeProvider"/> (times in
/// <c>Europe/Vilnius</c> through <c>VilniusTime</c>), an HTTP request leaves only through the client factory, where the
/// allowlist applies (design 6.4), and the stack leaves out what it leaves out on purpose. The calls are read from the IL of
/// every Lt2 assembly, so a comment or a string that names them does not count and generated code does.
/// </summary>
public sealed class CodeRuleTests
{
    private static readonly string Root = RepositoryRoot();

    /// <summary>Every product assembly beside the tests: the hosts, the modules and the libraries they share.</summary>
    private static readonly AssemblyDefinition[] Product = Directory.EnumerateFiles(AppContext.BaseDirectory, "Lt2.*.dll")
        .Where(f => !Path.GetFileName(f).StartsWith("Lt2.ArchitectureTests", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .Select(f => AssemblyDefinition.ReadAssembly(f))
        .ToArray();

    [Fact]
    public void The_product_assemblies_are_found()
    {
        var names = Product.Select(a => a.Name.Name).ToList();
        names.ShouldContain("Lt2.Web");
        names.ShouldContain("Lt2.Web.Client");
        names.ShouldContain("Lt2.Worker");
        names.ShouldContain("Lt2.Jobs");
        names.ShouldContain("Lt2.Migrator");
        names.ShouldContain("Lt2.Parliament");
        names.ShouldContain("Lt2.SharedKernel");
    }

    /// <summary>AGENTS.md: "Use <c>TimeProvider</c>, never <c>DateTime.Now</c>": the system clock is read nowhere else, so tests can set the time.</summary>
    [Fact]
    public void No_code_reads_the_system_clock_except_through_time_provider()
    {
        string[] clock =
        [
            "System.DateTime::get_Now", "System.DateTime::get_UtcNow", "System.DateTime::get_Today",
            "System.DateTimeOffset::get_Now", "System.DateTimeOffset::get_UtcNow",
        ];
        Calls(m => clock.Contains(m.DeclaringType.FullName + "::" + m.Name)).ShouldBeEmpty();
    }

    /// <summary>
    /// Design 6.4: outbound requests go only to the allowlisted hosts. The allowlist is a handler the client factory puts in
    /// every client it makes (<c>OutboundAllowlist</c>), so a client or a primary handler made by hand would go around it.
    /// Only <c>OutboundAllowlist</c> makes the primary handler it gives the factory. The one exception is the browser's own
    /// client (<c>ClientServices.AddLt2HttpApiClients</c>), which runs in WebAssembly, has no client factory and calls only the
    /// site's own <c>/api/v1</c>.
    /// </summary>
    [Fact]
    public void Http_requests_leave_only_through_the_client_factory()
    {
        string[] bypass =
        [
            "System.Net.Http.HttpClient", "System.Net.Http.HttpClientHandler", "System.Net.Http.SocketsHttpHandler",
            "System.Net.WebClient", "System.Net.WebRequest", "System.Net.HttpWebRequest",
        ];
        Calls(m => bypass.Contains(m.DeclaringType.FullName) && (m.Name == ".ctor" || m.Name.StartsWith("Create", StringComparison.Ordinal)))
            .Where(c => !c.StartsWith("Lt2.SharedKernel.Http.OutboundAllowlist", StringComparison.Ordinal)
                && !c.StartsWith("Lt2.Web.Client.ClientServices", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    /// <summary>
    /// AGENTS.md, Stack: "Not used, on purpose: MediatR, MassTransit, AutoMapper, Redis, a UI component library, any
    /// JavaScript framework." Read from every lock file, so a package that comes in through another counts too.
    /// </summary>
    [Fact]
    public void No_project_uses_a_package_the_stack_leaves_out()
    {
        string[] excluded =
        [
            "MediatR", "MassTransit", "AutoMapper", "StackExchange.Redis", "Microsoft.Extensions.Caching.StackExchangeRedis",
            "MudBlazor", "Radzen.Blazor", "Blazorise", "Syncfusion.", "Telerik.", "DevExpress.", "Microsoft.FluentUI.AspNetCore.Components",
            "AntDesign", "BootstrapBlazor", "Havit.Blazor", "Blazored.", "Blazor.Bootstrap",
        ];
        var lockFiles = Directory.EnumerateFiles(Root, "packages.lock.json", SearchOption.AllDirectories)
            .Where(f => !IsBuildOutput(f) && !f.Contains($"{Path.DirectorySeparatorChar}legacy{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        lockFiles.Count.ShouldBeGreaterThan(10, "the projects' lock files are found");

        var offences = new List<string>();
        foreach (var file in lockFiles)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var framework in document.RootElement.GetProperty("dependencies").EnumerateObject())
            {
                offences.AddRange(framework.Value.EnumerateObject()
                    .Select(p => p.Name)
                    .Where(name => excluded.Any(x => x.EndsWith('.') ? name.StartsWith(x, StringComparison.OrdinalIgnoreCase)
                        : name.Equals(x, StringComparison.OrdinalIgnoreCase) || name.StartsWith(x + ".", StringComparison.OrdinalIgnoreCase)))
                    .Select(name => $"{Path.GetRelativePath(Root, file)}: {name}"));
            }
        }

        offences.Distinct().ShouldBeEmpty();
    }

    /// <summary>AGENTS.md, Stack: no JavaScript framework; the scripts are our own, so nothing in the sources is an npm project.</summary>
    [Fact]
    public void No_source_folder_is_an_npm_project()
    {
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "package.json", SearchOption.AllDirectories)
            .Where(f => !IsBuildOutput(f))
            .Select(f => Path.GetRelativePath(Root, f))
            .ShouldBeEmpty();
    }

    /// <summary>Each call to a method <paramref name="matches"/> accepts, as "caller type::method → callee".</summary>
    private static List<string> Calls(Func<MethodReference, bool> matches) =>
        Product.SelectMany(a => a.Modules)
            .SelectMany(m => m.GetTypes())
            .SelectMany(AllTypes)
            .SelectMany(t => t.Methods)
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions
                .Where(i => i.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj or Code.Ldftn or Code.Ldvirtftn)
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .Where(matches)
                .Select(callee => $"{m.DeclaringType.FullName}::{m.Name} → {callee.DeclaringType.FullName}::{callee.Name}"))
            .Distinct()
            .ToList();

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) =>
        type.NestedTypes.SelectMany(AllTypes).Prepend(type);

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LT2.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
