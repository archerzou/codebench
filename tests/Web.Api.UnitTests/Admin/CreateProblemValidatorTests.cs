using FluentValidation.Results;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

/// <summary>The seed-file authoring rules, applied to an author's content (ProblemContentValidator).</summary>
public sealed class CreateProblemValidatorTests
{
    private static readonly CreateProblem.Validator Validator = new();

    private static ValidationResult Validate(ProblemContent content) => Validator.Validate(new CreateProblem.Command(content));

    public static TheoryData<string, ProblemContent> Invalid => new()
    {
        { "Content.Slug", Content("Sum_Of_Evens") },
        { "Content.Slug", Content("") },
        { "Content.Slug", Content(new string('a', 65)) },
        { "Content.Title", Content("ok") with { Title = " " } },
        { "Content.Track", Content("ok") with { Track = (Track)99 } },
        { "Content.Signature", Content("ok") with { Signature = "" } },
        { "Content.StatementMarkdown", Content("ok") with { StatementMarkdown = "" } },
        { "Content.StarterCode", Content("ok") with { StarterCode = new string('x', ProblemContentValidator.MaxTextLength + 1) } },
        { "Content.ReferenceSolution", Content("ok") with { ReferenceSolution = "" } },
        { "Content.SortOrder", Content("ok") with { SortOrder = -1 } },
        { "Content.Tags", Content("ok", tags: [.. Enumerable.Range(0, 11).Select(i => $"t{i}")]) },
        { "Content.Tags[0]", Content("ok", tags: ["Not Kebab"]) },
        { "Content.Limits.TimeoutSeconds", Content("ok") with { Limits = new ProblemLimits(0, 256) } },
        { "Content.Limits.MemoryMb", Content("ok") with { Limits = new ProblemLimits(10, 8192) } },
        { "Content.PlanRulesJson", Content("ok") with { PlanRulesJson = """{"noSeqScan":true}""" } },
        { "Content.MetricsJson", Content("ok") with { MetricsJson = "not json" } }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Validate_Should_Fail_When_ContentBreaksAnAuthoringRule(string property, ProblemContent content)
    {
        Validate(content).Errors.ShouldContain(e => e.PropertyName == property);
    }

    [Fact]
    public void Validate_Should_Pass_When_ContentIsComplete()
    {
        ValidationResult result = Validate(Content("sum-of-evens") with { PlanRulesJson = "[]", MetricsJson = """[{"name":"nesting","max":2}]""" });

        result.IsValid.ShouldBeTrue(string.Join("; ", result.Errors));
    }

    [Fact]
    public void Validate_Should_ReportNotThrow_When_TagsAreNull()
    {
        // PR #61 review: without Cascade(Stop) the count check dereferenced null → 500 instead of 400.
        ValidationResult result = Validate(Content("ok") with { Tags = null! });

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Content.Tags");
    }

    [Theory]
    [InlineData(GraderKind.Algorithms)]
    [InlineData(GraderKind.Refactoring)]   // may be "", never null: the column is required
    public void Validate_Should_Fail_When_ReferenceIsNull(GraderKind grader)
    {
        ValidationResult result = Validate(Content("ok") with { GraderKind = grader, ReferenceSolution = null! });

        result.Errors.ShouldContain(e => e.PropertyName == "Content.ReferenceSolution");
    }

    [Fact]
    public void Validate_Should_AllowNoReference_When_RefactoringProblem()
    {
        ProblemContent content = Content("shipping-cost") with { GraderKind = GraderKind.Refactoring, ReferenceSolution = "" };

        Validate(content).IsValid.ShouldBeTrue();
    }
}
