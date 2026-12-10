using System.Reflection;
using CodeBench.Sandbox.Runner.Compilation;

namespace Sandbox.Runner.UnitTests.Compilation;

/// <summary>2.7.3: <c>Solution</c> + the method from the signature, loaded into a collectible context.</summary>
public sealed class SolutionMethodTests
{
    private static Assembly Load(string code)
    {
        CompileOutcome outcome = SubmissionCompiler.Compile(code, "Test");
        outcome.Succeeded.ShouldBeTrue(outcome.Errors);
        return new SubmissionLoadContext("test").LoadImage(outcome.Image!);
    }

    [Theory]
    [InlineData("public long SumOfEvens(int[] nums)", "SumOfEvens", 1)]
    [InlineData("public IList<string> TopK(string[] words, int k)", "TopK", 2)]
    [InlineData("public int[][] Merge(int[][] windows);", "Merge", 1)]
    public void ParseSignature_Should_ReadNameAndArity_When_SignatureIsAMethod(string signature, string name, int count)
    {
        SolutionMethod.ParseSignature(signature).ShouldBe((name, count));
    }

    [Theory]
    [InlineData("")]
    [InlineData("public int Count { get; }")]
    public void ParseSignature_Should_ReturnNull_When_NotAMethod(string signature)
    {
        SolutionMethod.ParseSignature(signature).ShouldBeNull();
    }

    [Fact]
    public void Find_Should_LocateTheMethodInACollectibleContext_When_Present()
    {
        Assembly assembly = Load("public class Solution { public long SumOfEvens(int[] nums) => nums.Length; }");

        var method = SolutionMethod.Find(assembly, "public long SumOfEvens(int[] nums)", out string? error);

        error.ShouldBeNull();
        method.ShouldNotBeNull().Method.Name.ShouldBe("SumOfEvens");
        method.ParameterTypes.ShouldBe([typeof(int[])]);
        assembly.IsCollectible.ShouldBeTrue();
    }

    [Theory]
    [InlineData("public class Other { }", "public class Solution")]
    [InlineData("public class Solution { public long Wrong(int[] nums) => 0; }", "matching: public long SumOfEvens(int[] nums)")]
    [InlineData("public class Solution { public long SumOfEvens(int[] a) => 0; public long SumOfEvens(long[] a) => 0; }", "more than one")]
    [InlineData("public class Solution { public Solution(int x) { } public long SumOfEvens(int[] nums) => 0; }", "parameterless constructor")]
    public void Find_Should_ExplainToTheLearner_When_TheMethodCannotBeUsed(string code, string expectedError)
    {
        var method = SolutionMethod.Find(Load(code), "public long SumOfEvens(int[] nums)", out string? error);

        method.ShouldBeNull();
        error.ShouldNotBeNull().ShouldContain(expectedError);
    }
}
