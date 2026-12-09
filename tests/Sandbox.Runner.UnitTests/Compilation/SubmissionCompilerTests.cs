using CodeBench.Sandbox.Runner.Compilation;

namespace Sandbox.Runner.UnitTests.Compilation;

/// <summary>2.7.2: Roslyn compile with implicit usings and the reference allow-list; errors with line/column.</summary>
public sealed class SubmissionCompilerTests
{
    [Fact]
    public void Compile_Should_SucceedWithImplicitUsings_When_CodeIsValid()
    {
        // Uses List<T>, LINQ and StringBuilder without a single using — as starter code does.
        const string Code = """
            public class Solution
            {
                public int F(int[] xs) => new List<int>(xs).Where(x => x > 0).Count() + new StringBuilder("a").Length;
            }
            """;

        CompileOutcome outcome = SubmissionCompiler.Compile(Code, "Test");

        outcome.Succeeded.ShouldBeTrue(outcome.Errors);
        outcome.Image.ShouldNotBeEmpty();
    }

    [Fact]
    public void Compile_Should_ReportLineAndColumn_When_CodeHasASyntaxError()
    {
        const string Code = """
            public class Solution
            {
                public int F() { return 1 }
            }
            """;

        CompileOutcome outcome = SubmissionCompiler.Compile(Code, "Test");

        outcome.Succeeded.ShouldBeFalse();
        outcome.Errors.ShouldNotBeNull().ShouldStartWith("(3,31): error CS1002: ; expected");   // 1-based, at the "}" that needs a ";" before it
    }

    [Fact]
    public void Compile_Should_RejectAssembliesOutsideTheAllowList_When_Referenced()
    {
        const string Code = """
            public class Solution
            {
                public int F() => new System.Net.Http.HttpClient().GetHashCode();
            }
            """;

        CompileOutcome outcome = SubmissionCompiler.Compile(Code, "Test");

        outcome.Succeeded.ShouldBeFalse();
        outcome.Errors.ShouldNotBeNull().ShouldContain("CS0234");   // System.Net.Http isn't referenced: no such namespace
    }

    [Fact]
    public void Compile_Should_RejectUnsafeCode_When_Present()
    {
        const string Code = """
            public class Solution
            {
                public unsafe int F(int* p) => *p;
            }
            """;

        CompileOutcome outcome = SubmissionCompiler.Compile(Code, "Test");

        outcome.Succeeded.ShouldBeFalse();
        outcome.Errors.ShouldNotBeNull().ShouldContain("CS0227");   // unsafe code requires /unsafe
    }

    [Fact]
    public void Compile_Should_CapTheReportedErrors_When_ThereAreMany()
    {
        string many = "public class Solution { " + string.Concat(Enumerable.Range(0, 60).Select(i => $"int f{i}() {{ return x{i}; }} ")) + "}";

        CompileOutcome outcome = SubmissionCompiler.Compile(many, "Test");

        outcome.Errors.ShouldNotBeNull().Split('\n').Length.ShouldBe(SubmissionCompiler.MaxReportedErrors + 1);
        outcome.Errors.ShouldContain("and 35 more errors");
    }
}
