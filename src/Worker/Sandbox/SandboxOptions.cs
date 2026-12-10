namespace CodeBench.Worker.Sandbox;

/// <summary>
/// <c>Sandbox</c> settings (2.9.2; compose sets <c>Sandbox__*</c>). Limits come from the job (<c>TimeoutSeconds</c>,
/// <c>MemoryMb</c>); these are the per-container constants and the image per grader kind.
/// </summary>
public sealed class SandboxOptions
{
    public const string SectionName = "Sandbox";

    /// <summary>OCI runtime: <c>runc</c>, or <c>runsc</c> where gVisor is installed (SB-01).</summary>
    public string Runtime { get; init; } = "runc";

    /// <summary>Sandboxes this worker runs at once — also the consumer's <c>MaxAckPending</c>.</summary>
    public int MaxParallel { get; init; } = 4;

    /// <summary>Grader kind (<c>GradeRequested.GraderKind</c>) → image; empty entries are kinds this deployment doesn't grade yet.</summary>
    public Dictionary<string, string> Images { get; init; } = [];

    public RegistryOptions Registry { get; init; } = new();

    public long PidsLimit { get; init; } = 64;

    /// <summary>Smallest CPU limit Linux enforces (1 ms of every 100 ms); anything below would mean "no limit".</summary>
    public const double MinCpus = 0.01;

    public double Cpus { get; init; } = 1.0;

    public int TmpfsMb { get; init; } = 64;

    /// <summary>Deadline for attaching to and starting a container — before the learner's own wall clock begins.</summary>
    public int StartupTimeoutSeconds { get; init; } = 30;

    /// <summary>The image for a kind, or null when none is configured.</summary>
    public string? ImageFor(string graderKind) =>
        Images.TryGetValue(graderKind, out string? image) && !string.IsNullOrWhiteSpace(image) ? image.Trim() : null;
}
