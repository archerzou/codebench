using System.Text.Json;
using Web.Api.Database.Seeding;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;

namespace Web.Api.UnitTests.Database.Seeding;

/// <summary>3A.5: export → <see cref="ProblemDefinitionReader"/> gives back the same content and tests, whatever was typed.</summary>
public sealed class ProblemDefinitionWriterTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc);

    private static ProblemContent Awkward() => new()
    {
        Slug = "awkward-text",
        Title = "123",                                                  // would read back as a number if unquoted
        Track = Track.Algorithms,
        Difficulty = Difficulty.Hard,
        GraderKind = GraderKind.Algorithms,
        IsFree = false,
        SortOrder = 7,
        Signature = "public string Echo(string s, int[] xs)",
        StatementMarkdown = "  indented first line: yes\n\n# Heading \"quoted\" 'single' # not a comment\n- item: true\n\tTab\tinside\nÜnïcödé ✓\n\n",
        StarterCode = "public class Solution { }",                       // single line, no trailing newline
        ReferenceSolution = "public class Solution\n{\n    // --- and ... inside a block\n}\n",
        Limits = new ProblemLimits(7, 512),
        Tags = ["true", "null", "arrays"],
        PlanRulesJson = """[{"rule":"noSeqScan","table":"orders"},{"maxRoundTrips":2}]"""
    };

    private static TestCaseContent[] AwkwardTests() =>
    [
        new() { Name = "Example", ArgsJson = """["hi \"there\": ok", [1, -2, 3.5, 1e3]]""", ExpectedJson = "\"hi\"" },
        new() { Name = "yes", IsHidden = true, ArgsJson = """[null, [true, false], {"$gen":"randomInts","count":200000,"seed":42}]""",
            ExpectedJson = """{"$ref":"reference"}""", Compare = CompareMode.UnorderedNested, TimeBudgetMs = 30, AllocBudgetBytes = 0 },
        new() { Name = "Throws", ArgsJson = "[\"\", []]", ExpectedException = "ArgumentException", Compare = CompareMode.Approx },
        // PR #63 review: CR LF inside a JSON string survives (only block scalars are normalised), and so does "expect null".
        new() { Name = "Returns null", ArgsJson = "[\"a\\r\\nb\", {\"k\\r\\n\":\"v\"}]", ExpectedJson = "null" }
    ];

    private static (ProblemContent Content, List<TestCaseContent> Tests) RoundTrip(ProblemContent content, IReadOnlyList<TestCaseContent> tests)
    {
        var problem = Problem.CreateDraft(content, Now);
        string yaml = ProblemDefinitionWriter.Write(problem, [.. tests.Select((t, i) => TestCase.Create(problem.Id, i, t))]);

        ProblemDefinition read = ProblemDefinitionReader.Read(yaml, "exported.yaml");
        return (read.ToContent(), [.. read.Tests.Select(t => t.ToContent())]);
    }

    private static void ShouldMatch(ProblemContent actual, ProblemContent expected)
    {
        actual.Tags.ShouldBe(expected.Tags);
        JsonEquals(actual.PlanRulesJson, expected.PlanRulesJson).ShouldBeTrue();
        JsonEquals(actual.MetricsJson, expected.MetricsJson).ShouldBeTrue();
        (actual with { Tags = expected.Tags, PlanRulesJson = null, MetricsJson = null })
            .ShouldBe(expected with { PlanRulesJson = null, MetricsJson = null });
    }

    private static void ShouldMatch(List<TestCaseContent> actual, IReadOnlyList<TestCaseContent> expected)
    {
        actual.Count.ShouldBe(expected.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            JsonEquals(actual[i].ArgsJson, expected[i].ArgsJson).ShouldBeTrue(actual[i].Name);
            JsonEquals(actual[i].ExpectedJson, expected[i].ExpectedJson).ShouldBeTrue(actual[i].Name);
            (actual[i] with { ArgsJson = "", ExpectedJson = null }).ShouldBe(expected[i] with { ArgsJson = "", ExpectedJson = null });
        }
    }

    /// <summary>Same JSON value (formatting aside: the database stores jsonb, the reader writes compact text).</summary>
    private static bool JsonEquals(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        using var a = JsonDocument.Parse(left);
        using var b = JsonDocument.Parse(right);
        return JsonElement.DeepEquals(a.RootElement, b.RootElement);
    }

    [Fact]
    public void Write_Should_RoundTripAwkwardTextAndEveryJsonShape_When_ReadBack()
    {
        (ProblemContent content, List<TestCaseContent> tests) = RoundTrip(Awkward(), AwkwardTests());

        ShouldMatch(content, Awkward());
        ShouldMatch(tests, AwkwardTests());
    }

    [Fact]
    public void Write_Should_RoundTripEverySeedFile_When_ReadBack()
    {
        string[] files = Directory.GetFiles(RepositoryPaths.Problems, "problem.yaml", SearchOption.AllDirectories);
        files.ShouldNotBeEmpty();

        foreach (string file in files)
        {
            ProblemDefinition seed = ProblemDefinitionReader.Read(File.ReadAllText(file), file);
            List<TestCaseContent> seedTests = [.. seed.Tests.Select(t => t.ToContent())];

            (ProblemContent content, List<TestCaseContent> tests) = RoundTrip(seed.ToContent(), seedTests);

            ShouldMatch(content, seed.ToContent());
            ShouldMatch(tests, seedTests);
        }
    }

    [Fact]
    public void Write_Should_LookLikeAHandWrittenSeedFile_When_Exported()
    {
        var problem = Problem.CreateDraft(Awkward(), Now);

        string yaml = ProblemDefinitionWriter.Write(problem, [TestCase.Create(problem.Id, 0, AwkwardTests()[0])]);

        yaml.ShouldStartWith("slug: \"awkward-text\"\n");
        yaml.ShouldContain("track: algorithms\n");
        yaml.ShouldContain("grader: algorithms\n");
        yaml.ShouldContain("reference: |");                              // multi-line code as a literal block
        yaml.ShouldNotContain("\r");
        yaml.ShouldNotEndWith("...\n");                                  // no explicit document-end marker
    }
}
