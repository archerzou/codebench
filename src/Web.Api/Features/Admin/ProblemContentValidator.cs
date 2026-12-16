using System.Text.Json;
using FluentValidation;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// Content rules for a problem an author creates or edits (<c>CreateProblem</c>, <c>UpdateProblem</c>). The same
/// authoring rules as a seed file (<c>ProblemDefinitionValidator</c>): kebab-case slug and tags, lengths, limits,
/// JSON lists. Tests are edited separately (3A.3), so "at least one visible test" is checked at Validate/Publish (3A.4).
/// </summary>
internal sealed class ProblemContentValidator : AbstractValidator<ProblemContent>
{
    /// <summary>Upper bound for the long text fields (statement, starter, reference, schema, seed, model).</summary>
    public const int MaxTextLength = 64_000;

    private const string KebabCase = "^[a-z0-9]+(-[a-z0-9]+)*$";

    public ProblemContentValidator()
    {
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(64).Matches(KebabCase)
            .WithMessage("slug must be lowercase kebab-case (NM-09)");
        RuleFor(c => c.Title).NotEmpty().MaximumLength(200);
        RuleFor(c => c.Track).IsInEnum();
        RuleFor(c => c.Difficulty).IsInEnum();
        RuleFor(c => c.GraderKind).IsInEnum();
        RuleFor(c => c.Signature).NotEmpty().MaximumLength(500);
        RuleFor(c => c.StatementMarkdown).NotEmpty().MaximumLength(MaxTextLength);
        RuleFor(c => c.StarterCode).NotEmpty().MaximumLength(MaxTextLength);
        RuleFor(c => c.ReferenceSolution).NotEmpty().When(c => c.GraderKind != GraderKind.Refactoring)
            .WithMessage("referenceSolution is required (only refactoring problems may omit it; their starter is the reference)");
        // Never null (the column is required): refactoring problems may send "", not null.
        RuleFor(c => c.ReferenceSolution).NotNull().MaximumLength(MaxTextLength);
        RuleFor(c => c.SortOrder).GreaterThanOrEqualTo(0);

        // Stop after NotNull: the count check would dereference a null list (→ 500 instead of 400).
        RuleFor(c => c.Tags).Cascade(CascadeMode.Stop).NotNull().Must(t => t.Count <= 10).WithMessage("at most 10 tags");
        RuleForEach(c => c.Tags).NotEmpty().MaximumLength(32).Matches(KebabCase).WithMessage("tags are lowercase kebab-case");

        RuleFor(c => c.Limits).NotNull();
        RuleFor(c => c.Limits.TimeoutSeconds).InclusiveBetween(1, 120).When(c => c.Limits is not null);
        RuleFor(c => c.Limits.MemoryMb).InclusiveBetween(32, 4096).When(c => c.Limits is not null);

        RuleFor(c => c.Schema).MaximumLength(MaxTextLength);
        RuleFor(c => c.SeedSql).MaximumLength(MaxTextLength);
        RuleFor(c => c.Model).MaximumLength(MaxTextLength);
        RuleFor(c => c.PlanRulesJson).Must(BeJsonArrayOrAbsent).WithMessage("planRulesJson must be a JSON list");
        RuleFor(c => c.MetricsJson).Must(BeJsonArrayOrAbsent).WithMessage("metricsJson must be a JSON list");
    }

    private static bool BeJsonArrayOrAbsent(string? json)
    {
        if (json is null)
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
