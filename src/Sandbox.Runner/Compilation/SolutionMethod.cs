using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeBench.Sandbox.Runner.Compilation;

/// <summary>
/// The method under test (2.7.3): <c>public class Solution</c> and the method named in <c>Problem.Signature</c> with
/// the same number of parameters. A fresh <c>Solution</c> per invocation, so instance state can't leak between runs.
/// </summary>
internal sealed class SolutionMethod
{
    private readonly Type _solution;

    private SolutionMethod(Type solution, MethodInfo method)
    {
        _solution = solution;
        Method = method;
        Invoker = MethodInvoker.Create(method);
    }

    public MethodInfo Method { get; }

    /// <summary>Low-overhead invoker (no argument-array allocation for up to four arguments).</summary>
    public MethodInvoker Invoker { get; }

    public IReadOnlyList<Type> ParameterTypes => [.. Method.GetParameters().Select(p => p.ParameterType)];

    public object? NewTarget() => Method.IsStatic ? null : Activator.CreateInstance(_solution);

    /// <summary>The method name and parameter count declared by a signature such as <c>public long SumOfEvens(int[] nums)</c>.</summary>
    public static (string Name, int ParameterCount)? ParseSignature(string signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return null;
        }

        MemberDeclarationSyntax? member = SyntaxFactory.ParseMemberDeclaration(signature.Trim().TrimEnd(';') + ";");
        return member is MethodDeclarationSyntax { ParameterList: var parameters } method
            ? (method.Identifier.ValueText, parameters.Parameters.Count)
            : null;
    }

    /// <summary>Finds the method, or explains (to the learner) why it can't.</summary>
    public static SolutionMethod? Find(Assembly assembly, string signature, out string? error)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        if (ParseSignature(signature) is not { } expected)
        {
            throw new InvalidOperationException($"The problem's signature '{signature}' is not a method declaration.");
        }

        Type[] candidates = [.. LoadableTypes(assembly).Where(t => t is { Name: "Solution", IsClass: true, IsPublic: true })];
        if (candidates.Length != 1)
        {
            error = candidates.Length == 0
                ? "Your code must declare a public class Solution."
                : "Your code declares more than one public class Solution.";
            return null;
        }

        Type solution = candidates[0];
        MethodInfo[] methods = [.. solution
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == expected.Name && m.GetParameters().Length == expected.ParameterCount)];
        if (methods.Length != 1)
        {
            error = methods.Length == 0
                ? $"Solution must have a public method matching: {signature.Trim()}"
                : $"Solution has more than one public {expected.Name} with {expected.ParameterCount} parameter(s).";
            return null;
        }

        if (!methods[0].IsStatic && solution.GetConstructor(Type.EmptyTypes) is null)
        {
            error = "Solution needs a public parameterless constructor.";
            return null;
        }

        error = null;
        return new SolutionMethod(solution, methods[0]);
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }
}
