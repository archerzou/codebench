namespace CodeBench.Sandbox.Runner.Compilation;

/// <summary>Either the emitted assembly image or the user-facing error list (<c>(line,col): error CSxxxx: …</c>).</summary>
internal sealed record CompileOutcome(byte[]? Image, string? Errors)
{
    public bool Succeeded => Image is not null;

    public static CompileOutcome Success(byte[] image) => new(image, null);

    public static CompileOutcome Failure(string errors) => new(null, errors);
}
