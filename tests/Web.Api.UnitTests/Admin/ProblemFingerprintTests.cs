using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

/// <summary>3A.4: the fingerprint changes with anything Validate graded — content, tests (and their order), the code.</summary>
public sealed class ProblemFingerprintTests
{
    private static readonly Guid ProblemId = Guid.NewGuid();

    private static string Of(ProblemContent content, params TestCaseContent[] tests) =>
        ProblemFingerprint.Of(Problem.CreateDraft(content, Now), [.. tests.Select((t, i) => TestCase.Create(ProblemId, i, t))]).Fingerprint;

    [Fact]
    public void Of_Should_BeStableHex_When_NothingChanged()
    {
        string first = Of(Content("p"), Test("A"), Test("B", hidden: true));

        first.ShouldBe(Of(Content("p"), Test("A"), Test("B", hidden: true)));
        first.Length.ShouldBe(64);
        first.ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Of_Should_Change_When_AnythingGradedChanges()
    {
        string baseline = Of(Content("p"), Test("A"), Test("B", hidden: true));

        string[] changed =
        [
            Of(Content("p") with { Signature = "public int Solve(long x)" }, Test("A"), Test("B", hidden: true)),
            Of(Content("p") with { ReferenceSolution = "public class Solution { /* v2 */ }" }, Test("A"), Test("B", hidden: true)),
            Of(Content("p") with { Limits = new ProblemLimits(5, 256) }, Test("A"), Test("B", hidden: true)),
            Of(Content("p"), Test("A"), Test("B", hidden: true, expected: "2")),    // an expectation
            Of(Content("p"), Test("A"), Test("B", hidden: false)),                  // visibility
            Of(Content("p"), Test("B", hidden: true), Test("A")),                   // order
            Of(Content("p"), Test("A"))                                             // a test removed
        ];

        changed.ShouldAllBe(fingerprint => fingerprint != baseline);
        changed.Distinct().Count().ShouldBe(changed.Length);
    }

    [Fact]
    public void CodeUnderTest_Should_BeTheStarter_When_RefactoringProblemHasNoReference()
    {
        var problem = Problem.CreateDraft(Content("r") with { GraderKind = GraderKind.Refactoring, ReferenceSolution = "" }, Now);

        ProblemFingerprint.CodeUnderTest(problem).ShouldBe(problem.StarterCode);
        ProblemFingerprint.CodeUnderTest(Problem.CreateDraft(Content("a"), Now)).ShouldContain("SECRET-REFERENCE");
    }
}
