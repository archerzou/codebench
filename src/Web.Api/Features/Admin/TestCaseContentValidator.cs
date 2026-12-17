using System.Text.Json;
using FluentValidation;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// Content rules for one data-driven test (<c>CreateTestCase</c>, <c>UpdateTestCase</c>). The same rules as a seed file's
/// test (<c>ProblemDefinitionValidator</c>), and the entity / database guards (<c>ck_test_cases_*</c>) up front, so an
/// author gets a 400 with a reason instead of a failed save.
/// </summary>
internal sealed class TestCaseContentValidator : AbstractValidator<TestCaseContent>
{
    /// <summary>Upper bound for args / expected JSON; large performance inputs belong in a generator (<c>{"$gen": …}</c>).</summary>
    public const int MaxJsonLength = 64_000;

    public TestCaseContentValidator()
    {
        // Results are matched by name, and the recorder trims what the worker sends: " A " would collide with "A".
        RuleFor(t => t.Name).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(200)
            .Must(name => string.Equals(name, name.Trim(), StringComparison.Ordinal))
            .WithMessage("name must not start or end with whitespace");

        RuleFor(t => t.ArgsJson).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(MaxJsonLength)
            .Must(json => JsonKind(json) == JsonValueKind.Array)
            .WithMessage("argsJson must be a JSON list, one item per parameter");

        RuleFor(t => t)
            .Must(t => string.IsNullOrWhiteSpace(t.ExpectedJson) != string.IsNullOrWhiteSpace(t.ExpectedException))
            .OverridePropertyName("expected")
            .WithMessage("needs exactly one of expectedJson / expectedException");
        RuleFor(t => t.ExpectedJson).MaximumLength(MaxJsonLength)
            .Must(json => JsonKind(json) is not null).When(t => !string.IsNullOrWhiteSpace(t.ExpectedJson))
            .WithMessage("expectedJson must be valid JSON");
        RuleFor(t => t.ExpectedException).MaximumLength(200);

        RuleFor(t => t.Compare).IsInEnum();
        RuleFor(t => t.TimeBudgetMs).GreaterThan(0).When(t => t.TimeBudgetMs is not null);
        RuleFor(t => t.AllocBudgetBytes).GreaterThanOrEqualTo(0).When(t => t.AllocBudgetBytes is not null);
    }

    /// <summary>The root kind of <paramref name="json"/>, or null when it isn't JSON.</summary>
    private static JsonValueKind? JsonKind(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
