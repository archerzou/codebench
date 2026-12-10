namespace CodeBench.Contracts;

/// <summary>
/// What the worker writes to a sandbox runner's stdin (one JSON document): the bundle of the version being graded, the
/// learner's code, and whether hidden tests run (a Submit) or only visible ones (a Run).
/// </summary>
public sealed record SandboxRunRequest(ProblemBundle Bundle, string Code, bool IncludeHidden);
