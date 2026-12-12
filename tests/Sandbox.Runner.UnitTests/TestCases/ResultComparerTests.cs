using System.Text.Json;
using CodeBench.Sandbox.Runner.TestCases;

namespace Sandbox.Runner.UnitTests.TestCases;

/// <summary>2.7.4 / 2.7.8: every compare mode, matching and not matching (guide 09 table).</summary>
public sealed class ResultComparerTests
{
    private static JsonElement J(string json) => JsonElement.Parse(json);

    private static bool Equal(string expected, string actual, string mode)
    {
        ResultComparer.TryParseMode(mode, out CompareMode parsed).ShouldBeTrue();
        return ResultComparer.AreEqual(J(expected), J(actual), parsed);
    }

    [Theory]
    [InlineData("6", "6", true)]
    [InlineData("6", "7", false)]
    [InlineData("""["go","net"]""", """["go","net"]""", true)]
    [InlineData("""["go","net"]""", """["net","go"]""", false)]   // order matters
    [InlineData("""[[1,6],[8,10]]""", """[[1,6],[8,10]]""", true)]
    [InlineData("null", "0", false)]
    [InlineData("-1", "-1", true)]
    public void Exact_Should_RequireJsonEquality_When_Compared(string expected, string actual, bool equal)
    {
        Equal(expected, actual, "exact").ShouldBe(equal);
    }

    [Theory]
    [InlineData("[1,2,3]", "[3,1,2]", true)]
    [InlineData("[1,1,2]", "[1,2,2]", false)]   // multiset, not set
    [InlineData("[1,2]", "[1,2,3]", false)]
    [InlineData("[]", "[]", true)]
    [InlineData("[1]", "1", false)]             // not an array
    public void Unordered_Should_IgnoreTopLevelOrder_When_Compared(string expected, string actual, bool equal)
    {
        Equal(expected, actual, "unordered").ShouldBe(equal);
    }

    [Theory]
    [InlineData("[[1,6],[8,10]]", "[[8,10],[1,6]]", true)]
    [InlineData("[[1,6],[8,10]]", "[[6,1],[8,10]]", false)]   // inner order matters
    [InlineData("[[1,6]]", "[1,6]", false)]                  // elements must be arrays
    public void UnorderedNested_Should_IgnoreOuterButKeepInnerOrder_When_Compared(string expected, string actual, bool equal)
    {
        Equal(expected, actual, "unorderedNested").ShouldBe(equal);
    }

    [Theory]
    [InlineData("0.3", "0.30000000000000004", true)]
    [InlineData("1.0", "1.0000005", true)]
    [InlineData("1.0", "1.00001", false)]
    [InlineData("[1.5,2.5]", "[1.5000000001,2.4999999999]", true)]
    [InlineData("""{"x":1.0}""", """{"x":1.0000000001}""", true)]
    [InlineData("""{"x":1.0}""", """{"y":1.0}""", false)]
    [InlineData("1000000000.0", "1000000000.5", true)]   // relative tolerance for large values
    public void Approx_Should_AllowSmallNumericDifferences_When_Compared(string expected, string actual, bool equal)
    {
        Equal(expected, actual, "approx").ShouldBe(equal);
    }

    [Fact]
    public void Unordered_Should_HandleLargeInputsInLinearTime_When_Compared()
    {
        string expected = "[" + string.Join(",", Enumerable.Range(0, 50_000).Select(i => $"[{i},{i + 1}]")) + "]";
        string actual = "[" + string.Join(",", Enumerable.Range(0, 50_000).Reverse().Select(i => $"[{i},{i + 1}]")) + "]";

        Equal(expected, actual, "unorderedNested").ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("exact", true)]
    [InlineData("unorderedNested", true)]
    [InlineData("Exact", false)]
    [InlineData("fuzzy", false)]
    public void TryParseMode_Should_AcceptOnlyTheFourWireNames_When_Parsing(string? mode, bool valid)
    {
        ResultComparer.TryParseMode(mode, out _).ShouldBe(valid);
    }

    [Theory]
    [InlineData("[[1.0,2.0]]", "[[1,2]]", "unorderedNested", true)]          // authored 1.0 vs int result 1
    [InlineData("[1.50, 2e0]", "[2, 1.5]", "unordered", true)]
    [InlineData("""[{"a":1,"b":2}]""", """[{"b":2,"a":1}]""", "unordered", true)]   // property order
    [InlineData("[[1.0,2.0]]", "[[2,1]]", "unorderedNested", false)]        // inner order still matters
    [InlineData("[1, 1.0, 2]", "[1, 2, 2]", "unordered", false)]            // counts still matter
    public void Unordered_Should_CompareByValueNotSpelling_When_NumbersOrKeysAreWrittenDifferently(
        string expected, string actual, string mode, bool equal)
    {
        Equal(expected, actual, mode).ShouldBe(equal);
        if (mode == "unorderedNested" && equal)
        {
            Equal(expected, actual, "exact").ShouldBeTrue();   // consistent with exact
        }
    }

    [Fact]
    public void Canonical_Should_GiveEqualKeys_When_ValuesAreEqual()
    {
        ResultComparer.Canonical(J("[1.0, {\"b\": 2e0, \"a\": \"x\"}]"))
            .ShouldBe(ResultComparer.Canonical(J("[1, {\"a\": \"x\", \"b\": 2}]")));
    }
}
