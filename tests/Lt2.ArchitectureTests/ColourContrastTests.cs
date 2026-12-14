using System.Globalization;
using System.Text.RegularExpressions;

namespace Lt2.ArchitectureTests;

/// <summary>
/// Design 8.16.3 and <c>agents/interface.md</c>: text keeps 4.5:1 and a control 3:1 in both themes; the focus ring is a
/// control's indicator (WCAG 1.4.11), so it keeps 3:1 against every surface it is drawn on. Read from the tokens in
/// <c>lt2.css</c>, which are copied from <c>design/ui/lt2.css</c>.
/// </summary>
public sealed partial class ColourContrastTests
{
    private static readonly string Css = File.ReadAllText(Path.Combine(Lt2.Tests.Repository.Root.FullName, "src", "Lt2.Web", "wwwroot", "css", "lt2.css"));

    private static readonly string DesignCss = File.ReadAllText(Path.Combine(Lt2.Tests.Repository.Root.FullName, "design", "ui", "lt2.css"));

    public static TheoryData<string, string, string, double> Pairs => new()
    {
        // The focus ring against the ground, the sheets and a note.
        { "light", "focus", "ground", 3 }, { "light", "focus", "sheet", 3 }, { "light", "focus", "sheet-2", 3 }, { "light", "focus", "note-bg", 3 },
        { "dark", "focus", "ground", 3 }, { "dark", "focus", "sheet", 3 }, { "dark", "focus", "sheet-2", 3 }, { "dark", "focus", "note-bg", 3 },
        // A filled button's words, at rest and hovered, and the hovered button against the sheet.
        { "light", "action-ink", "action", 4.5 }, { "light", "action-ink", "action-hover", 4.5 },
        { "dark", "action-ink", "action", 4.5 }, { "dark", "action-ink", "action-hover", 4.5 }, { "dark", "action-hover", "sheet", 3 },
        // Muted text on the ground (a moderators' reference tab's count).
        { "light", "ink-3", "ground", 4.5 }, { "dark", "ink-3", "ground", 4.5 },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void A_colour_keeps_its_contrast(string theme, string front, string back, double least)
    {
        var tokens = Tokens(Css, theme);

        Ratio(tokens[front], tokens[back]).ShouldBeGreaterThanOrEqualTo(least, $"{theme}: --{front} {tokens[front]} on --{back} {tokens[back]}");
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void The_sites_tokens_are_the_designs(string theme)
    {
        var site = Tokens(Css, theme);
        foreach (var (name, value) in Tokens(DesignCss, theme))
        {
            site.GetValueOrDefault(name).ShouldBe(value, $"{theme}: --{name}");
        }
    }

    /// <summary>A theme's colour tokens: the light theme's first <c>:root</c> block, the dark theme's <c>[data-theme="dark"]</c> one.</summary>
    private static Dictionary<string, string> Tokens(string css, string theme)
    {
        var start = theme == "light" ? css.IndexOf(":root {", StringComparison.Ordinal) : css.IndexOf(":root[data-theme=\"dark\"] {", StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0, theme);
        var block = css[start..css.IndexOf('}', start)];
        return Token().Matches(block).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant(), StringComparer.Ordinal);
    }

    private static double Ratio(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int i)
        {
            var c = int.Parse(hex.AsSpan(1 + (2 * i), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(0)) + (0.7152 * Channel(1)) + (0.0722 * Channel(2));
    }

    [GeneratedRegex(@"--([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})\b")]
    private static partial Regex Token();
}
