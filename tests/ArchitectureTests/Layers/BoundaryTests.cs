using System.Reflection;
using Shouldly;

namespace ArchitectureTests.Layers;

/// <summary>
/// Security boundaries of the grading pipeline (docs/guide/03-worker-and-sandbox.md):
/// the worker never gets database access, and the shared contracts stay BCL-only.
/// Checked on referenced assemblies so a transitive package reference is caught too.
/// </summary>
public class BoundaryTests : BaseTest
{
    private static readonly string[] DatabaseAssemblies =
    [
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
    ];

    [Fact]
    public void Worker_Should_NotReferenceDatabaseOrApi()
    {
        string[] referenced = ReferencedAssemblyNames(WorkerAssembly);

        referenced.ShouldNotContain(name =>
            DatabaseAssemblies.Any(db => name.StartsWith(db, StringComparison.Ordinal)) ||
            name == WebApiAssembly.GetName().Name);
    }

    /// <summary>
    /// The test above sees only assemblies the Worker's IL actually uses. A database package pulled in transitively (and
    /// so deployed with the worker) but never called would slip past it, so this reads the Worker's full restore graph —
    /// every package and project in its dependency closure — from <c>src/Worker/obj/project.assets.json</c>.
    /// </summary>
    [Fact]
    public void Worker_Should_HaveNoDatabasePackageInItsDependencyGraph()
    {
        string assets = Path.Combine(RepositoryRoot(), "src", "Worker", "obj", "project.assets.json");
        File.Exists(assets).ShouldBeTrue($"{assets} is missing — restore the solution first");

        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(assets));
        string[] libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject().Select(l => l.Name.Split('/')[0])];

        libraries.ShouldNotBeEmpty();
        libraries.ShouldNotContain(name =>
            DatabaseAssemblies.Any(db => name.StartsWith(db, StringComparison.OrdinalIgnoreCase)) ||
            name.Equals("Web.Api", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The worker's only connection string is NATS, in every committed settings file. (A sandbox image key such as
    /// <c>Sandbox:Images:database</c> is a grader kind, not a database connection.)
    /// </summary>
    [Fact]
    public void Worker_Should_HaveOnlyANatsConnectionString_When_Configured()
    {
        string[] settings = Directory.GetFiles(Path.Combine(RepositoryRoot(), "src", "Worker"), "appsettings*.json");

        settings.ShouldNotBeEmpty();
        foreach (string file in settings)
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.TryGetProperty("ConnectionStrings", out System.Text.Json.JsonElement connections))
            {
                connections.EnumerateObject().Select(c => c.Name).ShouldAllBe(
                    name => name == "Nats", $"{Path.GetFileName(file)} configures a connection other than NATS");
            }
        }
    }

    private static string RepositoryRoot()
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

    [Fact]
    public void Contracts_Should_OnlyReferenceBcl()
    {
        string[] referenced = ReferencedAssemblyNames(ContractsAssembly);

        referenced.ShouldAllBe(name =>
            name == "System.Runtime" ||
            name.StartsWith("System.", StringComparison.Ordinal) ||
            name == "netstandard");
    }

    private static string[] ReferencedAssemblyNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];
}
