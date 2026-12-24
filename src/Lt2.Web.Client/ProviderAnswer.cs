namespace Lt2.Web.Client;

/// <summary>
/// What an identity provider returned the person with (design 6.2), read from the address of the return page: both values, or
/// nothing (the person stopped, the provider refused, or the page was opened by hand).
/// </summary>
public sealed record ProviderAnswer(string State, string Code)
{
    public static ProviderAnswer? Read(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var start = address.IndexOf('?', StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var (state, code) = ("", "");
        foreach (var part in address[(start + 1)..].Split('#')[0].Split('&'))
        {
            var pair = part.Split('=', 2);
            var value = pair.Length == 2 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
            switch (pair[0])
            {
                case "state":
                    state = value;
                    break;
                case "code":
                    code = value;
                    break;
            }
        }

        return state.Length > 0 && code.Length > 0 ? new ProviderAnswer(state, code) : null;
    }

    /// <summary>Neither value belongs in a log line.</summary>
    public override string ToString() => nameof(ProviderAnswer);
}
