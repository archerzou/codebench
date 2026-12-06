using Web.Api.Common;

namespace Web.Api.Features.Submissions;

public sealed record SubmissionCreatedDomainEvent(Guid SubmissionId, Guid? UserId, Guid ProblemId, SubmissionKind Kind) : IDomainEvent;
