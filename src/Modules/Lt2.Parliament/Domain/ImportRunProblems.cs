using System.Text.RegularExpressions;

namespace Lt2.Parliament.Domain;

/// <summary>
/// Design 7.2, "What each run brought": why a failed run failed, read from the error it stored, for <c>/seimo-duomenys</c>
/// (<see cref="ImportProblems"/>). The importer writes the errors in the forms named here. A fault of the server itself is
/// shown without its text: the page is public. Pure.
/// </summary>
internal static partial class ImportRunProblems
{
    /// <summary>The start of a run's error when the open data gave no usable answer (<c>SeimasUnavailableException</c>).</summary>
    public const string UnavailablePrefix = "Seimas open data unavailable for ";

    /// <summary>The start of a run's error when an answer could not be read (<c>SeimasFormatException</c>).</summary>
    public const string UnreadablePrefix = "Seimas answer could not be read: ";

    /// <summary>The error of a run that was cut off (the process stopped, or was told to): interrupted, no problem of its own.</summary>
    public const string Abandoned = "abandoned";

    /// <summary>The most of a detail shown.</summary>
    public const int DetailMaxLength = 300;

    [GeneratedRegex(@"^(?<count>\d+) answer\(s\) could not be read: (?<list>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex SomeUnreadable();

    /// <summary>The importer's error when everything else was read but <paramref name="unreadable"/> (each "request: reason") could not be.</summary>
    public static string SomeUnreadableError(IReadOnlyCollection<string> unreadable) =>
        $"{unreadable.Count} answer(s) could not be read: {string.Join("; ", unreadable.Take(5))}";

    /// <summary>The problem and its detail of a run with <paramref name="status"/> and <paramref name="error"/>; null when it has none.</summary>
    public static (string Code, string? Detail)? Of(string status, string? error)
    {
        if (status != ImportStatuses.Failed || error is null || error == Abandoned)
        {
            return null;
        }

        if (error.StartsWith(UnavailablePrefix, StringComparison.Ordinal))
        {
            return (ImportProblems.Unavailable, Cut(error[UnavailablePrefix.Length..]));
        }

        if (error.StartsWith(UnreadablePrefix, StringComparison.Ordinal))
        {
            return (ImportProblems.Unreadable, Cut(error[UnreadablePrefix.Length..]));
        }

        if (SomeUnreadable().Match(error) is { Success: true } some)
        {
            // Only the requests: each item is "request: reason", and a request has no spaces.
            var requests = some.Groups["list"].Value.Split("; ")
                .Select(item => item.Split(": ", 2)[0])
                .Where(r => r.Length > 0 && !r.Any(char.IsWhiteSpace));
            return (ImportProblems.SomeUnreadable, Cut($"{some.Groups["count"].Value}: {string.Join("; ", requests)}"));
        }

        return (ImportProblems.Internal, null);
    }

    private static string? Cut(string detail)
    {
        var trimmed = detail.Trim();
        return trimmed.Length == 0 ? null : trimmed.Length <= DetailMaxLength ? trimmed : trimmed[..(DetailMaxLength - 1)] + "…";
    }
}
