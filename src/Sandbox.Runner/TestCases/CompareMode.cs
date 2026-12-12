namespace CodeBench.Sandbox.Runner.TestCases;

/// <summary>How a returned value is compared with the expected one (bundle <c>compare</c>: exact · unordered · unorderedNested · approx).</summary>
internal enum CompareMode
{
    Exact,
    Unordered,
    UnorderedNested,
    Approx
}
