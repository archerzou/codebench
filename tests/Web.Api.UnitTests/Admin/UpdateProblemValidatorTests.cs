using FluentValidation.Results;
using Web.Api.Features.Admin;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

/// <summary>An id, the If-Match version (DM-07), and content under the same rules as <c>CreateProblem</c>.</summary>
public sealed class UpdateProblemValidatorTests
{
    private static readonly UpdateProblem.Validator Validator = new();

    [Fact]
    public void Validate_Should_AskForIfMatch_When_VersionIsMissing()
    {
        ValidationResult result = Validator.Validate(new UpdateProblem.Command(Guid.NewGuid(), null, Content("ok")));

        result.Errors.ShouldContain(e => e.PropertyName == "ExpectedVersion" && e.ErrorMessage.Contains("If-Match"));
    }

    [Fact]
    public void Validate_Should_Fail_When_IdIsEmptyOrContentInvalid()
    {
        ValidationResult result = Validator.Validate(new UpdateProblem.Command(Guid.Empty, 7, Content("Bad Slug")));

        result.Errors.Select(e => e.PropertyName).ShouldBe(["Id", "Content.Slug"], ignoreOrder: true);
    }

    [Fact]
    public void Validate_Should_Pass_When_VersionAndContentAreGiven()
    {
        Validator.Validate(new UpdateProblem.Command(Guid.NewGuid(), 0, Content("sum-of-evens"))).IsValid.ShouldBeTrue();
    }
}
