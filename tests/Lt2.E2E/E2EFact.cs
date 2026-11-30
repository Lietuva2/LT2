using System.Runtime.CompilerServices;

namespace Lt2.E2E;

/// <summary>An end-to-end test: skipped, with the reason, when no stack is named (<c>LT2_E2E_BASE_URL</c>).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = E2ESkip.Reason;
        SkipUnless = nameof(E2ERun.Enabled);
        SkipType = typeof(E2ERun);
    }
}

/// <summary>An end-to-end theory: skipped, with the reason, when no stack is named (<c>LT2_E2E_BASE_URL</c>).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class E2ETheoryAttribute : TheoryAttribute
{
    public E2ETheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = E2ESkip.Reason;
        SkipUnless = nameof(E2ERun.Enabled);
        SkipType = typeof(E2ERun);
    }
}

internal static class E2ESkip
{
    public const string Reason = "LT2_E2E_BASE_URL is not set; start the stack and set it to run end-to-end tests.";
}
