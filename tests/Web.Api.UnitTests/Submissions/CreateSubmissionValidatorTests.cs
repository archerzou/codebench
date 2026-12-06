using FluentValidation.Results;
using Web.Api.Features.Submissions;

namespace Web.Api.UnitTests.Submissions;

/// <summary>A problem id, and code that isn't blank and fits <c>Submission.MaxCodeLength</c>.</summary>
public sealed class CreateSubmissionValidatorTests
{
    private static readonly CreateSubmission.Validator Validator = new();

    public static TheoryData<string, Guid, string> Invalid => new()
    {
        { "ProblemId", Guid.Empty, "code" },
        { "Code", Guid.NewGuid(), "" },
        { "Code", Guid.NewGuid(), "   " },
        { "Code", Guid.NewGuid(), new string('x', Submission.MaxCodeLength + 1) }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Validate_Should_Fail_When_InputIsInvalid(string property, Guid problemId, string code)
    {
        ValidationResult result = Validator.Validate(new CreateSubmission.Command(problemId, code));

        result.Errors.ShouldContain(e => e.PropertyName == property);
    }

    [Fact]
    public void Validate_Should_Pass_When_CodeIsExactlyAtTheLimit()
    {
        string code = new('x', Submission.MaxCodeLength);

        Validator.Validate(new CreateSubmission.Command(Guid.NewGuid(), code)).IsValid.ShouldBeTrue();
    }
}
