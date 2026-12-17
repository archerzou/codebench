using System.Security.Cryptography;
using System.Text;
using CodeBench.Contracts;
using Web.Api.Features.Problems;
using Web.Api.Messaging;

namespace Web.Api.Features.Admin;

/// <summary>
/// What a validation run graded, as one value (3A.4): SHA-256 over the draft's bundle (content, all tests in order, limits,
/// signature) and the code under test. Test edits don't touch the problem row (3A.3), so the problem's <c>xmin</c> alone
/// can't say whether a validation still describes the draft; this can. <c>ValidateProblem</c> stores it,
/// <c>PublishProblem</c> recomputes it and accepts only a passing validation with the same value.
/// </summary>
internal static class ProblemFingerprint
{
    public sealed record Snapshot(ProblemBundle Bundle, string Code, string Fingerprint);

    /// <summary>The reference solution; a refactoring problem may have none, and then its starter is the reference.</summary>
    public static string CodeUnderTest(Problem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return string.IsNullOrWhiteSpace(problem.ReferenceSolution) ? problem.StarterCode : problem.ReferenceSolution;
    }

    public static Snapshot Of(Problem problem, IReadOnlyList<TestCase> tests)
    {
        ProblemBundle bundle = ProblemBundlePublisher.Build(problem, tests);
        string code = CodeUnderTest(problem);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(ProblemBundlePublisher.Serialize(bundle));
        hash.AppendData([0]);
        hash.AppendData(Encoding.UTF8.GetBytes(code));

        return new Snapshot(bundle, code, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }
}
