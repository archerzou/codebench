using System.Text.Json;
using CodeBench.Sandbox.Runner.TestCases;

namespace Sandbox.Runner.UnitTests.TestCases;

/// <summary>2.7.4: JSON args bind to the parameter types; generators expand once; each Bind is a fresh copy.</summary>
public sealed class ArgumentBinderTests
{
    private static ArgumentBinder Binder(string args, params Type[] types) =>
        new(ArgumentBinder.Resolve(JsonElement.Parse(args)), types);

    [Fact]
    public void Bind_Should_DeserializeEachArgumentToItsParameterType_When_Bound()
    {
        object?[] bound = Binder("""[[1,2,3], "go", [[1,6],[8,10]], ["a","b"], 2]""",
            typeof(int[]), typeof(string), typeof(int[][]), typeof(IList<string>), typeof(int)).Bind();

        ((int[])bound[0]!).ShouldBe([1, 2, 3]);
        bound[1].ShouldBe("go");
        ((int[][])bound[2]!)[1].ShouldBe([8, 10]);
        ((IList<string>)bound[3]!).ShouldBe(["a", "b"]);
        bound[4].ShouldBe(2);
    }

    [Fact]
    public void Bind_Should_ReturnAFreshCopy_When_CalledAgain()
    {
        ArgumentBinder binder = Binder("[[3,1,2]]", typeof(int[]));

        int[] first = (int[])binder.Bind()[0]!;
        Array.Sort(first);   // a solution sorting its input in place
        int[] second = (int[])binder.Bind()[0]!;

        second.ShouldBe([3, 1, 2]);
    }

    [Fact]
    public void Resolve_Should_ExpandGenerators_When_ArgsContainGen()
    {
        IReadOnlyList<JsonElement> resolved = ArgumentBinder.Resolve(
            JsonElement.Parse("""[{"$gen":"randomInts","count":200000,"min":-1000,"max":1000,"seed":42}, 3]"""));

        resolved[0].GetArrayLength().ShouldBe(200_000);
        resolved[1].GetInt32().ShouldBe(3);
    }

    [Theory]
    [InlineData("[[1,2]]", 2)]
    [InlineData("""{"not":"an array"}""", 1)]
    public void Binder_Should_RejectMalformedArgs_When_TheyDoNotFitTheMethod(string args, int parameterCount)
    {
        Should.Throw<InvalidDataException>(() => Binder(args, [.. Enumerable.Repeat(typeof(int[]), parameterCount)]));
    }
}
