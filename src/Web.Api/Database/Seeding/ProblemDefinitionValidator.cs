using System.Text.Json;
using FluentValidation;
using Web.Api.Features.Problems;

namespace Web.Api.Database.Seeding;

/// <summary>
/// Content rules for a seed file, checked before anything is written. Mirrors the entity and database
/// guards (TestCase expectation XOR, budgets) and adds authoring rules (kebab slug, at least one visible example).
/// </summary>
internal sealed class ProblemDefinitionValidator : AbstractValidator<ProblemDefinition>
{
    private const string KebabCase = "^[a-z0-9]+(-[a-z0-9]+)*$";

    public ProblemDefinitionValidator()
    {
        RuleFor(d => d.Slug).NotEmpty().MaximumLength(64).Matches(KebabCase)
            .WithMessage("slug must be lowercase kebab-case (NM-09)");
        RuleFor(d => d.Title).NotEmpty().MaximumLength(200);
        RuleFor(d => d.Track).Must(BeEnum<Track>).WithMessage(d => $"unknown track '{d.Track}'");
        RuleFor(d => d.Difficulty).Must(BeEnum<Difficulty>).WithMessage(d => $"unknown difficulty '{d.Difficulty}'");
        RuleFor(d => d.Grader ?? d.Track).Must(BeEnum<GraderKind>).OverridePropertyName("grader")
            .WithMessage(d => $"unknown grader '{d.Grader ?? d.Track}'");
        RuleFor(d => d.Signature).NotEmpty().MaximumLength(500);
        RuleFor(d => d.Statement).NotEmpty();
        RuleFor(d => d.Starter).NotEmpty();
        RuleFor(d => d.Reference).NotEmpty()
            .When(d => !ProblemEnums.TryParse(d.Grader ?? d.Track, out GraderKind kind) || kind != GraderKind.Refactoring)
            .WithMessage("reference is required (only refactoring problems may omit it; their starter is the reference)");
        RuleFor(d => d.SortOrder).GreaterThanOrEqualTo(0);
        RuleFor(d => d.Tags).Must(t => t.Count <= 10).WithMessage("at most 10 tags");
        RuleForEach(d => d.Tags).NotEmpty().Matches(KebabCase).WithMessage("tags are lowercase kebab-case");

        RuleFor(d => d.Limits!.TimeoutSeconds).InclusiveBetween(1, 120).When(d => d.Limits is not null);
        RuleFor(d => d.Limits!.MemoryMb).InclusiveBetween(32, 4096).When(d => d.Limits is not null);

        RuleFor(d => d.PlanRules).Must(BeArrayOrAbsent).WithMessage("planRules must be a list");
        RuleFor(d => d.Metrics).Must(BeArrayOrAbsent).WithMessage("metrics must be a list");

        RuleFor(d => d.Tests).NotEmpty().WithMessage("at least one test is required");
        // A bare "- " under tests: deserializes to a null entry (nullable annotations don't reach list items): a content
        // error, not a crash in the rules below (PR #63 review). Those rules skip null entries.
        RuleFor(d => d.Tests).Must(t => t.All(test => test is not null))
            .WithMessage("tests must not contain empty entries");
        RuleFor(d => d.Tests).Must(t => t.Any(test => test is { Hidden: false })).When(d => d.Tests.Count > 0)
            .WithMessage("at least one visible test is required (shown as the example)");
        RuleFor(d => d.Tests)
            .Must(HaveUniqueNames)
            .WithMessage("test names must be unique (results are matched by name)");
        RuleForEach(d => d.Tests).SetValidator(new TestDefinitionValidator());
    }

    private static bool BeEnum<TEnum>(string? value)
        where TEnum : struct, Enum => ProblemEnums.TryParse<TEnum>(value, out _);

    private static bool BeArrayOrAbsent(JsonElement? value) => value is null || value.Value.ValueKind == JsonValueKind.Array;

    private static bool HaveUniqueNames(IReadOnlyList<TestDefinition> tests)
    {
        List<string> names = [.. tests.Where(test => test is not null).Select(test => test.Name.Trim())];
        return names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;
    }

    private sealed class TestDefinitionValidator : AbstractValidator<TestDefinition>
    {
        public TestDefinitionValidator()
        {
            RuleFor(t => t.Name).NotEmpty().MaximumLength(200);
            RuleFor(t => t.Args.ValueKind).Equal(JsonValueKind.Array).OverridePropertyName("args")
                .WithMessage(t => $"test '{t.Name}': args must be a list (one item per parameter)");
            RuleFor(t => t)
                .Must(t => t.HasExpected != !string.IsNullOrWhiteSpace(t.ExpectedException))   // an explicit null counts
                .OverridePropertyName("expected")
                .WithMessage(t => $"test '{t.Name}': needs exactly one of expected / expectedException");
            RuleFor(t => t.Compare).Must(c => c is null || ProblemEnums.TryParse<CompareMode>(c, out _))
                .WithMessage(t => $"test '{t.Name}': unknown compare '{t.Compare}' (exact, unordered, unorderedNested, approx)");
            RuleFor(t => t.TimeBudgetMs).GreaterThan(0).When(t => t.TimeBudgetMs is not null);
            RuleFor(t => t.AllocBudgetBytes).GreaterThanOrEqualTo(0).When(t => t.AllocBudgetBytes is not null);
        }
    }
}
