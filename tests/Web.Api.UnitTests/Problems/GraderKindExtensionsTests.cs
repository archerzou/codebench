using Web.Api.Features.Problems;

namespace Web.Api.UnitTests.Problems;

/// <summary><c>GradeRequested.GraderKind</c> uses the problem.yaml spelling, which is also the worker's image key.</summary>
public sealed class GraderKindExtensionsTests
{
    [Theory]
    [InlineData(GraderKind.Algorithms, "algorithms")]
    [InlineData(GraderKind.Database, "database")]
    [InlineData(GraderKind.Refactoring, "refactoring")]
    [InlineData(GraderKind.Architecture, "architecture")]
    [InlineData(GraderKind.SecureCoding, "secure-coding")]
    [InlineData(GraderKind.TestWriting, "test-writing")]
    public void ToWireName_Should_MatchProblemYaml_When_Mapped(GraderKind kind, string expected)
    {
        kind.ToWireName().ShouldBe(expected);
    }

    [Fact]
    public void ToWireName_Should_CoverEveryGraderKind_When_EnumGrows()
    {
        Enum.GetValues<GraderKind>().Select(k => k.ToWireName()).ShouldBeUnique();
    }
}
