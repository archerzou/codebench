using System.Text.Json;
using CodeBench.Contracts;
using Web.Api.Features.Problems;
using Web.Api.Messaging;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.4.1: what goes into a bundle — every test (hidden too) in order, wire names, limits; never the reference.</summary>
public sealed class ProblemBundlePublisherTests
{
    private static (Problem Problem, List<TestCase> Tests) PublishedWithTests()
    {
        var problem = Problem.CreateDraft(Content("sum-of-evens"), Now);
        problem.Publish(Now);
        List<TestCase> tests =
        [
            TestCase.Create(problem.Id, 2, new TestCaseContent
            {
                Name = "Secret", IsHidden = true, ArgsJson = """[{"$gen":"randomInts","count":200000}]""",
                ExpectedJson = null, ExpectedException = "ArgumentException", Compare = CompareMode.UnorderedNested,
                TimeBudgetMs = 50, AllocBudgetBytes = 1024
            }),
            TestCase.Create(problem.Id, 0, Test("Example", args: "[[1,2,3,4]]", expected: "6")),
            TestCase.Create(problem.Id, 1, Test("Empty", args: "[[]]", expected: "0"))
        ];
        return (problem, tests);
    }

    [Fact]
    public void Build_Should_CarryEveryTestInProblemOrder_When_SomeAreHidden()
    {
        (Problem problem, List<TestCase> tests) = PublishedWithTests();

        ProblemBundle bundle = ProblemBundlePublisher.Build(problem, tests);

        bundle.Slug.ShouldBe("sum-of-evens");
        bundle.Version.ShouldBe(1);
        bundle.GraderKind.ShouldBe("algorithms");
        bundle.Signature.ShouldBe(problem.Signature);
        bundle.Limits.ShouldBe(new BundleLimits(10, 256));
        bundle.Tests.Select(t => t.Name).ShouldBe(["Example", "Empty", "Secret"]);
        bundle.Tests[0].Args.GetRawText().ShouldBe("[[1,2,3,4]]");
        bundle.Tests[0].Expected!.Value.GetInt32().ShouldBe(6);
        bundle.Tests[0].Compare.ShouldBe("exact");

        BundleTest hidden = bundle.Tests[2];
        hidden.IsHidden.ShouldBeTrue();
        hidden.Args[0].GetProperty("$gen").GetString().ShouldBe("randomInts");
        hidden.Expected.ShouldBeNull();
        hidden.ExpectedException.ShouldBe("ArgumentException");
        hidden.Compare.ShouldBe("unorderedNested");
        hidden.TimeBudgetMs.ShouldBe(50);
        hidden.AllocBudgetBytes.ShouldBe(1024);
    }

    [Fact]
    public void Serialize_Should_WriteCamelCaseJsonWithoutTheReferenceSolution_When_Called()
    {
        (Problem problem, List<TestCase> tests) = PublishedWithTests();

        byte[] bytes = ProblemBundlePublisher.Serialize(ProblemBundlePublisher.Build(problem, tests));
        string json = System.Text.Encoding.UTF8.GetString(bytes);

        json.ShouldContain("\"graderKind\":\"algorithms\"");
        json.ShouldContain("\"isHidden\":true");
        json.ShouldNotContain("SECRET-REFERENCE");          // ProblemTestData's reference solution body
        json.ShouldNotContain("reference", Case.Insensitive);
        JsonSerializer.Deserialize<ProblemBundle>(bytes, JsonSerializerOptions.Web)!.Tests.Count.ShouldBe(3);   // what the worker reads
    }

    [Fact]
    public void Build_Should_CarryGraderSpecificFields_When_Present()
    {
        var problem = Problem.CreateDraft(Content("customers-since") with
        {
            GraderKind = GraderKind.SecureCoding,
            Schema = "CREATE TABLE customers (id int);",
            SeedSql = "INSERT INTO customers VALUES (1);",
            PlanRulesJson = """[{"rule":"noSeqScan"}]""",
            MetricsJson = """{"maxComplexity":5}"""
        }, Now);
        problem.Publish(Now);

        ProblemBundle bundle = ProblemBundlePublisher.Build(problem, []);

        bundle.GraderKind.ShouldBe("secure-coding");
        bundle.Schema.ShouldBe("CREATE TABLE customers (id int);");
        bundle.SeedSql.ShouldBe("INSERT INTO customers VALUES (1);");
        bundle.PlanRules!.Value[0].GetProperty("rule").GetString().ShouldBe("noSeqScan");
        bundle.Metrics!.Value.GetProperty("maxComplexity").GetInt32().ShouldBe(5);
        bundle.Tests.ShouldBeEmpty();
    }
}
