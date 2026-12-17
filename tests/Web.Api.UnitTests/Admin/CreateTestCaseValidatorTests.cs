using FluentValidation.Results;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;

namespace Web.Api.UnitTests.Admin;

/// <summary>The seed-file test rules (TestCaseContentValidator), so a bad test is a 400, never a failed save.</summary>
public sealed class CreateTestCaseValidatorTests
{
    private static readonly CreateTestCase.Validator Validator = new();

    private static TestCaseContent Valid() => new() { Name = "Example", ArgsJson = "[[1,2,3]]", ExpectedJson = "6" };

    private static ValidationResult Validate(TestCaseContent content, Guid? problemId = null) =>
        Validator.Validate(new CreateTestCase.Command(problemId ?? Guid.NewGuid(), content));

    public static TheoryData<string, TestCaseContent> Invalid => new()
    {
        { "Content.Name", Valid() with { Name = " " } },
        { "Content.Name", Valid() with { Name = new string('n', 201) } },
        { "Content.Name", Valid() with { Name = " Example" } },   // would collide with "Example" once results are trimmed
        { "Content.ArgsJson", Valid() with { ArgsJson = "" } },
        { "Content.ArgsJson", Valid() with { ArgsJson = "{\"nums\":[1]}" } },    // an object, not one item per parameter
        { "Content.ArgsJson", Valid() with { ArgsJson = "[1," } },
        { "Content.expected", Valid() with { ExpectedJson = null } },              // neither
        { "Content.expected", Valid() with { ExpectedException = "ArgumentException" } },   // both
        { "Content.ExpectedJson", Valid() with { ExpectedJson = "{oops" } },
        { "Content.Compare", Valid() with { Compare = (CompareMode)42 } },
        { "Content.TimeBudgetMs", Valid() with { TimeBudgetMs = 0 } },
        { "Content.AllocBudgetBytes", Valid() with { AllocBudgetBytes = -1 } }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Validate_Should_Fail_When_TestBreaksARule(string property, TestCaseContent content)
    {
        Validate(content).Errors.ShouldContain(e => e.PropertyName == property);
    }

    [Fact]
    public void Validate_Should_Fail_When_ProblemIdIsEmpty()
    {
        Validate(Valid(), Guid.Empty).Errors.ShouldContain(e => e.PropertyName == "ProblemId");
    }

    [Fact]
    public void Validate_Should_Pass_When_TestIsWellFormed()
    {
        Validate(Valid() with { Compare = CompareMode.Unordered, TimeBudgetMs = 50, AllocBudgetBytes = 0 }).IsValid.ShouldBeTrue();
        Validate(Valid() with { ExpectedJson = null, ExpectedException = "ArgumentException" }).IsValid.ShouldBeTrue();
        Validate(Valid() with { ArgsJson = """[{"$gen":"randomInts","n":100000}]""", ExpectedJson = """{"$ref":"reference"}""" })
            .IsValid.ShouldBeTrue();
    }
}
