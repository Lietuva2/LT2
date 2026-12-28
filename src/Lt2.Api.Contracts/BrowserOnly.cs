using System.Runtime.CompilerServices;

namespace Lt2.Api.Contracts;

/// <summary>
/// A client interface's writes run only in the browser, over HTTP, where the endpoint applies the policy, the rate limit and
/// the validator (design 3.1). The interface refuses them by default: the browser's client implements each, the server's only
/// the few a server-rendered form sends, and any other fails on the server. <c>ServerWriteTests</c> (architecture) checks both.
/// </summary>
internal static class BrowserOnly
{
    /// <summary>The refusal, naming the interface and the method; thrown, because reaching it is a fault in the code.</summary>
    public static NotSupportedException Write<TApi>([CallerMemberName] string method = "") =>
        new($"{typeof(TApi).Name}.{method} is a write the browser sends over HTTP; the server's client does not run it (design 3.1).");
}
