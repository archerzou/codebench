namespace Web.Api.Features.Problems;

/// <summary>A validation run: waiting for the worker, then Passed (reference Accepted) or Failed (any other outcome).</summary>
public enum ProblemValidationStatus
{
    Pending,
    Passed,
    Failed
}
