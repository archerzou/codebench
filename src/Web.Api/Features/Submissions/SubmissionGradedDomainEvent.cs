using Web.Api.Common;

namespace Web.Api.Features.Submissions;

/// <summary>Raised once per submission (idempotent transition); progress and caches react to it.</summary>
public sealed record SubmissionGradedDomainEvent(
    Guid SubmissionId,
    Guid? UserId,
    Guid ProblemId,
    SubmissionKind Kind,
    Verdict Verdict) : IDomainEvent;
