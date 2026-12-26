using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Lt2.SharedKernel.Persistence;

/// <summary>
/// Builds PostgreSQL connection strings from configuration. The connection string itself carries no password; the
/// password comes from a separate key that is read from a mounted secret file in containers (design 6.5).
/// </summary>
public static class ConnectionStrings
{
    /// <summary>
    /// The pool size when a host does not say: small, so a forgotten setting can never take PostgreSQL's connections from
    /// the other parts (design 9.5). Each host sets its own <c>Database:MaxPoolSize</c> in appsettings.json.
    /// </summary>
    public const int DefaultMaxPoolSize = 10;

    /// <summary>
    /// Reads <c>ConnectionStrings:{name}</c> and, when <paramref name="passwordKey"/> has a value, sets it as the password.
    /// The pool size is <c>Database:MaxPoolSize</c> (else <see cref="DefaultMaxPoolSize"/>, never Npgsql's 100), and
    /// <c>Database:ApplicationName</c> names the connections in <c>pg_stat_activity</c>. <c>Database:NoResetOnClose</c> true
    /// keeps a connection's session as it is when it goes back to the pool (no <c>DISCARD ALL</c> before its next use): only
    /// for a host that leaves no session state behind, the web host (design 9.5); a host that takes session-level advisory
    /// locks (the worker's import and jobs, the migrator) keeps the reset. <c>Database:MaxAutoPrepare</c> is how many of its
    /// statements each connection keeps prepared once it has run them a few times (Npgsql's <c>Max Auto Prepare</c>; none when not
    /// said), so PostgreSQL plans them once and not on every run: planning took four times as long as running them (design 9.5).
    /// </summary>
    public static string Build(IConfiguration configuration, string name = "Lt2", string passwordKey = "Database:Password")
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var raw = configuration.GetConnectionString(name)
            ?? throw new InvalidOperationException($"ConnectionStrings:{name} is not configured.");
        var builder = new NpgsqlConnectionStringBuilder(raw);
        var password = configuration[passwordKey];
        if (!string.IsNullOrEmpty(password))
        {
            builder.Password = password.Trim();
        }

        builder.MaxPoolSize = configuration["Database:MaxPoolSize"] is { Length: > 0 } size
            ? int.Parse(size, System.Globalization.CultureInfo.InvariantCulture)
            : DefaultMaxPoolSize;
        if (configuration["Database:ApplicationName"] is { Length: > 0 } application && string.IsNullOrEmpty(builder.ApplicationName))
        {
            builder.ApplicationName = application;
        }

        if (configuration["Database:NoResetOnClose"] is { Length: > 0 } noReset)
        {
            builder.NoResetOnClose = bool.Parse(noReset);
        }

        if (configuration["Database:MaxAutoPrepare"] is { Length: > 0 } prepared)
        {
            builder.MaxAutoPrepare = int.Parse(prepared, System.Globalization.CultureInfo.InvariantCulture);
        }

        return builder.ConnectionString;
    }
}
