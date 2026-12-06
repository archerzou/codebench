using Web.Api.Common;

namespace Web.Api.Features.Progress;

/// <summary>Raised once per user and problem, on the first Accepted Submit (XP, streaks - Phase 7).</summary>
public sealed record ProblemSolvedDomainEvent(Guid UserId, Guid ProblemId, int Attempts) : IDomainEvent;
