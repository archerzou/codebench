using Web.Api.Common;

namespace Web.Api.Features.Problems;

public static class TestCaseErrors
{
    /// <summary>Missing, or not a test of the given problem (a foreign id is as missing as an unknown one).</summary>
    public static Error NotFound(Guid testId) => Error.NotFound(
        "TestCases.NotFound",
        $"The test with the Id = '{testId}' was not found on this problem");

    /// <summary>Results are matched by test name, so names are unique within a problem.</summary>
    public static Error NameTaken(string name) => Error.Conflict(
        "TestCases.NameTaken",
        $"This problem already has a test named '{name}'");

    public static readonly Error OrderMismatch = Error.Problem(
        "TestCases.OrderMismatch",
        "The new order must list every test of this problem exactly once. Reload the tests and try again.");
}
