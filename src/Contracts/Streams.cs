namespace CodeBench.Contracts;

/// <summary>
/// JetStream stream names and the subject filter each captures. Both are work-queue streams, so each message is
/// delivered to one member of the stream's single consumer group (guide 02 §6).
/// </summary>
public static class Streams
{
    /// <summary>Grading jobs (<see cref="Subjects.RunsCreated"/>, <see cref="Subjects.SubmissionsCreated"/>), consumed by workers.</summary>
    public const string Jobs = "JOBS";

    public const string JobsSubjects = "jobs.>";

    /// <summary>Grading results (<see cref="Subjects.Graded"/>), consumed by the API.</summary>
    public const string Results = "RESULTS";

    public const string ResultsSubjects = "results.>";
}
