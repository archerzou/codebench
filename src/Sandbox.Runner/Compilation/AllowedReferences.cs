using Microsoft.CodeAnalysis;

namespace CodeBench.Sandbox.Runner.Compilation;

/// <summary>
/// The assemblies submitted code may compile against (SB-05): the core library and the everyday BCL — collections,
/// LINQ, spans, strings, regex, big integers, console. A convenience that keeps solutions to the algorithms domain and
/// error messages clear, <b>not</b> a security boundary: reflection and P/Invoke still exist; the container is the
/// boundary (guide 03). Taken from the runtime's trusted platform assemblies, so they match what the code runs on.
/// </summary>
internal static class AllowedReferences
{
    internal static readonly IReadOnlySet<string> AssemblyNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "System.Private.CoreLib",
        "System.Runtime",
        "System.Collections",
        "System.Linq",
        "System.Memory",
        "System.Console",
        "System.Text.RegularExpressions",
        "System.Runtime.Numerics"
    };

    private static readonly Lazy<IReadOnlyList<MetadataReference>> References = new(Load);

    public static IReadOnlyList<MetadataReference> All => References.Value;

    private static MetadataReference[] Load()
    {
        string trusted = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
                         ?? throw new InvalidOperationException("The runtime exposes no trusted platform assemblies.");

        // One file per name: a host (e.g. a test runner) can list a package copy next to the framework's; prefer the
        // core shared framework, which is what the sandbox image runs on.
        var byName = trusted
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => AssemblyNames.Contains(Path.GetFileNameWithoutExtension(path)))
            .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(path => path.Contains("Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase)).First(),
                StringComparer.Ordinal);

        string[] missing = [.. AssemblyNames.Where(name => !byName.ContainsKey(name))];
        if (missing.Length > 0)
        {
            throw new InvalidOperationException("Allowed reference assemblies missing from the runtime: " + string.Join(", ", missing));
        }

        return [.. byName.Values.Select(path => MetadataReference.CreateFromFile(path))];
    }
}
