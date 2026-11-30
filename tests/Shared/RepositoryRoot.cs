namespace Lt2.Tests;

/// <summary>The repository's root folder (the one with <c>LT2.sln</c>), found above the test assembly.</summary>
internal static class Repository
{
    private static readonly Lazy<DirectoryInfo> Found = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "LT2.sln")))
            {
                return dir;
            }
        }

        throw new InvalidOperationException("LT2.sln not found above " + AppContext.BaseDirectory);
    });

    public static DirectoryInfo Root => Found.Value;

    public static string RootPath => Found.Value.FullName;
}
