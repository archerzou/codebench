using Web.Api.Common;

namespace Web.Api.Features.Problems;

/// <summary>Raised when an admin starts a validation run of a draft (3A.4). In-process only; no handler yet.</summary>
public sealed record ProblemValidationCreatedDomainEvent(Guid ValidationId, Guid ProblemId, string Fingerprint) : IDomainEvent;
