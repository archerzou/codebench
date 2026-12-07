namespace CodeBench.Contracts;

/// <summary>Sandbox limits for one run of a <see cref="ProblemBundle"/>'s problem.</summary>
public sealed record BundleLimits(int TimeoutSeconds, int MemoryMb);
