using Web.Api.Common;

namespace Web.Api.Features.Submissions;

public sealed record SubmissionFailedDomainEvent(Guid SubmissionId, Guid? UserId, Guid ProblemId) : IDomainEvent;
