namespace Worker.IntegrationTests;

/// <summary>Where the cases live: <c>CODEBENCH_HOSTILE_DIR</c>, else <c>tests/hostile-submissions</c> of this repository.</summary>
internal static class HostileCases
{
    public static string RepositoryRoot { get; } = FindRoot();

    public static string Directory { get; } =
        Environment.GetEnvironmentVariable("CODEBENCH_HOSTILE_DIR") is { Length: > 0 } dir
            ? Path.GetFullPath(dir)
            : Path.Combine(RepositoryRoot, "tests", "hostile-submissions");

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CodeBench.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("CodeBench.slnx not found above " + AppContext.BaseDirectory);
    }
}
