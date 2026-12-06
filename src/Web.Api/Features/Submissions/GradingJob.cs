using CodeBench.Contracts;
using Web.Api.Features.Problems;
using Web.Api.Messaging;

namespace Web.Api.Features.Submissions;

/// <summary>
/// Turns a new <see cref="Submission"/> into the outbox row that asks the worker to grade it (MQ-01). The submission's
/// <see cref="Submission.Kind"/> decides the subject and whether hidden tests run, so a Run can never be sent with the
/// hidden tests or a Submit without them: Run → <c>jobs.runs.created</c>, visible tests only; Submit →
/// <c>jobs.submissions.created</c>, all tests. The payload names the bundle (<c>{slug}/v{version}</c>), never the tests.
/// </summary>
internal static class GradingJob
{
    public sealed record ProblemTarget(string Slug, int Version, GraderKind GraderKind, int TimeoutSeconds, int MemoryMb);

    public static OutboxMessage For(Submission submission, ProblemTarget problem, DateTime occurredAt)
    {
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentNullException.ThrowIfNull(problem);
        if (problem.Version != submission.ProblemVersion)
        {
            throw new ArgumentException("The job must target the version the submission was created for.", nameof(problem));
        }

        bool isSubmit = submission.Kind == SubmissionKind.Submit;
        var request = new GradeRequested(
            submission.Id,
            problem.Slug,
            problem.Version,
            problem.GraderKind.ToWireName(),
            IncludeHidden: isSubmit,
            submission.Code,
            problem.TimeoutSeconds,
            problem.MemoryMb);

        return OutboxMessage.Create(isSubmit ? Subjects.SubmissionsCreated : Subjects.RunsCreated, request, occurredAt);
    }
}
