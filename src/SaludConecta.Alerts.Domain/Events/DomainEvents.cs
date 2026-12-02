using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Events;

public interface IDomainEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAt { get; }
}

public sealed record AlertGeneratedDomainEvent(
    Guid EventId,
    Guid AlertId,
    Guid PatientId,
    string RuleId,
    int RuleVersion,
    AlertPriority Priority,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record AlertReviewedDomainEvent(
    Guid EventId,
    Guid AlertId,
    Guid ReviewId,
    ReviewDecision Decision,
    DateTimeOffset OccurredAt) : IDomainEvent;
