using System.Text.Json;
using CodeBench.Sandbox.Runner.TestCases;

namespace Sandbox.Runner.UnitTests.TestCases;

/// <summary>2.7.5 / 2.7.8: every generator is deterministic for a seed, respects its parameters, and rejects bad specs.</summary>
public sealed class GeneratorsTests
{
    private static JsonElement Generate(string spec) => Generators.Generate(JsonElement.Parse(spec));

    [Theory]
    [InlineData("""{"$gen":"randomInts","count":1000,"min":-1000,"max":1000,"seed":42}""")]
    [InlineData("""{"$gen":"sortedInts","count":1000,"min":0,"max":50,"seed":1}""")]
    [InlineData("""{"$gen":"randomStrings","length":500,"alphabet":"abc","seed":7}""")]
    [InlineData("""{"$gen":"randomStrings","length":5,"count":100,"seed":7}""")]
    [InlineData("""{"$gen":"randomIntervals","count":500,"maxStart":1000000,"maxLength":50,"seed":3}""")]
    public void Generate_Should_ProduceIdenticalData_When_CalledTwiceWithTheSameSeed(string spec)
    {
        JsonElement.DeepEquals(Generate(spec), Generate(spec)).ShouldBeTrue();
    }

    [Fact]
    public void Generate_Should_ProduceDifferentData_When_TheSeedDiffers()
    {
        JsonElement.DeepEquals(
            Generate("""{"$gen":"randomInts","count":100,"seed":1}"""),
            Generate("""{"$gen":"randomInts","count":100,"seed":2}""")).ShouldBeFalse();
    }

    [Fact]
    public void Generate_Should_MatchPinnedValues_When_SeedIsFixed()
    {
        // Pinned output: a change to the PRNG or a generator would silently change every $ref expectation.
        Generate("""{"$gen":"randomInts","count":5,"min":0,"max":9,"seed":42}""").GetRawText().ShouldBe("[3,1,8,4,0]");
    }

    [Fact]
    public void RandomInts_Should_StayWithinBounds_When_Generated()
    {
        int[] values = Generate("""{"$gen":"randomInts","count":10000,"min":-5,"max":5,"seed":9}""").Deserialize<int[]>()!;

        values.Length.ShouldBe(10_000);
        values.ShouldAllBe(v => v >= -5 && v <= 5);
        values.Distinct().Count().ShouldBe(11);   // every value in range shows up
    }

    [Fact]
    public void SortedInts_Should_BeAscending_When_Generated()
    {
        int[] values = Generate("""{"$gen":"sortedInts","count":1000,"min":0,"max":100,"seed":5}""").Deserialize<int[]>()!;

        values.ShouldBe(values.Order().ToArray());
    }

    [Fact]
    public void RandomStrings_Should_UseTheAlphabetAndLength_When_Generated()
    {
        string single = Generate("""{"$gen":"randomStrings","length":200,"alphabet":"xy","seed":2}""").GetString()!;
        string[] many = Generate("""{"$gen":"randomStrings","length":3,"count":4,"seed":2}""").Deserialize<string[]>()!;

        single.Length.ShouldBe(200);
        single.ShouldAllBe(c => c == 'x' || c == 'y');
        many.Length.ShouldBe(4);
        many.ShouldAllBe(s => s.Length == 3 && s.All(char.IsAsciiLetterLower));
    }

    [Fact]
    public void RandomIntervals_Should_HaveStartNotAfterEnd_When_Generated()
    {
        int[][] intervals = Generate("""{"$gen":"randomIntervals","count":1000,"maxStart":100,"maxLength":10,"seed":3}""")
            .Deserialize<int[][]>()!;

        intervals.Length.ShouldBe(1000);
        intervals.ShouldAllBe(w => w.Length == 2 && w[0] >= 0 && w[0] <= 100 && w[1] >= w[0] && w[1] - w[0] <= 10);
    }

    [Theory]
    [InlineData("""{"$gen":"randomFloats","count":3}""")]
    [InlineData("""{"$gen":"randomInts","count":-1}""")]
    [InlineData("""{"$gen":"randomInts","count":99000000}""")]
    [InlineData("""{"$gen":"randomInts","count":3,"min":5,"max":1}""")]
    public void Generate_Should_Reject_When_SpecIsInvalid(string spec)
    {
        Should.Throw<Exception>(() => Generate(spec));
    }
}
