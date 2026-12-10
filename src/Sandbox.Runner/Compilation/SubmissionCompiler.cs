using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeBench.Sandbox.Runner.Compilation;

/// <summary>
/// Compiles a submission (or the reference solution) in memory with Roslyn against <see cref="AllowedReferences"/>
/// (2.7.2, guide 03). The same implicit usings as an SDK project (<c>System</c>, <c>System.Collections.Generic</c>,
/// <c>System.Linq</c>, <c>System.Text</c>), so starter code compiles as written; Release optimisation, so timings mean
/// something; no <c>unsafe</c>. Errors are reported against the user's own lines only, 1-based, capped.
/// </summary>
internal static class SubmissionCompiler
{
    internal const int MaxReportedErrors = 25;

    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Text;
        """;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly CSharpCompilationOptions Options = new(
        OutputKind.DynamicallyLinkedLibrary,
        optimizationLevel: OptimizationLevel.Release,
        nullableContextOptions: NullableContextOptions.Enable,
        allowUnsafe: false,
        concurrentBuild: false);

    public static CompileOutcome Compile(string code, string assemblyName)
    {
        ArgumentNullException.ThrowIfNull(code);

        SyntaxTree userTree = CSharpSyntaxTree.ParseText(code, ParseOptions, path: "Solution.cs", encoding: Encoding.UTF8);
        SyntaxTree usingsTree = CSharpSyntaxTree.ParseText(ImplicitUsings, ParseOptions, path: "ImplicitUsings.cs", encoding: Encoding.UTF8);

        var compilation = CSharpCompilation.Create(assemblyName, [usingsTree, userTree], AllowedReferences.All, Options);

        using var image = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(image);
        if (result.Success)
        {
            return CompileOutcome.Success(image.ToArray());
        }

        return CompileOutcome.Failure(Format(result.Diagnostics, userTree));
    }

    /// <summary><c>(3,17): error CS1002: ; expected</c> — the shape compilers and IDEs use, so learners recognise it.</summary>
    private static string Format(IEnumerable<Diagnostic> diagnostics, SyntaxTree userTree)
    {
        Diagnostic[] errors = [.. diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .OrderBy(d => d.Location.SourceTree == userTree ? 0 : 1)
            .ThenBy(d => d.Location.SourceSpan.Start)];

        var text = new StringBuilder();
        foreach (Diagnostic error in errors.Take(MaxReportedErrors))
        {
            string where = string.Empty;
            if (error.Location.SourceTree == userTree)
            {
                FileLinePositionSpan span = error.Location.GetLineSpan();
                where = string.Create(CultureInfo.InvariantCulture,
                    $"({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1}): ");
            }

            text.Append(where).Append("error ").Append(error.Id).Append(": ")
                .AppendLine(error.GetMessage(CultureInfo.InvariantCulture));
        }

        if (errors.Length > MaxReportedErrors)
        {
            text.Append(CultureInfo.InvariantCulture, $"… and {errors.Length - MaxReportedErrors} more errors").AppendLine();
        }

        return text.ToString().TrimEnd();
    }
}
