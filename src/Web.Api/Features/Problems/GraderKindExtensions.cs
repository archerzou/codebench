namespace Web.Api.Features.Problems;

/// <summary>
/// The wire spelling of <see cref="GraderKind"/> in <c>GradeRequested.GraderKind</c>: the same kebab-case names as
/// <c>problem.yaml</c> (<c>grader: secure-coding</c>) and the worker's <c>Sandbox:Images</c> keys. Spelled out instead of
/// derived from member names, so renaming an enum member can't silently change what the worker receives.
/// </summary>
public static class GraderKindExtensions
{
    public static string ToWireName(this GraderKind kind) => kind switch
    {
        GraderKind.Algorithms => "algorithms",
        GraderKind.Database => "database",
        GraderKind.Refactoring => "refactoring",
        GraderKind.Architecture => "architecture",
        GraderKind.SecureCoding => "secure-coding",
        GraderKind.TestWriting => "test-writing",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown grader kind.")
    };
}
