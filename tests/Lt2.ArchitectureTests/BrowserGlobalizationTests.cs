using Lt2.Api.Contracts;
using Lt2.Web.Client;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Lt2.ArchitectureTests;

/// <summary>
/// The browser runs without ICU data (<c>Lt2.Web.Client.csproj</c>, <c>InvariantGlobalization</c>). There a culture has the
/// invariant culture's data whatever its name: a number written by the culture gets "6,800" and "1.5" instead of "6 800" and
/// "1,5", a date the invariant pattern, a comparison or a sort by culture is ordinal (Č after Z), and <c>Normalize</c>
/// changes nothing. An island would then show something else than the page the server prerendered with lt-LT. So the code
/// that runs in the browser (the client, contracts and vocabulary assemblies) calls none of those: numbers and dates go through
/// <c>Display</c> or the invariant culture, text is compared ordinally. Read from the compiled code, so the Razor components
/// are checked as well as the C# files. Whole numbers written without a format are allowed: they differ only when negative.
/// </summary>
public sealed class BrowserGlobalizationTests
{
    /// <summary>Lithuanian collation for the ballots' list (design 8.17); it runs only on the server's vote page.</summary>
    private const string ServerOnly = "Lt2.Web.Client.Parliament.BallotList";

    private static readonly HashSet<string> Numbers = new(StringComparer.Ordinal)
    {
        "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64",
        "System.UInt64", "System.Int128", "System.UInt128",
    };

    private static readonly HashSet<string> Fractions = new(StringComparer.Ordinal)
    {
        "System.Single", "System.Double", "System.Decimal", "System.Half",
    };

    private static readonly HashSet<string> Dates = new(StringComparer.Ordinal)
    {
        "System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeOnly", "System.TimeSpan",
    };

    [Fact]
    public void The_code_that_runs_in_the_browser_needs_no_culture_data()
    {
        var found = Uses().ToList();

        // The check sees a use: the server-only list's Lithuanian collation is one.
        found.ShouldContain(u => u.Type == ServerOnly, "the check finds BallotList's lt-LT comparer (it is not empty)");
        found.Where(u => u.Type != ServerOnly).Select(u => u.ToString()).ShouldBeEmpty(
            "the browser has no ICU data: format through Display or CultureInfo.InvariantCulture, compare with StringComparer.Ordinal");
    }

    [Fact]
    public void Lithuanian_collation_runs_only_on_the_server()
    {
        var users = Assemblies().SelectMany(a => a.MainModule.GetTypes())
            .Where(t => Outer(t).FullName != ServerOnly)
            .SelectMany(t => t.Methods.Where(m => m.HasBody).Select(m => (Type: t, Method: m)))
            .Where(x => x.Method.Body.Instructions.Any(i => i.Operand is MemberReference r && r.DeclaringType?.FullName == ServerOnly))
            .Select(x => x.Type.FullName + "." + x.Method.Name)
            .ToList();
        users.ShouldBeEmpty("BallotList needs ICU data (lt-LT); only server-rendered components may use it");
    }

    private sealed record Use(string Type, string Method, string Call)
    {
        public override string ToString() => $"{Type}.{Method}: {Call}";
    }

    private static IEnumerable<AssemblyDefinition> Assemblies() =>
        new[] { typeof(ClientAssembly).Assembly.Location, typeof(ApiResult).Assembly.Location, typeof(Lt2.Vocabulary.BillTextLinks).Assembly.Location }.Select(p => AssemblyDefinition.ReadAssembly(p));

    private static TypeDefinition Outer(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    private static IEnumerable<Use> Uses()
    {
        foreach (var type in Assemblies().SelectMany(a => a.MainModule.GetTypes()))
        {
            foreach (var method in type.Methods.Where(m => m.HasBody))
            {
                foreach (var instruction in method.Body.Instructions)
                {
                    if (Problem(method, instruction) is { } problem)
                    {
                        yield return new Use(Outer(type).FullName, method.Name, problem);
                    }
                }
            }
        }
    }

    private static string? Problem(MethodDefinition caller, Instruction instruction)
    {
        if (instruction.OpCode == OpCodes.Box && instruction.Operand is TypeReference boxed && (Fractions.Contains(boxed.FullName) || Dates.Contains(boxed.FullName))
            && NextCall(instruction) is { DeclaringType.FullName: "Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder", Name: "AddContent" or "AddAttribute" } render)
        {
            return $"{boxed.Name} rendered by {render.Name} (written by the current culture)";
        }

        if (instruction.Operand is not MethodReference called)
        {
            return null;
        }

        var declaring = called.DeclaringType.FullName;
        var name = called.Name;
        var parameters = called.Parameters.Select(p => p.ParameterType.FullName).ToList();
        var provider = parameters.Contains("System.IFormatProvider") || parameters.Contains("System.Globalization.CultureInfo");
        var comparison = parameters.Contains("System.StringComparison");
        var comparer = parameters.Any(p => p.StartsWith("System.Collections.Generic.IComparer", StringComparison.Ordinal)
            || p.StartsWith("System.Collections.Generic.IEqualityComparer", StringComparison.Ordinal));

        switch (declaring)
        {
            case "System.Globalization.CultureInfo" when name == ".ctor" && Outer(caller.DeclaringType).FullName == "Program":
                return null; // the culture's name, set once at start (Program.cs)
            case "System.Globalization.CultureInfo" when name is ".ctor" or "GetCultureInfo" or "GetCultureInfoByIetfLanguageTag" or "CreateSpecificCulture" or "get_CurrentCulture" or "get_CurrentUICulture":
            case "System.Globalization.CompareInfo":
            case "System.Globalization.RegionInfo":
            case "System.Globalization.TextInfo" when name == "ToTitleCase":
                return $"{declaring}.{name}";
            case "System.StringComparer" when name is "Create" or "get_CurrentCulture" or "get_CurrentCultureIgnoreCase" or "get_InvariantCulture" or "get_InvariantCultureIgnoreCase":
                return $"StringComparer.{name}";
            case "System.Collections.Generic.Comparer`1<System.String>" when name == "get_Default":
                return "Comparer<string>.Default (by culture)";
            case "System.String" when name is "Normalize" or "IsNormalized":
                return $"string.{name}";
            case "System.String" when name is "Compare" or "CompareTo" && !comparison:
            case "System.String" when name is "StartsWith" or "EndsWith" or "IndexOf" or "LastIndexOf" && parameters.FirstOrDefault() == "System.String" && !comparison:
            case "System.String" when name == "Format" && !provider:
                return $"string.{name}({string.Join(", ", parameters)}) by culture";
            case "System.Convert" when name.StartsWith("To", StringComparison.Ordinal) && !provider && parameters.Count == 1
                && (Fractions.Contains(parameters[0]) || Dates.Contains(parameters[0]) || parameters[0] == "System.Object"):
                return $"Convert.{name}({parameters[0]}) by culture";
            case "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler" when name == "AppendFormatted"
                && called is GenericInstanceMethod { GenericArguments: [var hole] } && (Fractions.Contains(hole.FullName) || Dates.Contains(hole.FullName)):
                return $"{hole.Name} in an interpolated string (written by the current culture)";
        }

        if (name is "ToString" && !provider
            && (Fractions.Contains(declaring) || Dates.Contains(declaring) || (Numbers.Contains(declaring) && parameters.Count > 0)))
        {
            return $"{called.DeclaringType.Name}.ToString({string.Join(", ", parameters)}) by culture";
        }

        if (name is "Parse" or "TryParse" or "ParseExact" or "TryParseExact" && !provider
            && (Numbers.Contains(declaring) || Fractions.Contains(declaring) || Dates.Contains(declaring)))
        {
            return $"{called.DeclaringType.Name}.{name} by culture";
        }

        if (declaring is "System.Linq.Enumerable" or "System.Linq.Queryable" && !comparer
            && name is "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "Order" or "OrderDescending" or "Min" or "Max" or "MinBy" or "MaxBy"
            && called is GenericInstanceMethod generic && generic.GenericArguments[^1].FullName == "System.String")
        {
            return $"{name} on text by culture (pass StringComparer.Ordinal)";
        }

        if (name == "Sort" && !comparer && parameters.Count == 0 && called.DeclaringType is GenericInstanceType { GenericArguments: [{ FullName: "System.String" }] })
        {
            return "Sort of text by culture (pass StringComparer.Ordinal)";
        }

        // A comparison named by its value: StringComparison.CurrentCulture … InvariantCultureIgnoreCase are 0 to 3.
        if (comparison && parameters[^1] == "System.StringComparison" && instruction.Previous?.OpCode.Code is Code.Ldc_I4_0 or Code.Ldc_I4_1 or Code.Ldc_I4_2 or Code.Ldc_I4_3)
        {
            return $"{called.DeclaringType.Name}.{name} with a culture StringComparison";
        }

        return null;
    }

    private static MethodReference? NextCall(Instruction instruction)
    {
        for (var next = instruction.Next; next is not null; next = next.Next)
        {
            if (next.OpCode.FlowControl == FlowControl.Call)
            {
                return next.Operand as MethodReference;
            }
        }

        return null;
    }
}
