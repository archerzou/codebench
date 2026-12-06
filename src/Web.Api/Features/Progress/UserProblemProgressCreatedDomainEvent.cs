using Web.Api.Common;

namespace Web.Api.Features.Progress;

public sealed record UserProblemProgressCreatedDomainEvent(Guid UserId, Guid ProblemId) : IDomainEvent;
