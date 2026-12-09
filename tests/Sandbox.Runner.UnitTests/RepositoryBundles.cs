using CodeBench.Contracts;
using Web.Api.Database.Seeding;
using Web.Api.Features.Problems;
using Web.Api.Messaging;

namespace Sandbox.Runner.UnitTests;

/// <summary>
/// Bundles built exactly as the API builds them: <c>problems/{slug}/problem.yaml</c> → seeder's reader → a published
/// <see cref="Problem"/> → <see cref="ProblemBundlePublisher.Build"/>. The runner tests therefore exercise the real
/// API → sandbox contract, not a hand-written copy of it.
/// </summary>
internal static class RepositoryBundles
{
    public static readonly string[] AlgorithmSlugs = ["sum-of-evens", "first-unique-char", "merge-intervals", "top-k-words"];

    public static ProblemBundle For(string slug) => Load(slug).Bundle;

    public static string ReferenceOf(string slug) => Load(slug).Reference;

    public static string StarterOf(string slug) => Load(slug).Starter;

    private static (ProblemBundle Bundle, string Reference, string Starter) Load(string slug)
    {
        string file = Path.Combine(RepositoryPaths.Problems, slug, "problem.yaml");
        ProblemDefinition definition = ProblemDefinitionReader.Read(File.ReadAllText(file), file);
        ProblemContent content = definition.ToContent();

        DateTime now = DateTime.UtcNow;
        var problem = Problem.CreateDraft(content, now);
        problem.Publish(now);

        ProblemBundle bundle = ProblemBundlePublisher.Build(problem, [.. definition.ToTestCases(problem.Id)]);
        return (bundle, content.ReferenceSolution, content.StarterCode);
    }
}
