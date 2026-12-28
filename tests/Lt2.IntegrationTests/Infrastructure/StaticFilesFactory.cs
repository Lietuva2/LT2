using Microsoft.AspNetCore.Hosting;

namespace Lt2.IntegrationTests.Infrastructure;

/// <summary>
/// The web application serving the static files of the build, as the published site serves them from its wwwroot (outside
/// Development the test host would not find files that live in other projects' build output: the WebAssembly files, and the
/// styles and scripts a Release build has taken the comments out of).
/// </summary>
public sealed class StaticFilesFactory(DatabaseFixture database) : Lt2Factory(database)
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseStaticWebAssets();
    }
}
