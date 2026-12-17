using Web.Api.Features.Admin;

namespace Web.Api.UnitTests.Admin;

public sealed class ReorderTestCasesValidatorTests
{
    private static readonly ReorderTestCases.Validator Validator = new();

    [Fact]
    public void Validate_Should_Fail_When_ListIsEmptyOrNull()
    {
        Validator.Validate(new ReorderTestCases.Command(Guid.NewGuid(), [])).IsValid.ShouldBeFalse();
        Validator.Validate(new ReorderTestCases.Command(Guid.NewGuid(), null!)).IsValid.ShouldBeFalse();   // no NRE: Cascade(Stop)
    }

    [Fact]
    public void Validate_Should_Fail_When_ATestAppearsTwice()
    {
        var id = Guid.NewGuid();

        Validator.Validate(new ReorderTestCases.Command(Guid.NewGuid(), [id, Guid.NewGuid(), id]))
            .Errors.ShouldContain(e => e.ErrorMessage.Contains("only once"));
    }

    [Fact]
    public void Validate_Should_Pass_When_EachTestOnce()
    {
        Validator.Validate(new ReorderTestCases.Command(Guid.NewGuid(), [Guid.NewGuid(), Guid.NewGuid()])).IsValid.ShouldBeTrue();
    }
}
