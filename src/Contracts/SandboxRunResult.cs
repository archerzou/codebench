namespace CodeBench.Contracts;

/// <summary>
/// What the sandbox runner prints between the <see cref="RunnerProtocol"/> markers. The worker adds the submission id
/// and completion time to turn it into a <see cref="GradeCompleted"/>. <see cref="Verdict"/> is a <see cref="Verdicts"/> value.
/// </summary>
public sealed record SandboxRunResult(string Verdict, string? CompilerOutput, IReadOnlyList<TestOutcome> Tests);
